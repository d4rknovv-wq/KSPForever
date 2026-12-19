using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(FlightIntegrator))]
    internal static class OcclusionPatch
    {
        private static readonly AccessTools.FieldRef<FlightIntegrator, int> PartThermalDataCountRef =
            AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> RecreateThermalGraphRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("recreateThermalGraph");

        private static readonly AccessTools.FieldRef<FlightIntegrator, List<OcclusionData>> OcclusionSunRef =
            AccessTools.FieldRefAccess<FlightIntegrator, List<OcclusionData>>("occlusionSun");

        private static readonly AccessTools.FieldRef<FlightIntegrator, List<OcclusionData>> OcclusionBodyRef =
            AccessTools.FieldRefAccess<FlightIntegrator, List<OcclusionData>>("occlusionBody");

        private static readonly AccessTools.FieldRef<FlightIntegrator, List<OcclusionData>> OcclusionConvRef =
            AccessTools.FieldRefAccess<FlightIntegrator, List<OcclusionData>>("occlusionConv");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> WasMachConvectionEnabledRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("wasMachConvectionEnabled");

        private static readonly AccessTools.FieldRef<VesselModule, Vessel> VesselRef =
            AccessTools.FieldRefAccess<VesselModule, Vessel>("vessel");

        private static readonly Action<FlightIntegrator> CheckThermalGraphFn =
            AccessTools.MethodDelegate<Action<FlightIntegrator>>(
                AccessTools.Method(typeof(FlightIntegrator), "CheckThermalGraph"));

        private static AccelMode _mode = AccelMode.Off;
        private static AccelMode _convMode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        private static NativeOcclusion.PartBoxInput[] _partBuf = new NativeOcclusion.PartBoxInput[256];
        private static double[] _multBuf = new double[256];
        private static NativeOcclusion.ConvPartBoxInput[] _convPartBuf = new NativeOcclusion.ConvPartBoxInput[256];
        private static NativeOcclusion.ConvPartOutput[] _convOutBuf = new NativeOcclusion.ConvPartOutput[256];

        public static void Configure(AccelConfig config)
        {
            _mode = config.OcclusionMode;
            _convMode = config.OccConvectionMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateOcclusionSolar")]
        private static bool SolarPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                List<OcclusionData> list = OcclusionSunRef(__instance);
                if (TryRunRust(__instance, list, __instance.sunVector, isSolar: true, out int occCount, applyToPtd: true))
                {
                    __instance.occludersSunCount = occCount;
                    Record(__state, isSolar: true, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateOcclusionSolar failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateOcclusionSolar")]
        private static void SolarPostfix(FlightIntegrator __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isSolar: true, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            RunShadow(__instance, OcclusionSunRef(__instance), __instance.sunVector, isSolar: true);
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateOcclusionBody")]
        private static bool BodyPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                Vessel v = VesselRef(__instance);
                if (v == null) return true;
                Vector3 dir = -(Vector3)v.upAxis;
                List<OcclusionData> list = OcclusionBodyRef(__instance);
                if (TryRunRust(__instance, list, dir, isSolar: false, out int occCount, applyToPtd: true))
                {
                    __instance.occludersBodyCount = occCount;
                    Record(__state, isSolar: false, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateOcclusionBody failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateOcclusionBody")]
        private static void BodyPostfix(FlightIntegrator __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isSolar: false, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            Vessel v = VesselRef(__instance);
            if (v == null) return;
            RunShadow(__instance, OcclusionBodyRef(__instance), -(Vector3)v.upAxis, isSolar: false);
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateOcclusionConvection")]
        private static bool ConvectionPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_convMode != AccelMode.Rust) return true;

            try
            {
                if (__instance.mach <= 1.0)
                {
                    if (WasMachConvectionEnabledRef(__instance))
                    {
                        int count = PartThermalDataCountRef(__instance);
                        List<PartThermalData> list = __instance.partThermalDataList;
                        if (list != null)
                        {
                            int n = Math.Min(count, list.Count);
                            for (int i = 0; i < n; i++)
                            {
                                PartThermalData ptd = list[i];
                                ptd.convectionCoeffMultiplier = 1.0;
                                ptd.convectionAreaMultiplier = 1.0;
                                ptd.convectionTempMultiplier = 1.0;
                            }
                        }
                        WasMachConvectionEnabledRef(__instance) = false;
                    }
                    RecordConv(__state, isRust: true);
                    return false;
                }

                List<OcclusionData> convList = OcclusionConvRef(__instance);
                if (TryRunConvectionRust(__instance, convList, out int occCount, out double firstAngle, applyToPtd: true))
                {
                    WasMachConvectionEnabledRef(__instance) = true;
                    __instance.occludersConvectionCount = occCount;
                    if (FXCamera.Instance != null)
                    {
                        FXCamera.Instance.ApplyObliqueness((float)firstAngle);
                    }
                    RecordConv(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateOcclusionConvection failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateOcclusionConvection")]
        private static void ConvectionPostfix(FlightIntegrator __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            RecordConv(__state, isRust: false);

            if (_convMode != AccelMode.Shadow || __instance.mach <= 1.0) return;
            RunConvectionShadow(__instance, OcclusionConvRef(__instance));
        }

        private static bool TryRunConvectionRust(
            FlightIntegrator fi,
            List<OcclusionData> list,
            out int occCount,
            out double firstShockAngle,
            bool applyToPtd)
        {
            occCount = 0;
            firstShockAngle = 0.0;
            if (list == null) return false;

            if (PartThermalDataCountRef(fi) != fi.partThermalDataList.Count)
            {
                RecreateThermalGraphRef(fi) = true;
                CheckThermalGraphFn(fi);
            }

            int count = PartThermalDataCountRef(fi);
            if (count <= 0 || list.Count < count)
            {
                return count == 0;
            }

            if (_convPartBuf.Length < count)
            {
                int newLen = Math.Max(count, _convPartBuf.Length * 2);
                _convPartBuf = new NativeOcclusion.ConvPartBoxInput[newLen];
                _convOutBuf = new NativeOcclusion.ConvPartOutput[newLen];
            }

            for (int i = 0; i < count; i++)
            {
                OcclusionData od = list[i];
                Part part = od?.part;
                if (part == null || part.partTransform == null || part.DragCubes == null || od.ptd == null)
                {
                    return false;
                }

                Matrix4x4 m = part.partTransform.localToWorldMatrix;
                DragCubeList cubes = part.DragCubes;
                Vector3 wc = cubes.WeightedCenter;
                Vector3 ws = cubes.WeightedSize;

                _convPartBuf[i] = new NativeOcclusion.ConvPartBoxInput
                {
                    M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                    M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                    M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23,
                    WcX = wc.x, WcY = wc.y, WcZ = wc.z,
                    WsX = ws.x, WsY = ws.y, WsZ = ws.z,
                    ProjectedArea = cubes.CrossSectionalArea,
                    InvFineness = cubes.TaperDot,
                    MaxWidthDepth = cubes.Depth
                };
            }

            Vector3 dir = fi.nVel;
            Quaternion q = Quaternion.FromToRotation(dir, Vector3.up);
            var op = new NativeOcclusion.ConvectionOcclusionParams
            {
                DirX = dir.x,
                DirY = dir.y,
                DirZ = dir.z,
                Qx = q.x,
                Qy = q.y,
                Qz = q.z,
                Qw = q.w,
                Mach = fi.mach,
                DetachedShockHeatMult = OcclusionCone.detachedShockHeatMult,
                DetachedShockCoeffMult = OcclusionCone.detachedShockCoeffMult,
                DetachedBehindShockHeatMult = OcclusionCone.detachedBehindShockHeatMult,
                DetachedBehindShockCoeffMult = OcclusionCone.detachedBehindShockCoeffMult,
                DetachedShockMachAngleMult = OcclusionCone.detachedShockMachAngleMult,
                DetachedShockStartAngle = OcclusionCone.detachedShockStartAngle,
                DetachedShockEndAngle = OcclusionCone.detachedShockEndAngle,
                ObliqueShockAngleMult = OcclusionCone.obliqueShockAngleMult,
                ObliqueShockPartAngleMult = OcclusionCone.obliqueShockPartAngleMult,
                ObliqueShockMinAngleMult = OcclusionCone.obliqueShockMinAngleMult,
                ObliqueShockConeHeatMult = OcclusionCone.obliqueShockConeHeatMult,
                ObliqueShockConeCoeffMult = OcclusionCone.obliqueShockConeCoeffMult,
                ObliqueShockCylHeatMult = OcclusionCone.obliqueShockCylHeatMult,
                ObliqueShockCylCoeffMult = OcclusionCone.obliqueShockCylCoeffMult
            };

            int res = NativeOcclusion.ComputeConvection(ref op, _convPartBuf, count, _convOutBuf, out firstShockAngle);
            if (res < 0)
            {
                return false;
            }

            occCount = res;
            if (applyToPtd)
            {
                for (int i = 0; i < count; i++)
                {
                    PartThermalData ptd = list[i].ptd;
                    NativeOcclusion.ConvPartOutput o = _convOutBuf[i];
                    ptd.convectionAreaMultiplier = o.AreaMult;
                    ptd.convectionTempMultiplier = o.TempMult;
                    ptd.convectionCoeffMultiplier = o.CoeffMult;
                }
            }
            return true;
        }

        private static void RunConvectionShadow(FlightIntegrator fi, List<OcclusionData> list)
        {
            try
            {
                if (!TryRunConvectionRust(fi, list, out _, out _, applyToPtd: false)) return;
                int count = PartThermalDataCountRef(fi);
                for (int i = 0; i < count; i++)
                {
                    PartThermalData ptd = list[i].ptd;
                    NativeOcclusion.ConvPartOutput o = _convOutBuf[i];
                    if (Math.Abs(ptd.convectionAreaMultiplier - o.AreaMult) > 1e-3 ||
                        Math.Abs(ptd.convectionTempMultiplier - o.TempMult) > 1e-3 ||
                        Math.Abs(ptd.convectionCoeffMultiplier - o.CoeffMult) > 1e-3)
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] OcclusionConvection mismatch part[{i}] '{list[i].part?.name}': " +
                                $"area=({ptd.convectionAreaMultiplier:F6} vs {o.AreaMult:F6}) " +
                                $"temp=({ptd.convectionTempMultiplier:F6} vs {o.TempMult:F6}) " +
                                $"coeff=({ptd.convectionCoeffMultiplier:F6} vs {o.CoeffMult:F6})");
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
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] OcclusionConvection exception: {ex}");
                }
            }
        }

        private static bool TryRunRust(
            FlightIntegrator fi,
            List<OcclusionData> list,
            Vector3 dir,
            bool isSolar,
            out int occCount,
            bool applyToPtd)
        {
            occCount = 0;
            if (list == null) return false;

            if (PartThermalDataCountRef(fi) != fi.partThermalDataList.Count)
            {
                RecreateThermalGraphRef(fi) = true;
                CheckThermalGraphFn(fi);
            }

            int count = PartThermalDataCountRef(fi);
            if (count <= 0 || list.Count < count)
            {
                return count == 0;
            }

            if (_partBuf.Length < count)
            {
                int newLen = Math.Max(count, _partBuf.Length * 2);
                _partBuf = new NativeOcclusion.PartBoxInput[newLen];
                _multBuf = new double[newLen];
            }

            for (int i = 0; i < count; i++)
            {
                OcclusionData od = list[i];
                Part part = od?.part;
                if (part == null || part.partTransform == null || part.DragCubes == null || od.ptd == null)
                {
                    return false;
                }

                Matrix4x4 m = part.partTransform.localToWorldMatrix;
                Vector3 wc = part.DragCubes.WeightedCenter;
                Vector3 ws = part.DragCubes.WeightedSize;

                _partBuf[i] = new NativeOcclusion.PartBoxInput
                {
                    M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                    M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                    M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23,
                    WcX = wc.x, WcY = wc.y, WcZ = wc.z,
                    WsX = ws.x, WsY = ws.y, WsZ = ws.z
                };
            }

            Quaternion q = Quaternion.FromToRotation(dir, Vector3.up);
            var op = new NativeOcclusion.OcclusionParams
            {
                DirX = dir.x,
                DirY = dir.y,
                DirZ = dir.z,
                Qx = q.x,
                Qy = q.y,
                Qz = q.z,
                Qw = q.w
            };

            int res = NativeOcclusion.ComputeCylinders(ref op, _partBuf, count, _multBuf);
            if (res < 0)
            {
                return false;
            }

            occCount = res;
            if (applyToPtd)
            {
                for (int i = 0; i < count; i++)
                {
                    if (isSolar)
                        list[i].ptd.sunAreaMultiplier = _multBuf[i];
                    else
                        list[i].ptd.bodyAreaMultiplier = _multBuf[i];
                }
            }
            return true;
        }

        private static void RunShadow(
            FlightIntegrator fi,
            List<OcclusionData> list,
            Vector3 dir,
            bool isSolar)
        {
            try
            {
                if (!TryRunRust(fi, list, dir, isSolar, out _, applyToPtd: false)) return;
                int count = PartThermalDataCountRef(fi);
                for (int i = 0; i < count; i++)
                {
                    double stock = isSolar ? list[i].ptd.sunAreaMultiplier : list[i].ptd.bodyAreaMultiplier;
                    double rust = _multBuf[i];
                    double diff = Math.Abs(stock - rust);
                    if (diff > 1e-3 && _shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        string kind = isSolar ? "Solar" : "Body";
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Occlusion{kind} mismatch part[{i}] '{list[i].part?.name}': stock={stock:F6} rust={rust:F6}");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Occlusion exception: {ex}");
                }
            }
        }

        private static void Record(long startTicks, bool isSolar, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            if (isSolar)
            {
                RuntimeProfiler.Record(MetricId.FiUpdateOcclusionSolar, elapsed);
                RuntimeProfiler.Record(isRust ? MetricId.FiUpdateOcclusionSolarRust : MetricId.FiUpdateOcclusionSolarStock, elapsed);
            }
            else
            {
                RuntimeProfiler.Record(MetricId.FiUpdateOcclusionBody, elapsed);
                RuntimeProfiler.Record(isRust ? MetricId.FiUpdateOcclusionBodyRust : MetricId.FiUpdateOcclusionBodyStock, elapsed);
            }
        }

        private static void RecordConv(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiUpdateOcclusionConv, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiUpdateOcclusionConvRust : MetricId.FiUpdateOcclusionConvStock, elapsed);
        }
    }
}
