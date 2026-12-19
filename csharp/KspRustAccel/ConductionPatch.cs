using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(FlightIntegrator))]
    internal static class ConductionPatch
    {
        private static readonly AccessTools.FieldRef<FlightIntegrator, int> PartThermalDataCountRef =
            AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheSkinSkinFactorRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheSkinSkinConductionFactor");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> TimeFactorRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("timeFactor");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheStefanBoltzmanRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheStefanBoltzmanConstant");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheSpaceTempRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheSpaceTemperature");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> FDeltaTimeRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("fDeltaTime");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> FTimeSinceThermoRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("fTimeSinceThermo");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> FTimeSinceThermoRecipRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("fTimeSinceThermoRecip");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> PassesRecipRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("passesRecip");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> DensityThermalLerpRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("densityThermalLerp");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheConductionFactorRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheConductionFactor");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheRadiationFactorRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheRadiationFactor");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheFullConvAreaMinRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheFullConvectionAreaMin");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheFullLerpStartRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheFullToCrossSectionLerpStart");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheFullLerpEndRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheFullToCrossSectionLerpEnd");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheTurbStartRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheTurbulentConvectionStart");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheTurbEndRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheTurbulentConvectionEnd");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheTurbMultRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheTurbulentConvectionMult");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> DragAreaOccludedRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("areaOccluded");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> DragNoneRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("none");

        private sealed class CachedGraph
        {
            public int GraphVersion = 1;
            public int BuiltVersion = -1;
            public int Count;
            public PartThermalData[] Ptds = new PartThermalData[256];
            public Part[] Parts = new Part[256];
            public int[] EdgeStart = new int[256];
            public int[] EdgeCount = new int[256];
            public NativeConduction.ThermalEdge[] Edges = new NativeConduction.ThermalEdge[512];
            public int TotalEdges;
            public bool Valid;
        }

        private static readonly ConditionalWeakTable<FlightIntegrator, CachedGraph> GraphCache =
            new ConditionalWeakTable<FlightIntegrator, CachedGraph>();

        private static readonly Dictionary<PartThermalData, int> TempIndexMap =
            new Dictionary<PartThermalData, int>(256);

        private static NativeConduction.ThermalPartInput[] _inBuf = new NativeConduction.ThermalPartInput[256];
        private static NativeConduction.ThermalPartOutput[] _outBuf = new NativeConduction.ThermalPartOutput[256];
        private static NativeConduction.ThermalPassPartInput[] _passInBuf = new NativeConduction.ThermalPassPartInput[256];
        private static NativeConduction.ThermalPassPartOutput[] _passOutBuf = new NativeConduction.ThermalPassPartOutput[256];
        private static NativeConduction.ThermalFullPartInput[] _fullInBuf = new NativeConduction.ThermalFullPartInput[256];
        private static NativeConduction.ThermalFullPartOutput[] _fullOutBuf = new NativeConduction.ThermalFullPartOutput[256];

        private static AccelMode _mode = AccelMode.Off;
        private static AccelMode _thermalPassMode = AccelMode.Off;
        private static AccelMode _thermoFullMode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.ConductionMode;
            _thermalPassMode = config.ThermalPassMode;
            _thermoFullMode = config.ThermoFullMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateThermalGraph")]
        private static void UpdateThermalGraphPostfix(FlightIntegrator __instance)
        {
            CachedGraph cg = GraphCache.GetOrCreateValue(__instance);
            unchecked
            {
                cg.GraphVersion++;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateConduction")]
        private static bool UpdateConductionPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                if (TryRunRust(__instance))
                {
                    Record(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateConduction failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateConduction")]
        private static void UpdateConductionPostfix(FlightIntegrator __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            RunShadow(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch("ThermalIntegrationPass")]
        private static bool ThermalPassPrefix(
            FlightIntegrator __instance,
            bool averageWithPrevious,
            out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;

            if (_thermalPassMode == AccelMode.Shadow)
            {
                PrepareShadowPass(__instance, averageWithPrevious);
                return true;
            }

            if (_thermalPassMode != AccelMode.Rust ||
                GameSettings.FI_LOG_TEMP_ERROR ||
                GameSettings.FI_LOG_OVERTEMP)
            {
                return true;
            }

            try
            {
                if (TryRunThermalPassRust(__instance, averageWithPrevious))
                {
                    RecordThermalPass(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust ThermalIntegrationPass failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("ThermalIntegrationPass")]
        private static void ThermalPassPostfix(
            FlightIntegrator __instance,
            bool __runOriginal,
            long __state)
        {
            if (!__runOriginal) return;
            RecordThermalPass(__state, isRust: false);

            if (_thermalPassMode != AccelMode.Shadow || !_shadowPassPrepared) return;
            _shadowPassPrepared = false;
            VerifyShadowPass(__instance);
        }

        private static bool _shadowPassPrepared;
        private static int _shadowPassCount;

        private static void PackPassInputs(
            FlightIntegrator fi,
            CachedGraph cg,
            int count,
            bool averageWithPrevious,
            out NativeConduction.ThermalPassParams tp)
        {
            if (_passInBuf.Length < count)
            {
                int newLen = Math.Max(count, _passInBuf.Length * 2);
                _passInBuf = new NativeConduction.ThermalPassPartInput[newLen];
                _passOutBuf = new NativeConduction.ThermalPassPartOutput[newLen];
            }

            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                Part part = cg.Parts[i];
                _passInBuf[i] = new NativeConduction.ThermalPassPartInput
                {
                    Cond = new NativeConduction.ThermalPartInput
                    {
                        Temperature = part.temperature,
                        SkinTemperature = part.skinTemperature,
                        SkinUnexposedTemperature = part.skinUnexposedTemperature,
                        ThermalMass = part.thermalMass,
                        ThermalMassRecip = part.thermalMassReciprocal,
                        SkinThermalMass = part.skinThermalMass,
                        SkinThermalMassRecip = part.skinThermalMassRecip,
                        RadiativeArea = part.radiativeArea,
                        HeatConductivity = part.heatConductivity,
                        SkinExposedAreaFrac = part.skinExposedAreaFrac,
                        SkinExposedMassMult = part.skinExposedMassMult,
                        SkinUnexposedMassMult = part.skinUnexposedMassMult,
                        SkinInternalConductionMult = part.skinInternalConductionMult,
                        SkinSkinConductionMult = part.skinSkinConductionMult,
                        ConductionMult = ptd.conductionMult,
                        SkinSkinTransfer = ptd.skinSkinTransfer,
                        EdgeStart = (uint)cg.EdgeStart[i],
                        EdgeCount = (uint)cg.EdgeCount[i],
                        Exposed = ptd.exposed ? (byte)1 : (byte)0,
                        Shielded = part.ShieldedFromAirstream ? (byte)1 : (byte)0
                    },
                    PrevTemperature = ptd.previousTemperature,
                    PrevSkinTemperature = ptd.previousSkinTemperature,
                    PrevSkinUnexposedTemperature = ptd.previousSkinUnexposedTemperature,
                    ThermalInternalFluxPrevious = part.thermalInternalFluxPrevious,
                    ThermalSkinFluxPrevious = part.thermalSkinFluxPrevious,
                    ThermalExposedFluxPrevious = part.thermalExposedFluxPrevious,
                    ConvectionArea = ptd.convectionArea,
                    PostShockExtTemp = ptd.postShockExtTemp,
                    FinalCoeff = ptd.finalCoeff,
                    BrtExposed = ptd.brtExposed,
                    BrtUnexposed = ptd.brtUnexposed,
                    EmissScalar = ptd.emissScalar,
                    ExpFlux = ptd.expFlux,
                    UnexpFlux = ptd.unexpFlux,
                    IntConductionFlux = ptd.intConductionFlux,
                    SkinConductionFlux = ptd.skinConductionFlux,
                    SkinSkinConductionFlux = ptd.skinSkinConductionFlux,
                    SkinInternalConductionFlux = ptd.skinInteralConductionFlux,
                    UnexpSkinInternalConductionFlux = ptd.unexpSkinInternalConductionFlux,
                    UnifiedTemp = ptd.unifiedTemp
                };
            }

            tp = new NativeConduction.ThermalPassParams
            {
                ShieldedConductionFactor = PhysicsGlobals.ShieldedConductionFactor,
                SkinInternalConductionFactor = PhysicsGlobals.SkinInternalConductionFactor,
                CacheSkinSkinConductionFactor = CacheSkinSkinFactorRef(fi),
                ThermalConvergenceFactor = PhysicsGlobals.ThermalConvergenceFactor,
                TimeFactor = TimeFactorRef(fi),
                CacheStefanBoltzmanConstant = CacheStefanBoltzmanRef(fi),
                CacheSpaceTemperature = CacheSpaceTempRef(fi),
                ConductionEnabled = PhysicsGlobals.ThermalConductionEnabled ? (byte)1 : (byte)0,
                ConvectionEnabled = PhysicsGlobals.ThermalConvectionEnabled ? (byte)1 : (byte)0,
                RadiationEnabled = PhysicsGlobals.ThermalRadiationEnabled ? (byte)1 : (byte)0,
                AverageWithPrevious = averageWithPrevious ? (byte)1 : (byte)0
            };
        }

        private static bool TryRunThermalPassRust(FlightIntegrator fi, bool averageWithPrevious)
        {
            int count = PartThermalDataCountRef(fi);
            List<PartThermalData> list = fi.partThermalDataList;
            if (list == null || count <= 0 || list.Count < count)
            {
                return count == 0;
            }

            CachedGraph cg = GraphCache.GetOrCreateValue(fi);
            if (cg.BuiltVersion != cg.GraphVersion || cg.Count != count || !cg.Valid)
            {
                if (!RebuildCsr(list, count, cg))
                {
                    return false;
                }
            }

            PackPassInputs(fi, cg, count, averageWithPrevious, out NativeConduction.ThermalPassParams tp);
            if (NativeConduction.SolveThermalPass(ref tp, _passInBuf, count, cg.Edges, cg.TotalEdges, _passOutBuf) != 0)
            {
                return false;
            }

            bool condEnabled = tp.ConductionEnabled != 0;
            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                Part part = cg.Parts[i];
                NativeConduction.ThermalPassPartOutput o = _passOutBuf[i];

                part.temperature = o.Temperature;
                part.skinTemperature = o.SkinTemperature;
                part.skinUnexposedTemperature = o.SkinUnexposedTemperature;

                if (!averageWithPrevious)
                {
                    ptd.previousTemperature = o.PrevTemperature;
                    ptd.previousSkinTemperature = o.PrevSkinTemperature;
                    ptd.previousSkinUnexposedTemperature = o.PrevSkinUnexposedTemperature;
                }

                if (condEnabled)
                {
                    ptd.unifiedTemp = o.UnifiedTemp;
                    ptd.intConductionFlux = o.IntConductionFlux;
                    ptd.skinConductionFlux = o.SkinConductionFlux;
                    ptd.skinSkinConductionFlux = o.SkinSkinConductionFlux;
                    ptd.skinInteralConductionFlux = o.SkinInternalConductionFlux;
                    ptd.unexpSkinInternalConductionFlux = o.UnexpSkinInternalConductionFlux;
                    ptd.localIntConduction = 0.0;
                    ptd.localSkinConduction = 0.0;
                }

                ptd.convectionFlux = o.ConvectionFlux;
                ptd.radiationFlux = o.RadiationFlux;
                ptd.unexpRadiationFlux = o.UnexpRadiationFlux;
                ptd.expFlux = o.ExpFlux;
                ptd.unexpFlux = o.UnexpFlux;

                part.skinToInternalFlux = o.PartSkinToInternalFlux;
                part.thermalConductionFlux = o.PartThermalConductionFlux;
                part.thermalConvectionFlux = o.PartThermalConvectionFlux;
                part.thermalRadiationFlux = o.PartThermalRadiationFlux;
            }

            return true;
        }

        private static void PrepareShadowPass(FlightIntegrator fi, bool averageWithPrevious)
        {
            _shadowPassPrepared = false;
            try
            {
                int count = PartThermalDataCountRef(fi);
                List<PartThermalData> list = fi.partThermalDataList;
                if (list == null || count <= 0 || list.Count < count) return;

                CachedGraph cg = GraphCache.GetOrCreateValue(fi);
                if (cg.BuiltVersion != cg.GraphVersion || cg.Count != count || !cg.Valid)
                {
                    if (!RebuildCsr(list, count, cg)) return;
                }

                PackPassInputs(fi, cg, count, averageWithPrevious, out NativeConduction.ThermalPassParams tp);
                if (NativeConduction.SolveThermalPass(ref tp, _passInBuf, count, cg.Edges, cg.TotalEdges, _passOutBuf) == 0)
                {
                    _shadowPassCount = count;
                    _shadowPassPrepared = true;
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ThermalPass prep exception: {ex}");
                }
            }
        }

        private static void VerifyShadowPass(FlightIntegrator fi)
        {
            try
            {
                List<PartThermalData> list = fi.partThermalDataList;
                if (list == null || list.Count < _shadowPassCount) return;

                for (int i = 0; i < _shadowPassCount; i++)
                {
                    PartThermalData ptd = list[i];
                    Part part = ptd.part;
                    NativeConduction.ThermalPassPartOutput o = _passOutBuf[i];
                    if (!Approx(part.temperature, o.Temperature) ||
                        !Approx(part.skinTemperature, o.SkinTemperature) ||
                        !Approx(part.skinUnexposedTemperature, o.SkinUnexposedTemperature) ||
                        !Approx(ptd.convectionFlux, o.ConvectionFlux) ||
                        !Approx(part.thermalRadiationFlux, o.PartThermalRadiationFlux))
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] ThermalPass mismatch part[{i}] '{part?.name}': " +
                                $"T=({part.temperature:G8} vs {o.Temperature:G8}) " +
                                $"skinT=({part.skinTemperature:G8} vs {o.SkinTemperature:G8})");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ThermalPass verify exception: {ex}");
                }
            }
        }

        private static bool TryRunRust(FlightIntegrator fi)
        {
            int count = PartThermalDataCountRef(fi);
            List<PartThermalData> list = fi.partThermalDataList;
            if (list == null || count <= 0 || list.Count < count)
            {
                return count == 0;
            }

            CachedGraph cg = GraphCache.GetOrCreateValue(fi);
            if (cg.BuiltVersion != cg.GraphVersion || cg.Count != count || !cg.Valid)
            {
                if (!RebuildCsr(list, count, cg))
                {
                    return false;
                }
            }

            EnsureIoBuffers(count);

            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                Part part = cg.Parts[i];
                _inBuf[i] = new NativeConduction.ThermalPartInput
                {
                    Temperature = part.temperature,
                    SkinTemperature = part.skinTemperature,
                    SkinUnexposedTemperature = part.skinUnexposedTemperature,
                    ThermalMass = part.thermalMass,
                    ThermalMassRecip = part.thermalMassReciprocal,
                    SkinThermalMass = part.skinThermalMass,
                    SkinThermalMassRecip = part.skinThermalMassRecip,
                    RadiativeArea = part.radiativeArea,
                    HeatConductivity = part.heatConductivity,
                    SkinExposedAreaFrac = part.skinExposedAreaFrac,
                    SkinExposedMassMult = part.skinExposedMassMult,
                    SkinUnexposedMassMult = part.skinUnexposedMassMult,
                    SkinInternalConductionMult = part.skinInternalConductionMult,
                    SkinSkinConductionMult = part.skinSkinConductionMult,
                    ConductionMult = ptd.conductionMult,
                    SkinSkinTransfer = ptd.skinSkinTransfer,
                    EdgeStart = (uint)cg.EdgeStart[i],
                    EdgeCount = (uint)cg.EdgeCount[i],
                    Exposed = ptd.exposed ? (byte)1 : (byte)0,
                    Shielded = part.ShieldedFromAirstream ? (byte)1 : (byte)0
                };
            }

            var cp = new NativeConduction.ConductionParams
            {
                ShieldedConductionFactor = PhysicsGlobals.ShieldedConductionFactor,
                SkinInternalConductionFactor = PhysicsGlobals.SkinInternalConductionFactor,
                CacheSkinSkinConductionFactor = CacheSkinSkinFactorRef(fi)
            };

            if (NativeConduction.Solve(ref cp, _inBuf, count, cg.Edges, cg.TotalEdges, _outBuf) != 0)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                NativeConduction.ThermalPartOutput o = _outBuf[i];
                ptd.unifiedTemp = o.UnifiedTemp;
                ptd.intConductionFlux = o.IntConductionFlux;
                ptd.skinConductionFlux = o.SkinConductionFlux;
                ptd.skinSkinConductionFlux = o.SkinSkinConductionFlux;
                ptd.skinInteralConductionFlux = o.SkinInternalConductionFlux;
                ptd.unexpSkinInternalConductionFlux = o.UnexpSkinInternalConductionFlux;
                ptd.localIntConduction = 0.0;
                ptd.localSkinConduction = 0.0;
            }

            return true;
        }

        private static bool RebuildCsr(List<PartThermalData> list, int count, CachedGraph cg)
        {
            if (cg.Ptds.Length < count)
            {
                int newCap = Math.Max(count, cg.Ptds.Length * 2);
                cg.Ptds = new PartThermalData[newCap];
                cg.Parts = new Part[newCap];
                cg.EdgeStart = new int[newCap];
                cg.EdgeCount = new int[newCap];
            }

            TempIndexMap.Clear();
            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = list[i];
                Part part = ptd?.part;
                if (ptd == null || part == null)
                {
                    cg.Valid = false;
                    return false;
                }
                cg.Ptds[i] = ptd;
                cg.Parts[i] = part;
                TempIndexMap[ptd] = i;
            }

            int edgePos = 0;
            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                int linkCount = ptd.thermalLinkCount;
                List<ThermalLink> links = ptd.thermalLinks;
                cg.EdgeStart[i] = edgePos;

                int written = 0;
                if (links != null && linkCount > 0)
                {
                    int avail = Math.Min(linkCount, links.Count);
                    for (int e = 0; e < avail; e++)
                    {
                        ThermalLink link = links[e];
                        PartThermalData remPtd = link?.remotePart?.ptd;
                        if (remPtd == null || !TempIndexMap.TryGetValue(remPtd, out int targetIdx))
                        {
                            // Match IL: encountering a null remote ptd stops that link loop.
                            break;
                        }
                        if (edgePos >= cg.Edges.Length)
                        {
                            Array.Resize(ref cg.Edges, cg.Edges.Length * 2);
                        }
                        cg.Edges[edgePos++] = new NativeConduction.ThermalEdge
                        {
                            Target = (uint)targetIdx,
                            ContactArea = link.contactArea,
                            ContactAreaSqrt = link.contactAreaSqrt
                        };
                        written++;
                    }
                }
                cg.EdgeCount[i] = written;
            }

            cg.Count = count;
            cg.TotalEdges = edgePos;
            cg.BuiltVersion = cg.GraphVersion;
            cg.Valid = true;
            return true;
        }

        private static void RunShadow(FlightIntegrator fi)
        {
            try
            {
                int count = PartThermalDataCountRef(fi);
                List<PartThermalData> list = fi.partThermalDataList;
                if (list == null || count <= 0 || list.Count < count) return;

                var tempCg = new CachedGraph();
                if (!RebuildCsr(list, count, tempCg)) return;
                EnsureIoBuffers(count);

                for (int i = 0; i < count; i++)
                {
                    PartThermalData ptd = tempCg.Ptds[i];
                    Part part = tempCg.Parts[i];
                    _inBuf[i] = new NativeConduction.ThermalPartInput
                    {
                        Temperature = part.temperature,
                        SkinTemperature = part.skinTemperature,
                        SkinUnexposedTemperature = part.skinUnexposedTemperature,
                        ThermalMass = part.thermalMass,
                        ThermalMassRecip = part.thermalMassReciprocal,
                        SkinThermalMass = part.skinThermalMass,
                        SkinThermalMassRecip = part.skinThermalMassRecip,
                        RadiativeArea = part.radiativeArea,
                        HeatConductivity = part.heatConductivity,
                        SkinExposedAreaFrac = part.skinExposedAreaFrac,
                        SkinExposedMassMult = part.skinExposedMassMult,
                        SkinUnexposedMassMult = part.skinUnexposedMassMult,
                        SkinInternalConductionMult = part.skinInternalConductionMult,
                        SkinSkinConductionMult = part.skinSkinConductionMult,
                        ConductionMult = ptd.conductionMult,
                        SkinSkinTransfer = ptd.skinSkinTransfer,
                        EdgeStart = (uint)tempCg.EdgeStart[i],
                        EdgeCount = (uint)tempCg.EdgeCount[i],
                        Exposed = ptd.exposed ? (byte)1 : (byte)0,
                        Shielded = part.ShieldedFromAirstream ? (byte)1 : (byte)0
                    };
                }

                var cp = new NativeConduction.ConductionParams
                {
                    ShieldedConductionFactor = PhysicsGlobals.ShieldedConductionFactor,
                    SkinInternalConductionFactor = PhysicsGlobals.SkinInternalConductionFactor,
                    CacheSkinSkinConductionFactor = CacheSkinSkinFactorRef(fi)
                };

                if (NativeConduction.Solve(ref cp, _inBuf, count, tempCg.Edges, tempCg.TotalEdges, _outBuf) != 0)
                {
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    PartThermalData ptd = tempCg.Ptds[i];
                    NativeConduction.ThermalPartOutput o = _outBuf[i];
                    if (!Approx(ptd.unifiedTemp, o.UnifiedTemp) ||
                        !Approx(ptd.intConductionFlux, o.IntConductionFlux) ||
                        !Approx(ptd.skinConductionFlux, o.SkinConductionFlux) ||
                        !Approx(ptd.skinSkinConductionFlux, o.SkinSkinConductionFlux) ||
                        !Approx(ptd.skinInteralConductionFlux, o.SkinInternalConductionFlux) ||
                        !Approx(ptd.unexpSkinInternalConductionFlux, o.UnexpSkinInternalConductionFlux))
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] UpdateConduction mismatch part[{i}] '{tempCg.Parts[i]?.name}': " +
                                $"int=({ptd.intConductionFlux:G6} vs {o.IntConductionFlux:G6}) " +
                                $"skin=({ptd.skinConductionFlux:G6} vs {o.SkinConductionFlux:G6})");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Conduction exception: {ex}");
                }
            }
        }

        private static void EnsureIoBuffers(int count)
        {
            if (_inBuf.Length < count)
            {
                int newLen = Math.Max(count, _inBuf.Length * 2);
                _inBuf = new NativeConduction.ThermalPartInput[newLen];
                _outBuf = new NativeConduction.ThermalPartOutput[newLen];
            }
        }

        private static bool Approx(double a, double b)
        {
            double d = Math.Abs(a - b);
            return d <= Math.Max(1e-6, 1e-6 * Math.Abs(a));
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.UpdateConduction, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.UpdateConductionRust : MetricId.UpdateConductionStock, elapsed);
        }

        private static void RecordThermalPass(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.ThermalIntegrationPass, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.ThermalIntegrationPassRust : MetricId.ThermalIntegrationPassStock, elapsed);
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateThermodynamics")]
        private static bool UpdateThermodynamicsPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;

            if (_thermoFullMode == AccelMode.Shadow)
            {
                PrepareFullShadow(__instance);
                return true;
            }

            if (_thermoFullMode != AccelMode.Rust ||
                GameSettings.FI_LOG_TEMP_ERROR ||
                GameSettings.FI_LOG_OVERTEMP)
            {
                return true;
            }

            try
            {
                if (TryRunThermoFullRust(__instance))
                {
                    RecordThermoFull(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateThermodynamics failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateThermodynamics")]
        private static void UpdateThermodynamicsPostfix(
            FlightIntegrator __instance,
            bool __runOriginal,
            long __state)
        {
            if (!__runOriginal) return;
            RecordThermoFull(__state, isRust: false);

            if (_thermoFullMode != AccelMode.Shadow || !_shadowFullPrepared) return;
            _shadowFullPrepared = false;
            VerifyFullShadow(__instance);
        }

        private static bool _shadowFullPrepared;
        private static int _shadowFullCount;

        private static bool TryComputeFullSchedule(
            FlightIntegrator fi,
            out double nextFTime,
            out double ut,
            out double timeSinceLast,
            out int passes,
            out double timeFactor,
            out bool doRk2)
        {
            nextFTime = FTimeSinceThermoRef(fi) + FDeltaTimeRef(fi);
            ut = 0.0;
            timeSinceLast = 0.0;
            passes = 1;
            timeFactor = nextFTime;
            doRk2 = false;

            if (nextFTime <= PhysicsGlobals.ThermalIntegrationMinStep)
            {
                return false;
            }

            Vessel v = fi.Vessel;
            if (v == null) return false;

            ut = Planetarium.GetUniversalTime();
            timeSinceLast = v.lastUT >= 0.0 ? (ut - v.lastUT < 0.0 ? nextFTime : ut - v.lastUT) : double.MaxValue;

            double maxWarp = PhysicsGlobals.ThermalMaxIntegrationWarp;
            if (TimeWarp.CurrentRate > maxWarp || timeSinceLast > maxWarp * 0.04)
            {
                return false;
            }

            if (TimeWarp.CurrentRate > 1f || PhysicsGlobals.ThermalIntegrationAlwaysRK2)
            {
                doRk2 = true;
                if (nextFTime > PhysicsGlobals.ThermalIntegrationMaxTimeOnePass)
                {
                    double x = Math.Sqrt(nextFTime * 50.0 / maxWarp);
                    x *= Math.Sqrt(x);
                    passes = (int)Math.Round(x * PhysicsGlobals.ThermalIntegrationHighMaxPasses);
                    if (passes < PhysicsGlobals.ThermalIntegrationHighMinPasses)
                    {
                        passes = PhysicsGlobals.ThermalIntegrationHighMinPasses;
                    }
                    timeFactor = nextFTime * (1.0 / passes);
                }
                else
                {
                    passes = 1;
                    timeFactor = nextFTime;
                }
            }
            return true;
        }

        private static bool PackFullInputs(
            FlightIntegrator fi,
            CachedGraph cg,
            int count,
            double nextFTime,
            int passes,
            double timeFactor,
            bool doRk2,
            out NativeConduction.ThermalFullParams fp)
        {
            fp = default;
            double spaceTemp = CacheSpaceTempRef(fi);
            if (_fullInBuf.Length < count)
            {
                int newLen = Math.Max(count, _fullInBuf.Length * 2);
                _fullInBuf = new NativeConduction.ThermalFullPartInput[newLen];
                _fullOutBuf = new NativeConduction.ThermalFullPartOutput[newLen];
            }

            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                Part part = cg.Parts[i];
                if (part.temperature < spaceTemp || part.skinTemperature < spaceTemp)
                {
                    return false;
                }
                Transform tr = part.partTransform;
                DragCubeList cubes = part.DragCubes;
                if (tr == null || cubes == null)
                {
                    return false;
                }

                Quaternion rot = tr.rotation;
                bool dragNone = DragNoneRef(cubes);
                float[] occ = DragAreaOccludedRef(cubes);
                if (!dragNone && (occ == null || occ.Length < 6))
                {
                    return false;
                }

                _fullInBuf[i] = new NativeConduction.ThermalFullPartInput
                {
                    Temperature = part.temperature,
                    SkinTemperature = part.skinTemperature,
                    SkinUnexposedTemperature = part.skinUnexposedTemperature,
                    ThermalMass = part.thermalMass,
                    ThermalMassRecip = part.thermalMassReciprocal,
                    SkinThermalMass = part.skinThermalMass,
                    SkinThermalMassRecip = part.skinThermalMassRecip,
                    RadiativeArea = part.radiativeArea,
                    ExposedArea = part.exposedArea,
                    AtmDensity = part.atmDensity,
                    HeatConductivity = part.heatConductivity,
                    HeatConvectiveConstant = part.heatConvectiveConstant,
                    EmissiveConstant = part.emissiveConstant,
                    AbsorptiveConstant = part.absorptiveConstant,
                    SkinExposedAreaFrac = part.skinExposedAreaFrac,
                    SkinExposedArea = part.skinExposedArea,
                    SkinExposedMassMult = part.skinExposedMassMult,
                    SkinUnexposedMassMult = part.skinUnexposedMassMult,
                    SkinInternalConductionMult = part.skinInternalConductionMult,
                    SkinSkinConductionMult = part.skinSkinConductionMult,
                    ConvectionAreaMultiplier = ptd.convectionAreaMultiplier,
                    ConvectionTempMultiplier = ptd.convectionTempMultiplier,
                    ConvectionCoeffMultiplier = ptd.convectionCoeffMultiplier,
                    SunAreaMultiplier = ptd.sunAreaMultiplier,
                    BodyAreaMultiplier = ptd.bodyAreaMultiplier,
                    ThermalInternalFlux = part.thermalInternalFlux,
                    ThermalSkinFlux = part.thermalSkinFlux,
                    ThermalExposedFlux = part.thermalExposedFlux,
                    DragCoeff = dragNone ? 0f : cubes.DragCoeff,
                    Qx = rot.x,
                    Qy = rot.y,
                    Qz = rot.z,
                    Qw = rot.w,
                    AreaOcc0 = dragNone ? 0f : occ[0],
                    AreaOcc1 = dragNone ? 0f : occ[1],
                    AreaOcc2 = dragNone ? 0f : occ[2],
                    AreaOcc3 = dragNone ? 0f : occ[3],
                    AreaOcc4 = dragNone ? 0f : occ[4],
                    AreaOcc5 = dragNone ? 0f : occ[5],
                    EdgeStart = (uint)cg.EdgeStart[i],
                    EdgeCount = (uint)cg.EdgeCount[i],
                    Exposed = ptd.exposed ? (byte)1 : (byte)0,
                    Shielded = part.ShieldedFromAirstream ? (byte)1 : (byte)0,
                    DragNone = dragNone ? (byte)1 : (byte)0
                };
            }

            Vector3 sunVec = fi.sunVector;
            Vector3 negUp = -(Vector3)fi.Vessel.upAxis;
            Vector3 nVel = fi.nVel;

            fp = new NativeConduction.ThermalFullParams
            {
                ShieldedConductionFactor = PhysicsGlobals.ShieldedConductionFactor,
                SkinInternalConductionFactor = PhysicsGlobals.SkinInternalConductionFactor,
                CacheSkinSkinConductionFactor = CacheSkinSkinFactorRef(fi),
                ThermalConvergenceFactor = PhysicsGlobals.ThermalConvergenceFactor,
                CacheStefanBoltzmanConstant = CacheStefanBoltzmanRef(fi),
                CacheSpaceTemperature = spaceTemp,
                FTimeSinceThermo = nextFTime,
                FTimeSinceThermoRecip = 1.0 / nextFTime,
                CacheConductionFactor = CacheConductionFactorRef(fi),
                CacheRadiationFactor = CacheRadiationFactorRef(fi),
                CacheFullConvectionAreaMin = CacheFullConvAreaMinRef(fi),
                CacheFullToCrossSectionLerpStart = CacheFullLerpStartRef(fi),
                CacheFullToCrossSectionLerpEnd = CacheFullLerpEndRef(fi),
                Mach = fi.mach,
                AtmosphericTemperature = fi.atmosphericTemperature,
                ExternalTemperature = fi.externalTemperature,
                ConvectiveCoefficient = fi.convectiveCoefficient,
                PseudoReynolds = fi.pseudoReynolds,
                CacheTurbulentConvectionStart = CacheTurbStartRef(fi),
                CacheTurbulentConvectionEnd = CacheTurbEndRef(fi),
                CacheTurbulentConvectionMult = CacheTurbMultRef(fi),
                PseudoReLerpTimeMult = fi.pseudoReLerpTimeMult,
                BodyEmissiveFlux = fi.bodyEmissiveFlux,
                BodyAlbedoFlux = fi.bodyAlbedoFlux,
                BackgroundRadiationTemp = fi.backgroundRadiationTemp,
                BackgroundRadiationTempExposed = fi.backgroundRadiationTempExposed,
                SolarFlux = fi.solarFlux,
                DensityThermalLerp = DensityThermalLerpRef(fi),
                TimeFactor = timeFactor,
                SunX = sunVec.x,
                SunY = sunVec.y,
                SunZ = sunVec.z,
                NegUpX = negUp.x,
                NegUpY = negUp.y,
                NegUpZ = negUp.z,
                NvelX = nVel.x,
                NvelY = nVel.y,
                NvelZ = nVel.z,
                Passes = (uint)passes,
                ConductionEnabled = PhysicsGlobals.ThermalConductionEnabled ? (byte)1 : (byte)0,
                ConvectionEnabled = PhysicsGlobals.ThermalConvectionEnabled ? (byte)1 : (byte)0,
                RadiationEnabled = PhysicsGlobals.ThermalRadiationEnabled ? (byte)1 : (byte)0,
                DirectSunlight = fi.Vessel.directSunlight ? (byte)1 : (byte)0,
                DoRk2 = doRk2 ? (byte)1 : (byte)0
            };
            return true;
        }

        private static bool TryRunThermoFullRust(FlightIntegrator fi)
        {
            double nextFTime = FTimeSinceThermoRef(fi) + FDeltaTimeRef(fi);
            if (nextFTime <= PhysicsGlobals.ThermalIntegrationMinStep)
            {
                FTimeSinceThermoRef(fi) = nextFTime;
                return true;
            }

            if (!TryComputeFullSchedule(
                    fi,
                    out nextFTime,
                    out double ut,
                    out double timeSinceLast,
                    out int passes,
                    out double timeFactor,
                    out bool doRk2))
            {
                return false;
            }

            int count = PartThermalDataCountRef(fi);
            List<PartThermalData> list = fi.partThermalDataList;
            if (list == null || count <= 0 || list.Count < count)
            {
                return false;
            }

            CachedGraph cg = GraphCache.GetOrCreateValue(fi);
            if (cg.BuiltVersion != cg.GraphVersion || cg.Count != count || !cg.Valid)
            {
                if (!RebuildCsr(list, count, cg))
                {
                    return false;
                }
            }

            if (!PackFullInputs(fi, cg, count, nextFTime, passes, timeFactor, doRk2, out NativeConduction.ThermalFullParams fp))
            {
                return false;
            }

            if (NativeConduction.SolveThermalFullStep(ref fp, _fullInBuf, count, cg.Edges, cg.TotalEdges, _fullOutBuf) != 0)
            {
                return false;
            }

            // Commit FI state only after Rust succeeds.
            fi.timeSinceLastUpdate = timeSinceLast;
            fi.Vessel.lastUT = ut;
            fi.isAnalytical = false;
            FTimeSinceThermoRecipRef(fi) = fp.FTimeSinceThermoRecip;
            fi.passes = passes;
            PassesRecipRef(fi) = 1.0 / passes;
            TimeFactorRef(fi) = timeFactor;
            FTimeSinceThermoRef(fi) = 0.0;

            bool condEnabled = fp.ConductionEnabled != 0;
            for (int i = 0; i < count; i++)
            {
                PartThermalData ptd = cg.Ptds[i];
                Part part = cg.Parts[i];
                NativeConduction.ThermalFullPartOutput o = _fullOutBuf[i];

                part.temperature = o.Temperature;
                part.skinTemperature = o.SkinTemperature;
                part.skinUnexposedTemperature = o.SkinUnexposedTemperature;
                part.skinExposedAreaFrac = o.SkinExposedAreaFrac;
                part.skinExposedArea = o.SkinExposedArea;
                part.skinExposedMassMult = o.SkinExposedMassMult;
                part.skinUnexposedMassMult = o.SkinUnexposedMassMult;

                part.thermalInternalFluxPrevious = o.ThermalInternalFluxPrevious;
                part.thermalSkinFluxPrevious = o.ThermalSkinFluxPrevious;
                part.thermalExposedFluxPrevious = o.ThermalExposedFluxPrevious;
                part.thermalInternalFlux = 0.0;
                part.thermalSkinFlux = 0.0;
                part.thermalExposedFlux = 0.0;

                part.skinToInternalFlux = o.PartSkinToInternalFlux;
                part.thermalConductionFlux = o.PartThermalConductionFlux;
                part.thermalConvectionFlux = o.PartThermalConvectionFlux;
                part.thermalRadiationFlux = o.PartThermalRadiationFlux;

                ptd.exposed = o.Exposed != 0;
                ptd.previousTemperature = o.PrevTemperature;
                ptd.previousSkinTemperature = o.PrevSkinTemperature;
                ptd.previousSkinUnexposedTemperature = o.PrevSkinUnexposedTemperature;
                ptd.radAreaRecip = o.RadAreaRecip;
                ptd.convectionArea = o.ConvectionArea;
                ptd.conductionMult = o.ConductionMult;
                ptd.skinSkinTransfer = o.SkinSkinTransfer;
                ptd.postShockExtTemp = o.PostShockExtTemp;
                ptd.finalCoeff = o.FinalCoeff;
                ptd.partPseudoRe = o.PartPseudoRe;
                ptd.emissScalar = o.EmissScalar;
                ptd.absorbScalar = o.AbsorbScalar;
                ptd.sunFlux = o.SunFlux;
                ptd.bodyFlux = o.BodyFlux;
                ptd.brtUnexposed = o.BrtUnexposed;
                ptd.brtExposed = o.BrtExposed;
                ptd.expFlux = o.ExpFlux;
                ptd.unexpFlux = o.UnexpFlux;

                if (condEnabled)
                {
                    ptd.unifiedTemp = o.UnifiedTemp;
                    ptd.intConductionFlux = o.IntConductionFlux;
                    ptd.skinConductionFlux = o.SkinConductionFlux;
                    ptd.skinSkinConductionFlux = o.SkinSkinConductionFlux;
                    ptd.skinInteralConductionFlux = o.SkinInternalConductionFlux;
                    ptd.unexpSkinInternalConductionFlux = o.UnexpSkinInternalConductionFlux;
                    ptd.localIntConduction = 0.0;
                    ptd.localSkinConduction = 0.0;
                }

                ptd.convectionFlux = o.ConvectionFlux;
                ptd.radiationFlux = o.RadiationFlux;
                ptd.unexpRadiationFlux = o.UnexpRadiationFlux;
            }

            return true;
        }

        private static void PrepareFullShadow(FlightIntegrator fi)
        {
            _shadowFullPrepared = false;
            try
            {
                if (!TryComputeFullSchedule(
                        fi,
                        out double nextFTime,
                        out _,
                        out _,
                        out int passes,
                        out double timeFactor,
                        out bool doRk2))
                {
                    return;
                }

                int count = PartThermalDataCountRef(fi);
                List<PartThermalData> list = fi.partThermalDataList;
                if (list == null || count <= 0 || list.Count < count) return;

                CachedGraph cg = GraphCache.GetOrCreateValue(fi);
                if (cg.BuiltVersion != cg.GraphVersion || cg.Count != count || !cg.Valid)
                {
                    if (!RebuildCsr(list, count, cg)) return;
                }

                if (!PackFullInputs(fi, cg, count, nextFTime, passes, timeFactor, doRk2, out NativeConduction.ThermalFullParams fp))
                {
                    return;
                }

                if (NativeConduction.SolveThermalFullStep(ref fp, _fullInBuf, count, cg.Edges, cg.TotalEdges, _fullOutBuf) == 0)
                {
                    _shadowFullCount = count;
                    _shadowFullPrepared = true;
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ThermoFull prep exception: {ex}");
                }
            }
        }

        private static void VerifyFullShadow(FlightIntegrator fi)
        {
            try
            {
                List<PartThermalData> list = fi.partThermalDataList;
                if (list == null || list.Count < _shadowFullCount) return;

                for (int i = 0; i < _shadowFullCount; i++)
                {
                    PartThermalData ptd = list[i];
                    Part part = ptd.part;
                    NativeConduction.ThermalFullPartOutput o = _fullOutBuf[i];
                    if (!Approx(part.temperature, o.Temperature) ||
                        !Approx(part.skinTemperature, o.SkinTemperature) ||
                        !Approx(part.skinUnexposedTemperature, o.SkinUnexposedTemperature))
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] ThermoFull mismatch part[{i}] '{part?.name}': " +
                                $"T=({part.temperature:G8} vs {o.Temperature:G8}) " +
                                $"skinT=({part.skinTemperature:G8} vs {o.SkinTemperature:G8})");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ThermoFull verify exception: {ex}");
                }
            }
        }

        private static void RecordThermoFull(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiUpdateThermodynamics, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiUpdateThermodynamicsRust : MetricId.FiUpdateThermodynamicsStock, elapsed);
        }
    }
}
