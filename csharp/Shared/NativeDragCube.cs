using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeDragCube
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct NativeKeyframe
        {
            public float Time;
            public float Value;
            public float InTangent;
            public float OutTangent;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CurveSlice
        {
            public IntPtr Ptr;
            public UIntPtr Len;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DragInput
        {
            public float DirX;
            public float DirY;
            public float DirZ;
            public float Mach;
            public fixed float AreaOccluded[6];
            public fixed float WeightedDrag[6];
            public fixed float WeightedDepth[6];
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DragOutput
        {
            public float LiftX;
            public float LiftY;
            public float LiftZ;
            public float Area;
            public float AreaDrag;
            public float Depth;
            public float CrossSectionalArea;
            public float ExposedArea;
            public float DragCoeff;
            public float TaperDot;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint RegisterCurvesFn(CurveSlice* curves8);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int EvalSurfaceFn(uint curveSetId, DragInput* input, DragOutput* output);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static RegisterCurvesFn _registerCurvesFn;
        private static EvalSurfaceFn _evalSurfaceFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _registerCurvesFn = NativeConfigNode.LoadProc<RegisterCurvesFn>("ksp_drag_register_curves");
                _evalSurfaceFn = NativeConfigNode.LoadProc<EvalSurfaceFn>("ksp_drag_eval_surface");
                _initialized = true;
            }
        }

        public static uint RegisterCurves(NativeKeyframe[][] curves8)
        {
            if (curves8 == null || curves8.Length != 8)
            {
                throw new ArgumentException("Expected exactly 8 curves.", nameof(curves8));
            }
            EnsureLoaded();

            var handles = new GCHandle[8];
            var slices = stackalloc CurveSlice[8];
            try
            {
                for (int i = 0; i < 8; i++)
                {
                    NativeKeyframe[] arr = curves8[i];
                    if (arr != null && arr.Length > 0)
                    {
                        handles[i] = GCHandle.Alloc(arr, GCHandleType.Pinned);
                        slices[i].Ptr = handles[i].AddrOfPinnedObject();
                        slices[i].Len = (UIntPtr)arr.Length;
                    }
                    else
                    {
                        slices[i].Ptr = IntPtr.Zero;
                        slices[i].Len = UIntPtr.Zero;
                    }
                }
                return _registerCurvesFn(slices);
            }
            finally
            {
                for (int i = 0; i < 8; i++)
                {
                    if (handles[i].IsAllocated)
                    {
                        handles[i].Free();
                    }
                }
            }
        }

        public static int EvalSurface(uint curveSetId, ref DragInput input, out DragOutput output)
        {
            EnsureLoaded();
            fixed (DragInput* pIn = &input)
            fixed (DragOutput* pOut = &output)
            {
                return _evalSurfaceFn(curveSetId, pIn, pOut);
            }
        }
    }
}
