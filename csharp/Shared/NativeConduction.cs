using System;
using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeConduction
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct ConductionParams
        {
            public double ShieldedConductionFactor;
            public double SkinInternalConductionFactor;
            public double CacheSkinSkinConductionFactor;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalEdge
        {
            public uint Target;
            public uint Pad;
            public double ContactArea;
            public double ContactAreaSqrt;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalPartInput
        {
            public double Temperature;
            public double SkinTemperature;
            public double SkinUnexposedTemperature;
            public double ThermalMass;
            public double ThermalMassRecip;
            public double SkinThermalMass;
            public double SkinThermalMassRecip;
            public double RadiativeArea;
            public double HeatConductivity;
            public double SkinExposedAreaFrac;
            public double SkinExposedMassMult;
            public double SkinUnexposedMassMult;
            public double SkinInternalConductionMult;
            public double SkinSkinConductionMult;
            public double ConductionMult;
            public double SkinSkinTransfer;
            public uint EdgeStart;
            public uint EdgeCount;
            public byte Exposed;
            public byte Shielded;
            public byte Pad0, Pad1, Pad2, Pad3, Pad4, Pad5;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalPartOutput
        {
            public double UnifiedTemp;
            public double IntConductionFlux;
            public double SkinConductionFlux;
            public double SkinSkinConductionFlux;
            public double SkinInternalConductionFlux;
            public double UnexpSkinInternalConductionFlux;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalPassParams
        {
            public double ShieldedConductionFactor;
            public double SkinInternalConductionFactor;
            public double CacheSkinSkinConductionFactor;
            public double ThermalConvergenceFactor;
            public double TimeFactor;
            public double CacheStefanBoltzmanConstant;
            public double CacheSpaceTemperature;
            public byte ConductionEnabled;
            public byte ConvectionEnabled;
            public byte RadiationEnabled;
            public byte AverageWithPrevious;
            private byte _pad0, _pad1, _pad2, _pad3;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalPassPartInput
        {
            public ThermalPartInput Cond;
            public double PrevTemperature;
            public double PrevSkinTemperature;
            public double PrevSkinUnexposedTemperature;
            public double ThermalInternalFluxPrevious;
            public double ThermalSkinFluxPrevious;
            public double ThermalExposedFluxPrevious;
            public double ConvectionArea;
            public double PostShockExtTemp;
            public double FinalCoeff;
            public double BrtExposed;
            public double BrtUnexposed;
            public double EmissScalar;
            public double ExpFlux;
            public double UnexpFlux;
            public double IntConductionFlux;
            public double SkinConductionFlux;
            public double SkinSkinConductionFlux;
            public double SkinInternalConductionFlux;
            public double UnexpSkinInternalConductionFlux;
            public double UnifiedTemp;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalPassPartOutput
        {
            public double Temperature;
            public double SkinTemperature;
            public double SkinUnexposedTemperature;
            public double PrevTemperature;
            public double PrevSkinTemperature;
            public double PrevSkinUnexposedTemperature;
            public double UnifiedTemp;
            public double IntConductionFlux;
            public double SkinConductionFlux;
            public double SkinSkinConductionFlux;
            public double SkinInternalConductionFlux;
            public double UnexpSkinInternalConductionFlux;
            public double ConvectionFlux;
            public double RadiationFlux;
            public double UnexpRadiationFlux;
            public double ExpFlux;
            public double UnexpFlux;
            public double PartSkinToInternalFlux;
            public double PartThermalConductionFlux;
            public double PartThermalConvectionFlux;
            public double PartThermalRadiationFlux;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalFullParams
        {
            public double ShieldedConductionFactor;
            public double SkinInternalConductionFactor;
            public double CacheSkinSkinConductionFactor;
            public double ThermalConvergenceFactor;
            public double CacheStefanBoltzmanConstant;
            public double CacheSpaceTemperature;
            public double FTimeSinceThermo;
            public double FTimeSinceThermoRecip;
            public double CacheConductionFactor;
            public double CacheRadiationFactor;
            public double CacheFullConvectionAreaMin;
            public double CacheFullToCrossSectionLerpStart;
            public double CacheFullToCrossSectionLerpEnd;
            public double Mach;
            public double AtmosphericTemperature;
            public double ExternalTemperature;
            public double ConvectiveCoefficient;
            public double PseudoReynolds;
            public double CacheTurbulentConvectionStart;
            public double CacheTurbulentConvectionEnd;
            public double CacheTurbulentConvectionMult;
            public double PseudoReLerpTimeMult;
            public double BodyEmissiveFlux;
            public double BodyAlbedoFlux;
            public double BackgroundRadiationTemp;
            public double BackgroundRadiationTempExposed;
            public double SolarFlux;
            public double DensityThermalLerp;
            public double TimeFactor;
            public float SunX, SunY, SunZ;
            public float NegUpX, NegUpY, NegUpZ;
            public float NvelX, NvelY, NvelZ;
            public uint Passes;
            public byte ConductionEnabled;
            public byte ConvectionEnabled;
            public byte RadiationEnabled;
            public byte DirectSunlight;
            public byte DoRk2;
            private byte _pad0, _pad1, _pad2;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalFullPartInput
        {
            public double Temperature;
            public double SkinTemperature;
            public double SkinUnexposedTemperature;
            public double ThermalMass;
            public double ThermalMassRecip;
            public double SkinThermalMass;
            public double SkinThermalMassRecip;
            public double RadiativeArea;
            public double ExposedArea;
            public double AtmDensity;
            public double HeatConductivity;
            public double HeatConvectiveConstant;
            public double EmissiveConstant;
            public double AbsorptiveConstant;
            public double SkinExposedAreaFrac;
            public double SkinExposedArea;
            public double SkinExposedMassMult;
            public double SkinUnexposedMassMult;
            public double SkinInternalConductionMult;
            public double SkinSkinConductionMult;
            public double ConvectionAreaMultiplier;
            public double ConvectionTempMultiplier;
            public double ConvectionCoeffMultiplier;
            public double SunAreaMultiplier;
            public double BodyAreaMultiplier;
            public double ThermalInternalFlux;
            public double ThermalSkinFlux;
            public double ThermalExposedFlux;
            public float DragCoeff;
            public float Qx, Qy, Qz, Qw;
            public float AreaOcc0, AreaOcc1, AreaOcc2, AreaOcc3, AreaOcc4, AreaOcc5;
            public uint EdgeStart;
            public uint EdgeCount;
            public byte Exposed;
            public byte Shielded;
            public byte DragNone;
            private byte _pad0, _pad1, _pad2, _pad3, _pad4;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ThermalFullPartOutput
        {
            public double Temperature;
            public double SkinTemperature;
            public double SkinUnexposedTemperature;
            public double PrevTemperature;
            public double PrevSkinTemperature;
            public double PrevSkinUnexposedTemperature;
            public double SkinExposedAreaFrac;
            public double SkinExposedArea;
            public double SkinExposedMassMult;
            public double SkinUnexposedMassMult;
            public double RadAreaRecip;
            public double ConvectionArea;
            public double ConductionMult;
            public double SkinSkinTransfer;
            public double PostShockExtTemp;
            public double FinalCoeff;
            public double PartPseudoRe;
            public double EmissScalar;
            public double AbsorbScalar;
            public double SunFlux;
            public double BodyFlux;
            public double BrtUnexposed;
            public double BrtExposed;
            public double ExpFlux;
            public double UnexpFlux;
            public double UnifiedTemp;
            public double IntConductionFlux;
            public double SkinConductionFlux;
            public double SkinSkinConductionFlux;
            public double SkinInternalConductionFlux;
            public double UnexpSkinInternalConductionFlux;
            public double ConvectionFlux;
            public double RadiationFlux;
            public double UnexpRadiationFlux;
            public double ThermalInternalFluxPrevious;
            public double ThermalSkinFluxPrevious;
            public double ThermalExposedFluxPrevious;
            public double PartSkinToInternalFlux;
            public double PartThermalConductionFlux;
            public double PartThermalConvectionFlux;
            public double PartThermalRadiationFlux;
            public byte Exposed;
            private byte _pad0, _pad1, _pad2, _pad3, _pad4, _pad5, _pad6;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ThermalConductionFn(
            ConductionParams* cParams,
            ThermalPartInput* parts,
            UIntPtr partCount,
            ThermalEdge* edges,
            UIntPtr edgeCount,
            ThermalPartOutput* outputs);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ThermalPassFn(
            ThermalPassParams* tParams,
            ThermalPassPartInput* parts,
            UIntPtr partCount,
            ThermalEdge* edges,
            UIntPtr edgeCount,
            ThermalPassPartOutput* outputs);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ThermalFullFn(
            ThermalFullParams* tParams,
            ThermalFullPartInput* parts,
            UIntPtr partCount,
            ThermalEdge* edges,
            UIntPtr edgeCount,
            ThermalFullPartOutput* outputs);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static ThermalConductionFn _conductionFn;
        private static ThermalPassFn _thermalPassFn;
        private static ThermalFullFn _thermalFullFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _conductionFn = NativeConfigNode.LoadProc<ThermalConductionFn>("ksp_thermal_conduction");
                _thermalPassFn = NativeConfigNode.LoadProc<ThermalPassFn>("ksp_thermal_integration_pass");
                _thermalFullFn = NativeConfigNode.LoadProc<ThermalFullFn>("ksp_thermal_full_step");
                _initialized = true;
            }
        }

        public static int Solve(
            ref ConductionParams cParams,
            ThermalPartInput[] parts,
            int partCount,
            ThermalEdge[] edges,
            int edgeCount,
            ThermalPartOutput[] outputs)
        {
            if (partCount <= 0) return 0;
            EnsureLoaded();
            fixed (ConductionParams* pParams = &cParams)
            fixed (ThermalPartInput* pParts = parts)
            fixed (ThermalEdge* pEdges = edges)
            fixed (ThermalPartOutput* pOut = outputs)
            {
                return _conductionFn(
                    pParams,
                    pParts,
                    (UIntPtr)partCount,
                    pEdges,
                    (UIntPtr)edgeCount,
                    pOut);
            }
        }

        public static int SolveThermalPass(
            ref ThermalPassParams tParams,
            ThermalPassPartInput[] parts,
            int partCount,
            ThermalEdge[] edges,
            int edgeCount,
            ThermalPassPartOutput[] outputs)
        {
            if (partCount <= 0) return 0;
            EnsureLoaded();
            fixed (ThermalPassParams* pParams = &tParams)
            fixed (ThermalPassPartInput* pParts = parts)
            fixed (ThermalEdge* pEdges = edges)
            fixed (ThermalPassPartOutput* pOut = outputs)
            {
                return _thermalPassFn(
                    pParams,
                    pParts,
                    (UIntPtr)partCount,
                    pEdges,
                    (UIntPtr)edgeCount,
                    pOut);
            }
        }

        public static int SolveThermalFullStep(
            ref ThermalFullParams tParams,
            ThermalFullPartInput[] parts,
            int partCount,
            ThermalEdge[] edges,
            int edgeCount,
            ThermalFullPartOutput[] outputs)
        {
            if (partCount <= 0) return 0;
            EnsureLoaded();
            fixed (ThermalFullParams* pParams = &tParams)
            fixed (ThermalFullPartInput* pParts = parts)
            fixed (ThermalEdge* pEdges = edges)
            fixed (ThermalFullPartOutput* pOut = outputs)
            {
                return _thermalFullFn(
                    pParams,
                    pParts,
                    (UIntPtr)partCount,
                    pEdges,
                    (UIntPtr)edgeCount,
                    pOut);
            }
        }
    }
}
