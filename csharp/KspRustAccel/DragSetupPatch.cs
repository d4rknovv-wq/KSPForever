using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(FlightIntegrator), "DragCubeSetupAndPartAeroStats", new[] { typeof(Vessel) })]
    internal static class DragSetupPatch
    {
        private static readonly AccessTools.FieldRef<FlightIntegrator, int> PartCountRef =
            AccessTools.FieldRefAccess<FlightIntegrator, int>("partCount");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> UseSphericalRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("cacheDragCubesUseSpherical");

        private static readonly AccessTools.FieldRef<FlightIntegrator, CelestialBody> CurrentMainBodyRef =
            AccessTools.FieldRefAccess<FlightIntegrator, CelestialBody>("currentMainBody");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> NoneRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("none");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> WeightsDirtyRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("weightsRequireUpdate");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> OccDirtyRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("occlusionRequireUpdate");

        private static readonly AccessTools.FieldRef<DragCubeList, float> PostOccAreaRef =
            AccessTools.FieldRefAccess<DragCubeList, float>("postOcclusionArea");

        private sealed class PressureCurveCache
        {
            public FloatCurve CurveRef;
            public uint CurveId;
        }

        private static readonly ConditionalWeakTable<CelestialBody, PressureCurveCache> BodyCurves =
            new ConditionalWeakTable<CelestialBody, PressureCurveCache>();

        private static NativeAeroStats.PartPosInput[] _posBuf = new NativeAeroStats.PartPosInput[256];
        private static double[] _pressBuf = new double[256];

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.DragSetupMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool Prefix(FlightIntegrator __instance, Vessel v, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                if (TryRunRust(__instance, v))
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
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust DragCubeSetupAndPartAeroStats failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(FlightIntegrator __instance, Vessel v, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            RunShadow(__instance, v);
        }

        private static uint GetOrRegisterCurve(CelestialBody body)
        {
            FloatCurve fc = body.atmospherePressureCurve;
            if (fc == null) return 0;

            PressureCurveCache cache = BodyCurves.GetOrCreateValue(body);
            if (!ReferenceEquals(cache.CurveRef, fc) || cache.CurveId == 0)
            {
                AnimationCurve ac = fc.Curve;
                Keyframe[] unityKeys = ac?.keys;
                NativeDragCube.NativeKeyframe[] keys;
                if (unityKeys == null || unityKeys.Length == 0)
                {
                    keys = Array.Empty<NativeDragCube.NativeKeyframe>();
                }
                else
                {
                    keys = new NativeDragCube.NativeKeyframe[unityKeys.Length];
                    for (int i = 0; i < unityKeys.Length; i++)
                    {
                        keys[i] = new NativeDragCube.NativeKeyframe
                        {
                            Time = unityKeys[i].time,
                            Value = unityKeys[i].value,
                            InTangent = unityKeys[i].inTangent,
                            OutTangent = unityKeys[i].outTangent
                        };
                    }
                }
                cache.CurveId = NativeAeroStats.RegisterPressureCurve(keys);
                cache.CurveRef = fc;
            }
            return cache.CurveId;
        }

        private static bool TryRunRust(FlightIntegrator fi, Vessel vessel)
        {
            if (vessel == null || fi.Vessel == null) return false;
            List<Part> vParts = vessel.parts;
            List<Part> fiParts = fi.Vessel.parts;
            int count = PartCountRef(fi);
            if (vParts == null || fiParts == null || vParts.Count < count || fiParts.Count < count)
            {
                return false;
            }
            if (count <= 0) return true;

            CelestialBody body = CurrentMainBodyRef(fi);
            if (body == null) return false;

            // Fast loops 1 & 2: skip virtual calls unless dirty flags are set.
            for (int i = 0; i < count; i++)
            {
                DragCubeList cubes = vParts[i].DragCubes;
                if (cubes != null && !NoneRef(cubes))
                {
                    if (WeightsDirtyRef(cubes)) cubes.SetDragWeights();
                    if (OccDirtyRef(cubes)) cubes.SetPartOcclusion();
                }
            }

            bool useSpherical = UseSphericalRef(fi);
            double density = fi.density;
            double mach = fi.mach;

            // Vacuum fast path: skip Transform.position & GetPressure completely.
            bool pureVacuum = (!body.atmosphere && !body.ocean) ||
                              (!body.ocean && vessel.altitude > body.atmosphereDepth + 2000.0 && vessel.vesselSize.sqrMagnitude < 1e6);

            if (pureVacuum)
            {
                for (int i = 0; i < count; i++)
                {
                    Part p = fiParts[i];
                    p.radiativeArea = CalcAreaRadiativeFast(vParts[i], useSpherical);
                    p.staticPressureAtm = 0.0;
                    p.atmDensity = density;
                    p.machNumber = mach;
                }
                return true;
            }

            if (_posBuf.Length < count)
            {
                int newLen = Math.Max(count, _posBuf.Length * 2);
                _posBuf = new NativeAeroStats.PartPosInput[newLen];
                _pressBuf = new double[newLen];
            }

            for (int i = 0; i < count; i++)
            {
                Part p = fiParts[i];
                Transform tr = p.partTransform;
                if (tr == null) return false;
                Vector3 pos = tr.position;
                _posBuf[i] = new NativeAeroStats.PartPosInput
                {
                    X = pos.x,
                    Y = pos.y,
                    Z = pos.z
                };
            }

            uint curveId = body.atmosphere && body.atmosphereUsePressureCurve ? GetOrRegisterCurve(body) : 0;
            Vector3d bPos = body.position;
            var ap = new NativeAeroStats.AeroStatsParams
            {
                BodyPosX = bPos.x,
                BodyPosY = bPos.y,
                BodyPosZ = bPos.z,
                BodyRadius = body.Radius,
                AtmosphereDepth = body.atmosphereDepth,
                PressureSeaLevel = body.atmospherePressureSeaLevel,
                TempLapseRate = body.atmosphereTemperatureLapseRate,
                TempSeaLevel = body.atmosphereTemperatureSeaLevel,
                GasMassLapseRate = body.atmosphereGasMassLapseRate,
                OceanDensity = body.oceanDensity,
                GravMag = fi.Vessel.gravityTrue.magnitude,
                CurveId = curveId,
                Atmosphere = body.atmosphere ? (byte)1 : (byte)0,
                UsePressureCurve = body.atmosphereUsePressureCurve ? (byte)1 : (byte)0,
                PressureCurveNormalized = body.atmospherePressureCurveIsNormalized ? (byte)1 : (byte)0,
                Ocean = body.ocean ? (byte)1 : (byte)0
            };

            if (NativeAeroStats.ComputeBatch(ref ap, _posBuf, count, _pressBuf) != 0)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                Part p = fiParts[i];
                p.radiativeArea = CalcAreaRadiativeFast(vParts[i], useSpherical);
                p.staticPressureAtm = _pressBuf[i];
                p.atmDensity = density;
                p.machNumber = mach;
            }

            return true;
        }

        private static double CalcAreaRadiativeFast(Part part, bool useSpherical)
        {
            DragCubeList cubes = part.DragCubes;
            if ((part.dragModel == Part.DragModel.DEFAULT || part.dragModel == Part.DragModel.CUBE) &&
                !useSpherical && cubes != null && !NoneRef(cubes))
            {
                return PostOccAreaRef(cubes);
            }
            return part.maximum_drag;
        }

        private static void RunShadow(FlightIntegrator fi, Vessel vessel)
        {
            try
            {
                if (vessel == null || fi.Vessel == null || CurrentMainBodyRef(fi) == null) return;
                int count = PartCountRef(fi);
                List<Part> fiParts = fi.Vessel.parts;
                if (fiParts == null || count <= 0 || fiParts.Count < count) return;

                if (_posBuf.Length < count)
                {
                    int newLen = Math.Max(count, _posBuf.Length * 2);
                    _posBuf = new NativeAeroStats.PartPosInput[newLen];
                    _pressBuf = new double[newLen];
                }

                for (int i = 0; i < count; i++)
                {
                    Vector3 pos = fiParts[i].partTransform.position;
                    _posBuf[i] = new NativeAeroStats.PartPosInput { X = pos.x, Y = pos.y, Z = pos.z };
                }

                CelestialBody body = CurrentMainBodyRef(fi);
                uint curveId = body.atmosphere && body.atmosphereUsePressureCurve ? GetOrRegisterCurve(body) : 0;
                Vector3d bPos = body.position;
                var ap = new NativeAeroStats.AeroStatsParams
                {
                    BodyPosX = bPos.x,
                    BodyPosY = bPos.y,
                    BodyPosZ = bPos.z,
                    BodyRadius = body.Radius,
                    AtmosphereDepth = body.atmosphereDepth,
                    PressureSeaLevel = body.atmospherePressureSeaLevel,
                    TempLapseRate = body.atmosphereTemperatureLapseRate,
                    TempSeaLevel = body.atmosphereTemperatureSeaLevel,
                    GasMassLapseRate = body.atmosphereGasMassLapseRate,
                    OceanDensity = body.oceanDensity,
                    GravMag = fi.Vessel.gravityTrue.magnitude,
                    CurveId = curveId,
                    Atmosphere = body.atmosphere ? (byte)1 : (byte)0,
                    UsePressureCurve = body.atmosphereUsePressureCurve ? (byte)1 : (byte)0,
                    PressureCurveNormalized = body.atmospherePressureCurveIsNormalized ? (byte)1 : (byte)0,
                    Ocean = body.ocean ? (byte)1 : (byte)0
                };

                if (NativeAeroStats.ComputeBatch(ref ap, _posBuf, count, _pressBuf) != 0) return;

                for (int i = 0; i < count; i++)
                {
                    double stock = fiParts[i].staticPressureAtm;
                    double rust = _pressBuf[i];
                    double diff = Math.Abs(stock - rust);
                    if (diff > Math.Max(1e-5, 1e-5 * Math.Abs(stock)))
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] DragSetup pressure mismatch part[{i}] '{fiParts[i].name}': stock={stock:G8} rust={rust:G8}");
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
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] DragSetup exception: {ex}");
                }
            }
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiDragCubeSetup, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiDragCubeSetupRust : MetricId.FiDragCubeSetupStock, elapsed);
        }
    }
}
