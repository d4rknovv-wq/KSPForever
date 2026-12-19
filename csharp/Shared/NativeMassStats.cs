using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeMassStats
    {
        public const byte FlagHasRb = 1 << 0;
        public const byte FlagPacked = 1 << 1;
        public const byte FlagHasServoRb = 1 << 2;
        public const byte FlagForceSync = 1 << 3;

        public const byte DirtyRbMass = 1 << 0;
        public const byte DirtyCom = 1 << 1;
        public const byte DirtyServoMass = 1 << 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct MassStatsParams
        {
            public double CacheStandardSpecificHeatCapacity;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MassPartInput
        {
            public double ThermalMassModifier;
            public double SkinMassPerArea;
            public double SkinThermalMassModifier;
            public double RadiativeArea;
            public float Mass;
            public float MinMass;
            public float MinRbMass;
            public float PrevRbMass;
            public float ComX;
            public float ComY;
            public float ComZ;
            public float PrevComX;
            public float PrevComY;
            public float PrevComZ;
            public uint ResStart;
            public uint ResCount;
            public uint PlChildStart;
            public uint PlChildCount;
            public byte Flags;
            private byte _pad0;
            private byte _pad1;
            private byte _pad2;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MassPartOutput
        {
            public double ResourceThermalMass;
            public double SkinThermalMass;
            public double SkinThermalMassRecip;
            public double ThermalMass;
            public double ThermalMassReciprocal;
            public double PhysicsMass;
            public float ResourceMass;
            public float RbMass;
            public byte DirtyFlags;
            private byte _pad0;
            private byte _pad1;
            private byte _pad2;
            private uint _pad3;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int KspMassStatsUpdateFn(
            MassStatsParams* parameters,
            MassPartInput* parts,
            UIntPtr partCount,
            double* resAmounts,
            float* resDensities,
            float* resShcs,
            UIntPtr resCount,
            uint* plChildren,
            UIntPtr plChildCount,
            MassPartOutput* outputs,
            uint* outDirtyIndices,
            UIntPtr* outDirtyCount);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static KspMassStatsUpdateFn _updateFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _updateFn = NativeConfigNode.LoadProc<KspMassStatsUpdateFn>("ksp_mass_stats_update");
                _initialized = true;
            }
        }

        public static int Update(
            ref MassStatsParams parameters,
            MassPartInput[] parts,
            int partCount,
            double[] resAmounts,
            float[] resDensities,
            float[] resShcs,
            int resCount,
            uint[] plChildren,
            int plChildCount,
            MassPartOutput[] outputs,
            uint[] outDirtyIndices,
            out int outDirtyCount)
        {
            EnsureLoaded();
            outDirtyCount = 0;
            if (partCount <= 0) return 0;

            fixed (MassStatsParams* pParams = &parameters)
            fixed (MassPartInput* pParts = parts)
            fixed (double* pResAmt = resCount > 0 ? resAmounts : null)
            fixed (float* pResDen = resCount > 0 ? resDensities : null)
            fixed (float* pResShc = resCount > 0 ? resShcs : null)
            fixed (uint* pPl = plChildCount > 0 ? plChildren : null)
            fixed (MassPartOutput* pOut = outputs)
            fixed (uint* pDirty = outDirtyIndices)
            {
                UIntPtr dirtyCountPtr = UIntPtr.Zero;
                int status = _updateFn(
                    pParams,
                    pParts,
                    (UIntPtr)partCount,
                    pResAmt,
                    pResDen,
                    pResShc,
                    (UIntPtr)resCount,
                    pPl,
                    (UIntPtr)plChildCount,
                    pOut,
                    pDirty,
                    &dirtyCountPtr);
                outDirtyCount = (int)dirtyCountPtr;
                return status;
            }
        }
    }
}
