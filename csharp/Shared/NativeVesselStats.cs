using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeVesselStats
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct VesselPhysParams
        {
            public double RefRotX;
            public double RefRotY;
            public double RefRotZ;
            public double RefRotW;
            public double FrameVelX;
            public double FrameVelY;
            public double FrameVelZ;
            public byte Packed;
            private byte _pad0, _pad1, _pad2, _pad3, _pad4, _pad5, _pad6;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct VesselPhysPartInput
        {
            public double PhysicsMass;
            public float RbMass;
            public float WcomX;
            public float WcomY;
            public float WcomZ;
            public float VelX;
            public float VelY;
            public float VelZ;
            public float AngVelX;
            public float AngVelY;
            public float AngVelZ;
            public float RbPosX;
            public float RbPosY;
            public float RbPosZ;
            public float PartRotX;
            public float PartRotY;
            public float PartRotZ;
            public float PartRotW;
            public float InertiaX;
            public float InertiaY;
            public float InertiaZ;
            public float InertiaRotX;
            public float InertiaRotY;
            public float InertiaRotZ;
            public float InertiaRotW;
            private float _pad;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct VesselPhysOutput
        {
            public double TotalMass;
            public double ComDX;
            public double ComDY;
            public double ComDZ;
            public double RbVelDX;
            public double RbVelDY;
            public double RbVelDZ;
            public double VelDX;
            public double VelDY;
            public double VelDZ;
            public double AngVelDX;
            public double AngVelDY;
            public double AngVelDZ;
            public float MoiX;
            public float MoiY;
            public float MoiZ;
            public float AngMomX;
            public float AngMomY;
            public float AngMomZ;
            public byte HasMass;
            public byte HasMoi;
            private byte _pad0, _pad1, _pad2, _pad3, _pad4, _pad5;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VesselPhysStatsFn(
            VesselPhysParams* physParams,
            VesselPhysPartInput* parts,
            UIntPtr count,
            VesselPhysOutput* output);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static VesselPhysStatsFn _fn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _fn = NativeConfigNode.LoadProc<VesselPhysStatsFn>("ksp_vessel_physics_stats");
                _initialized = true;
            }
        }

        public static int Compute(
            ref VesselPhysParams physParams,
            VesselPhysPartInput[] parts,
            int count,
            out VesselPhysOutput output)
        {
            EnsureLoaded();
            fixed (VesselPhysParams* pParams = &physParams)
            fixed (VesselPhysPartInput* pParts = parts)
            fixed (VesselPhysOutput* pOut = &output)
            {
                return _fn(pParams, count > 0 ? pParts : null, (UIntPtr)count, pOut);
            }
        }
    }
}
