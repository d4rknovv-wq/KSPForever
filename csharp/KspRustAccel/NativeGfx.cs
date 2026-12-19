using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal enum GfxMode : uint
    {
        Off = 0,
        Fsr1 = 1,
        Taau = 2,
        Dlss = 3,
        Fsr3 = 4
    }

    internal enum GfxDlssPreset : uint
    {
        PresetK = 0,
        PresetJ = 1,
        Auto = 2,
        PresetE = 3,
        PresetF = 4,
        PresetL = 5,
        PresetM = 6
    }

    internal enum GfxDlssgSubMode : uint
    {
        On = 0,
        Auto = 1,
        Dynamic = 2
    }

    internal enum GfxDlssgPreset : uint
    {
        PresetA = 1,
        PresetB = 2,
        PresetC = 3
    }

    internal enum GfxQuality
    {
        NativeAA = 0,     // 100%
        UltraQuality = 1, // 77%
        Quality = 2,      // 67%
        Balanced = 3,     // 59%
        Performance = 4   // 50%
    }

    internal enum GfxReflexMode : uint
    {
        Off = 0,
        On = 1,
        OnBoost = 2
    }

    internal enum GfxFrameGenMode : uint
    {
        Off = 0,
        DlssG2x = 1,
        FsrFg = 2,
        MultiFg = 3
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct GfxFgStatus
    {
        public uint Dx12Ready;
        public uint SlReady;
        public uint DlssgSupported;
        public uint DlssgActive;
        public uint DlssgStatus;
        public uint MaxFramesToGen;
        public uint PresentedFrames;
        public int LastError;
        public uint Fsr3Available;
        public uint FgMultiplier;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct GfxFgCameraConsts
    {
        public UnityEngine.Matrix4x4 ViewToClip;
        public UnityEngine.Matrix4x4 ClipToView;
        public UnityEngine.Matrix4x4 ClipToPrevClip;
        public UnityEngine.Matrix4x4 PrevClipToClip;
        public float JitterX;
        public float JitterY;
        public float MvScaleX;
        public float MvScaleY;
        public float CameraNear;
        public float CameraFar;
        public float CameraFovRad;
        public float CameraAspect;
        public uint Reset;
        public uint DepthInverted;
        public UnityEngine.Vector3 CameraPos;
        public UnityEngine.Vector3 CameraUp;
        public UnityEngine.Vector3 CameraRight;
        public UnityEngine.Vector3 CameraFwd;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct GfxStatus
    {
        public uint D3d11Ready;
        public uint Fsr1Ready;
        public uint TaauReady;
        public uint DlssAvailable;
        public int LastErrorCode;
        public uint LastDispatchUs;
        public uint DispatchCount;
        public uint ReflexAvailable;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct GfxFrameDesc
    {
        public IntPtr SrcColorTex;
        public IntPtr DstColorTex;
        public IntPtr DepthTex;
        public IntPtr MotionVecTex;
        public uint SrcWidth;
        public uint SrcHeight;
        public uint DstWidth;
        public uint DstHeight;
        public uint Mode;
        public uint Flags; // bit0=resetHistory, bit1=hasMotionVectors
        public float JitterX;
        public float JitterY;
        public float Sharpness;
        public uint Quality;
    }

    internal static class NativeGfx
    {
        private const string DllName = "ksp_gfx_d3d11";

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ksp_gfx_get_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ksp_gfx_get_status(out GfxStatus status);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr ksp_gfx_get_render_event_func();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ksp_gfx_set_reflex(uint mode);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ksp_gfx_reflex_sleep(ulong frameId);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ksp_gfx_set_frame_gen(uint enabled, uint reflexMode);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ksp_gfx_set_fg_multiplier(uint multiplier);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ksp_gfx_set_dlssg_mode(uint dlssgSubMode);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ksp_gfx_set_dlssg_preset(uint preset);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ksp_gfx_get_fg_status(out GfxFgStatus status);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ksp_gfx_submit_fg_camera(ref GfxFgCameraConsts consts);

        private static bool _probed;
        private static bool _available;
        private static IntPtr _renderEventFunc;

        public static bool IsAvailable => _available;
        public static IntPtr RenderEventFunc => _renderEventFunc;

        public static bool TryEnsureLoaded()
        {
            if (_probed) return _available;
            _probed = true;
            try
            {
                uint ver = ksp_gfx_get_version();
                if (ver != 1u)
                {
                    UnityEngine.Debug.LogWarning($"[KspRustAccel] Unexpected ksp_gfx_d3d11 version: {ver}");
                    return false;
                }
                _renderEventFunc = ksp_gfx_get_render_event_func();
                _available = _renderEventFunc != IntPtr.Zero;
                if (_available)
                {
                    GetStatus(out GfxStatus st);
                    UnityEngine.Debug.Log(
                        $"[KspRustAccel] ksp_gfx_d3d11 loaded (d3d11={st.D3d11Ready}, fsr1={st.Fsr1Ready}, taau={st.TaauReady}, dlss={st.DlssAvailable}).");
                }
                return _available;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[KspRustAccel] ksp_gfx_d3d11 unavailable: {ex.Message}");
                _available = false;
                return false;
            }
        }

        public static bool GetStatus(out GfxStatus status)
        {
            status = default;
            if (!_available) return false;
            try
            {
                ksp_gfx_get_status(out status);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static int SetReflex(GfxReflexMode mode)
        {
            if (!_available) return -1;
            try
            {
                return ksp_gfx_set_reflex((uint)mode);
            }
            catch
            {
                return -1;
            }
        }

        public static void ReflexSleep(ulong frameId)
        {
            if (!_available) return;
            try
            {
                ksp_gfx_reflex_sleep(frameId);
            }
            catch
            {
            }
        }

        public static int SetFrameGen(GfxFrameGenMode fgMode, GfxReflexMode reflexMode)
        {
            if (!_available) return -1;
            try
            {
                return ksp_gfx_set_frame_gen((uint)fgMode, (uint)reflexMode);
            }
            catch
            {
                return -1;
            }
        }

        public static int SetFgMultiplier(int multiplier)
        {
            if (!_available) return -1;
            try
            {
                uint m = (uint)Math.Max(2, Math.Min(6, multiplier));
                return ksp_gfx_set_fg_multiplier(m);
            }
            catch
            {
                return -1;
            }
        }

        public static int SetDlssgMode(GfxDlssgSubMode subMode)
        {
            if (!_available) return -1;
            try
            {
                return ksp_gfx_set_dlssg_mode((uint)subMode);
            }
            catch
            {
                return -1;
            }
        }

        public static int SetDlssgPreset(GfxDlssgPreset preset)
        {
            if (!_available) return -1;
            try
            {
                return ksp_gfx_set_dlssg_preset((uint)preset);
            }
            catch
            {
                return -1;
            }
        }

        public static bool GetFgStatus(out GfxFgStatus status)
        {
            status = default;
            if (!_available) return false;
            try
            {
                ksp_gfx_get_fg_status(out status);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void SubmitFgCamera(ref GfxFgCameraConsts consts)
        {
            if (!_available) return;
            try
            {
                ksp_gfx_submit_fg_camera(ref consts);
            }
            catch
            {
            }
        }
    }
}
