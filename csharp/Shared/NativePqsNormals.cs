using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace KspRustAccel
{
    internal static unsafe class NativePqsNormals
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PqsBuildNormalsFn(
            double* verts3,
            uint vertCount,
            int* indices,
            uint triCount,
            float* outTriNormals3,
            float* outVertNormals3);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static PqsBuildNormalsFn _fn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                NativeConfigNode.EnsureLoaded();
                _fn = NativeConfigNode.LoadProc<PqsBuildNormalsFn>("ksp_pqs_build_normals_v1");
                _initialized = true;
            }
        }

        public static int BuildNormals(
            Vector3d[] verts,
            int vertCount,
            int[] indices,
            int triCount,
            Vector3[] outTriNormals,
            Vector3[] outVertNormals)
        {
            EnsureLoaded();
            if (verts == null || indices == null || outVertNormals == null) return -1;
            if (vertCount <= 0 || triCount <= 0) return 0;
            if (verts.Length < vertCount || indices.Length < triCount * 3 || outVertNormals.Length < vertCount)
            {
                return -1;
            }

            fixed (Vector3d* pVerts = verts)
            fixed (int* pIdx = indices)
            fixed (Vector3* pVertNorms = outVertNormals)
            {
                if (outTriNormals != null && outTriNormals.Length >= triCount)
                {
                    fixed (Vector3* pTriNorms = outTriNormals)
                    {
                        return _fn(
                            (double*)pVerts,
                            (uint)vertCount,
                            pIdx,
                            (uint)triCount,
                            (float*)pTriNorms,
                            (float*)pVertNorms);
                    }
                }
                return _fn(
                    (double*)pVerts,
                    (uint)vertCount,
                    pIdx,
                    (uint)triCount,
                    null,
                    (float*)pVertNorms);
            }
        }
    }
}
