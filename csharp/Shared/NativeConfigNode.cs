using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace KspRustAccel
{
    internal static unsafe class NativeConfigNode
    {
        private const uint WireMagic = 0x4B535043u; // "KSPC"
        private const byte OpEnterNode = 1;
        private const byte OpValue = 2;
        private const byte OpExitNode = 3;

        private const int StatusOk = 0;
        private const int StatusEmpty = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct KspBuffer
        {
            public IntPtr Ptr;
            public UIntPtr Len;
            public UIntPtr Cap;
            public int Status;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint KspAccelVersionFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate KspBuffer KspParseFileFn(byte* pathUtf8, UIntPtr pathLen);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate KspBuffer KspParseBytesFn(byte* data, UIntPtr dataLen);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void KspFreeBufferFn(KspBuffer buf);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static IntPtr _moduleHandle;

        private static KspAccelVersionFn _versionFn;
        private static KspParseFileFn _parseFileFn;
        private static KspParseBytesFn _parseBytesFn;
        private static KspFreeBufferFn _freeBufferFn;

        internal static T LoadProc<T>(string name) where T : class
        {
            EnsureLoaded();
            return LoadProc<T>(_moduleHandle, name);
        }

        private static T LoadProc<T>(IntPtr module, string name) where T : class
        {
            IntPtr proc = GetProcAddress(module, name);
            if (proc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                throw new EntryPointNotFoundException($"GetProcAddress failed for '{name}' (Win32 error {err}).");
            }
            return Marshal.GetDelegateForFunctionPointer(proc, typeof(T)) as T;
        }

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                                ?? AppDomain.CurrentDomain.BaseDirectory;

                string nativePath = Path.Combine(asmDir, "ksp_rust_accel.native");
                if (!File.Exists(nativePath))
                {
                    nativePath = Path.Combine(asmDir, "ksp_rust_accel.dll");
                }
                if (!File.Exists(nativePath))
                {
                    throw new FileNotFoundException($"Could not find 'ksp_rust_accel.native' or 'ksp_rust_accel.dll' in '{asmDir}'.");
                }

                IntPtr handle = LoadLibraryW(nativePath);
                if (handle == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new DllNotFoundException($"LoadLibraryW failed for '{nativePath}' (Win32 error {err}).");
                }
                _moduleHandle = handle;

                _versionFn = LoadProc<KspAccelVersionFn>(handle, "ksp_accel_version");
                _parseFileFn = LoadProc<KspParseFileFn>(handle, "ksp_parse_confignode_file");
                _parseBytesFn = LoadProc<KspParseBytesFn>(handle, "ksp_parse_confignode_bytes");
                _freeBufferFn = LoadProc<KspFreeBufferFn>(handle, "ksp_free_buffer");

                uint ver = _versionFn();
                if (ver != 9)
                {
                    throw new InvalidOperationException($"Unexpected ksp_rust_accel ABI version: {ver} (expected 9)");
                }
                _initialized = true;
            }
        }

        public static ConfigNode LoadFile(string fileFullName)
        {
            EnsureLoaded();
            byte[] pathBytes = Encoding.UTF8.GetBytes(fileFullName);
            if (pathBytes.Length == 0) return null;

            KspBuffer buf;
            fixed (byte* pPath = pathBytes)
            {
                buf = _parseFileFn(pPath, (UIntPtr)pathBytes.Length);
            }
            try
            {
                if (buf.Status == StatusEmpty) return null;
                if (buf.Status != StatusOk)
                {
                    throw new InvalidOperationException($"ksp_parse_confignode_file failed with status {buf.Status} for '{fileFullName}'");
                }
                return DecodeWire((byte*)buf.Ptr, (int)buf.Len);
            }
            finally
            {
                _freeBufferFn(buf);
            }
        }

        public static ConfigNode ParseString(string text)
        {
            EnsureLoaded();
            if (text == null) return null;
            if (text.Length == 0) return new ConfigNode("root");

            byte[] data = Encoding.UTF8.GetBytes(text);
            KspBuffer buf;
            fixed (byte* pData = data)
            {
                buf = _parseBytesFn(pData, (UIntPtr)data.Length);
            }
            try
            {
                if (buf.Status == StatusEmpty) return new ConfigNode("root");
                if (buf.Status != StatusOk)
                {
                    throw new InvalidOperationException($"ksp_parse_confignode_bytes failed with status {buf.Status}");
                }
                return DecodeWire((byte*)buf.Ptr, (int)buf.Len);
            }
            finally
            {
                _freeBufferFn(buf);
            }
        }

        private static ConfigNode DecodeWire(byte* basePtr, int len)
        {
            if (basePtr == null || len < 16)
            {
                throw new InvalidDataException("Invalid KSPC wire buffer length.");
            }
            uint magic = *(uint*)basePtr;
            if (magic != WireMagic)
            {
                throw new InvalidDataException($"Invalid KSPC magic: 0x{magic:X8}");
            }
            uint opLen = *(uint*)(basePtr + 4);
            byte* ops = basePtr + 16;
            byte* opsEnd = ops + opLen;
            byte* strings = opsEnd;
            byte* bufEnd = basePtr + len;
            if (opsEnd > bufEnd)
            {
                throw new InvalidDataException("Corrupt KSPC wire buffer: opLen out of range.");
            }

            var root = new ConfigNode("root");
            var stack = new ConfigNode[64];
            int sp = 0;
            stack[0] = root;

            while (ops < opsEnd)
            {
                byte op = *ops++;
                switch (op)
                {
                    case OpEnterNode:
                    {
                        uint off = *(uint*)ops;
                        uint slen = *(uint*)(ops + 4);
                        ops += 8;
                        string name = slen == 0
                            ? string.Empty
                            : Encoding.UTF8.GetString(strings + off, (int)slen);
                        var child = new ConfigNode(name);
                        stack[sp].nodes.Add(child);
                        sp++;
                        if (sp == stack.Length)
                        {
                            Array.Resize(ref stack, stack.Length * 2);
                        }
                        stack[sp] = child;
                        break;
                    }
                    case OpValue:
                    {
                        uint koff = *(uint*)ops;
                        uint klen = *(uint*)(ops + 4);
                        uint voff = *(uint*)(ops + 8);
                        uint vlen = *(uint*)(ops + 12);
                        ops += 16;
                        string key = klen == 0
                            ? string.Empty
                            : Encoding.UTF8.GetString(strings + koff, (int)klen);
                        string val = vlen == 0
                            ? string.Empty
                            : Encoding.UTF8.GetString(strings + voff, (int)vlen);
                        stack[sp].values.Add(new ConfigNode.Value(key, val));
                        break;
                    }
                    case OpExitNode:
                    {
                        if (sp > 0) sp--;
                        break;
                    }
                    default:
                        throw new InvalidDataException($"Unknown KSPC op: {op}");
                }
            }

            return root;
        }
    }
}
