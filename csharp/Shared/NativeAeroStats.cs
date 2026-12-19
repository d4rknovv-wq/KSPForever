using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeAeroStats
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct AeroStatsParams
        {
            public double BodyPosX;
            public double BodyPosY;
            public double BodyPosZ;
            public double BodyRadius;
            public double AtmosphereDepth;
            public double PressureSeaLevel;
            public double TempLapseRate;
            public double TempSeaLevel;
            public double GasMassLapseRate;
            public double OceanDensity;
            public double GravMag;
            public uint CurveId;
            public byte Atmosphere;
            public byte UsePressureCurve;
            public byte PressureCurveNormalized;
            public byte Ocean;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PartPosInput
        {
            public float X;
            public float Y;
            public float Z;
        }

        public const uint AeroInCubesNone = 1u << 0;
        public const uint AeroInRotateDragVec = 1u << 1;
        public const uint AeroInShielded = 1u << 2;
        public const uint AeroInHasRb = 1u << 3;
        public const uint AeroInAngDragByFi = 1u << 4;
        public const uint AeroInSameRbAsActive = 1u << 5;
        public const uint AeroInHasLiftModule = 1u << 6;
        public const uint AeroInSkipBodyLift = 1u << 7;

        public const uint AeroOutUpdatedCubeData = 1u << 0;
        public const uint AeroOutApplyDrag = 1u << 1;
        public const uint AeroOutApplyLift = 1u << 2;
        public const uint AeroOutNeedSetDragFallback = 1u << 3;
        public const uint AeroOutNeedCalcDragFallback = 1u << 4;
        public const uint AeroOutWriteAngDrag = 1u << 5;
        public const uint AeroOutSubmerged = 1u << 6;

        [StructLayout(LayoutKind.Sequential)]
        public struct AeroIntegrateParams
        {
            public double FrameVelX;
            public double FrameVelY;
            public double FrameVelZ;
            public double BuoyancyWaterAngDrag;
            public double PseudoReDragMult;
            public double OceanBaseKpa;
            public float Mach;
            public float DragMult;
            public float DragCubeMult;
            public float AngDragMult;
            public float BodyLiftMult;
            public float BodyLiftMachVal;
            public byte BodyOcean;
            public byte UseSpherical;
            public byte ApplyDrag;
            public byte ApplyDragNonPhys;
            private byte _pad0, _pad1, _pad2, _pad3;
        }

        [StructLayout(LayoutKind.Sequential)]
        public unsafe struct AeroIntegratePartInput
        {
            public double AtmDensity;
            public double StaticPressureAtm;
            public double SubmergedPortion;
            public double SubmergedLiftScalar;
            public float RbVelX;
            public float RbVelY;
            public float RbVelZ;
            public float PartRotX;
            public float PartRotY;
            public float PartRotZ;
            public float PartRotW;
            public float DragRotX;
            public float DragRotY;
            public float DragRotZ;
            public float DragRotW;
            public fixed float AreaOccluded[6];
            public fixed float WeightedDrag[6];
            public fixed float WeightedDepth[6];
            public float PrevExposedArea;
            public float MaxDrag;
            public float AngularDrag;
            public float WaterAngularDragMult;
            public float BodyLiftMult;
            public uint CurveSetId;
            public uint DragModel;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct AeroIntegratePartOutput
        {
            public double ExposedArea;
            public double AerodynamicArea;
            public double DynamicPressureKpa;
            public double SubmergedDynamicPressureKpa;
            public float DragVecX;
            public float DragVecY;
            public float DragVecZ;
            public float DragVecSqrMag;
            public float DragVecMag;
            public float DragVecDirX;
            public float DragVecDirY;
            public float DragVecDirZ;
            public float DragVecDirLocalX;
            public float DragVecDirLocalY;
            public float DragVecDirLocalZ;
            public float DragScalar;
            public float BodyLiftScalar;
            public float FinalAngDrag;
            public float CubeDragVecX;
            public float CubeDragVecY;
            public float CubeDragVecZ;
            public float CubeLiftX;
            public float CubeLiftY;
            public float CubeLiftZ;
            public float CubeArea;
            public float CubeAreaDrag;
            public float CubeDepth;
            public float CubeCrossSectionalArea;
            public float CubeExposedArea;
            public float CubeDragCoeff;
            public float CubeTaperDot;
            public uint OutFlags;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint PressureRegisterCurveFn(NativeDragCube.NativeKeyframe* keys, UIntPtr len);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AeroStatsBatchFn(
            AeroStatsParams* aeroParams,
            PartPosInput* positions,
            UIntPtr count,
            double* outStaticPressureAtm);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AeroIntegrateBatchFn(
            AeroIntegrateParams* aeroParams,
            AeroIntegratePartInput* parts,
            UIntPtr count,
            AeroIntegratePartOutput* outParts);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static PressureRegisterCurveFn _regCurveFn;
        private static AeroStatsBatchFn _batchFn;
        private static AeroIntegrateBatchFn _integrateFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _regCurveFn = NativeConfigNode.LoadProc<PressureRegisterCurveFn>("ksp_pressure_register_curve");
                _batchFn = NativeConfigNode.LoadProc<AeroStatsBatchFn>("ksp_aero_stats_batch");
                _integrateFn = NativeConfigNode.LoadProc<AeroIntegrateBatchFn>("ksp_aero_integrate_batch");
                _initialized = true;
            }
        }

        public static uint RegisterPressureCurve(NativeDragCube.NativeKeyframe[] keys)
        {
            EnsureLoaded();
            if (keys == null || keys.Length == 0)
            {
                return _regCurveFn(null, UIntPtr.Zero);
            }
            fixed (NativeDragCube.NativeKeyframe* pKeys = keys)
            {
                return _regCurveFn(pKeys, (UIntPtr)keys.Length);
            }
        }

        public static int ComputeBatch(
            ref AeroStatsParams aeroParams,
            PartPosInput[] positions,
            int count,
            double[] outStaticPressureAtm)
        {
            if (count <= 0) return 0;
            EnsureLoaded();
            fixed (AeroStatsParams* pParams = &aeroParams)
            fixed (PartPosInput* pPos = positions)
            fixed (double* pOut = outStaticPressureAtm)
            {
                return _batchFn(pParams, pPos, (UIntPtr)count, pOut);
            }
        }

        public static int IntegrateAeroBatch(
            ref AeroIntegrateParams aeroParams,
            AeroIntegratePartInput[] parts,
            int count,
            AeroIntegratePartOutput[] outParts)
        {
            if (count <= 0) return 0;
            EnsureLoaded();
            fixed (AeroIntegrateParams* pParams = &aeroParams)
            fixed (AeroIntegratePartInput* pParts = parts)
            fixed (AeroIntegratePartOutput* pOut = outParts)
            {
                return _integrateFn(pParams, pParts, (UIntPtr)count, pOut);
            }
        }
    }
}
