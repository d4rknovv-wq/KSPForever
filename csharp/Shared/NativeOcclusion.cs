using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeOcclusion
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct OcclusionParams
        {
            public float DirX;
            public float DirY;
            public float DirZ;
            public float Qx;
            public float Qy;
            public float Qz;
            public float Qw;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PartBoxInput
        {
            public float M00, M01, M02, M03;
            public float M10, M11, M12, M13;
            public float M20, M21, M22, M23;
            public float WcX, WcY, WcZ;
            public float WsX, WsY, WsZ;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ConvectionOcclusionParams
        {
            public float DirX;
            public float DirY;
            public float DirZ;
            public float Qx;
            public float Qy;
            public float Qz;
            public float Qw;
            public double Mach;
            public double DetachedShockHeatMult;
            public double DetachedShockCoeffMult;
            public double DetachedBehindShockHeatMult;
            public double DetachedBehindShockCoeffMult;
            public double DetachedShockMachAngleMult;
            public double DetachedShockStartAngle;
            public double DetachedShockEndAngle;
            public double ObliqueShockAngleMult;
            public double ObliqueShockPartAngleMult;
            public double ObliqueShockMinAngleMult;
            public double ObliqueShockConeHeatMult;
            public double ObliqueShockConeCoeffMult;
            public double ObliqueShockCylHeatMult;
            public double ObliqueShockCylCoeffMult;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ConvPartBoxInput
        {
            public float M00, M01, M02, M03;
            public float M10, M11, M12, M13;
            public float M20, M21, M22, M23;
            public float WcX, WcY, WcZ;
            public float WsX, WsY, WsZ;
            public float ProjectedArea;
            public float InvFineness;
            public float MaxWidthDepth;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ConvPartOutput
        {
            public double AreaMult;
            public double TempMult;
            public double CoeffMult;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OcclusionCylindersFn(
            OcclusionParams* occParams,
            PartBoxInput* parts,
            UIntPtr count,
            double* outMults);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OcclusionConvectionFn(
            ConvectionOcclusionParams* occParams,
            ConvPartBoxInput* parts,
            UIntPtr count,
            ConvPartOutput* outputs,
            double* outFirstShockAngle);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static OcclusionCylindersFn _cylindersFn;
        private static OcclusionConvectionFn _convectionFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _cylindersFn = NativeConfigNode.LoadProc<OcclusionCylindersFn>("ksp_occlusion_cylinders");
                _convectionFn = NativeConfigNode.LoadProc<OcclusionConvectionFn>("ksp_occlusion_convection");
                _initialized = true;
            }
        }

        public static int ComputeCylinders(
            ref OcclusionParams occParams,
            PartBoxInput[] parts,
            int count,
            double[] outMults)
        {
            if (count <= 0) return 0;
            EnsureLoaded();
            fixed (OcclusionParams* pParams = &occParams)
            fixed (PartBoxInput* pParts = parts)
            fixed (double* pOut = outMults)
            {
                return _cylindersFn(pParams, pParts, (UIntPtr)count, pOut);
            }
        }

        public static int ComputeConvection(
            ref ConvectionOcclusionParams occParams,
            ConvPartBoxInput[] parts,
            int count,
            ConvPartOutput[] outputs,
            out double firstShockAngle)
        {
            firstShockAngle = 0.0;
            if (count <= 0) return 0;
            EnsureLoaded();
            fixed (ConvectionOcclusionParams* pParams = &occParams)
            fixed (ConvPartBoxInput* pParts = parts)
            fixed (ConvPartOutput* pOut = outputs)
            fixed (double* pAngle = &firstShockAngle)
            {
                return _convectionFn(pParams, pParts, (UIntPtr)count, pOut, pAngle);
            }
        }
    }
}
