using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(DragCubeList))]
    internal static unsafe class DragCubePatch
    {
        private static readonly AccessTools.FieldRef<DragCubeList, float[]> AreaOccludedRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("areaOccluded");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> WeightedDragRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("weightedDrag");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> WeightedDepthRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("weightedDepth");

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        private sealed class CurveTuple
        {
            public FloatCurve Tail;
            public FloatCurve Surf;
            public FloatCurve Tip;
            public FloatCurve SurfMult;
            public FloatCurve Cd;
            public FloatCurve CdPower;
            public FloatCurve Mult;
            public FloatCurve Lift;
            public uint CurveSetId;
            public bool Unsupported;
        }

        private static readonly List<CurveTuple> RegisteredTuples = new List<CurveTuple>();
        private static CurveTuple _lastTuple;

        public static void Configure(AccelConfig config)
        {
            _mode = config.DragCubeMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DragCubeList.AddSurfaceDragDirection))]
        private static bool AddSurfaceDragPrefix(
            DragCubeList __instance,
            Vector3 direction,
            float machNumber,
            ref DragCubeList.CubeData retData,
            out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;

            if (_mode != AccelMode.Rust)
            {
                return true;
            }

            try
            {
                uint curveSetId = ResolveCurveSetId(__instance);
                if (curveSetId == 0)
                {
                    return true;
                }

                if (!TryRunRust(__instance, curveSetId, direction, machNumber, out DragCubeList.CubeData result))
                {
                    return true;
                }

                retData = result;
                Record(__state, isRust: true);
                return false;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust DragCube failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(DragCubeList.AddSurfaceDragDirection))]
        private static void AddSurfaceDragPostfix(
            DragCubeList __instance,
            Vector3 direction,
            float machNumber,
            ref DragCubeList.CubeData retData,
            bool __runOriginal,
            long __state)
        {
            if (!__runOriginal) return;

            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow) return;

            try
            {
                uint curveSetId = ResolveCurveSetId(__instance);
                if (curveSetId == 0) return;

                if (TryRunRust(__instance, curveSetId, direction, machNumber, out DragCubeList.CubeData rustOut))
                {
                    if (!CubeDataApproxEqual(ref retData, ref rustOut, out string diff) &&
                        _shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] DragCube mismatch (mach={machNumber}): {diff}");
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] DragCube exception: {ex}");
                }
            }
        }

        private static bool TryRunRust(
            DragCubeList instance,
            uint curveSetId,
            Vector3 direction,
            float machNumber,
            out DragCubeList.CubeData result)
        {
            float[] occ = AreaOccludedRef(instance);
            float[] wDrag = WeightedDragRef(instance);
            float[] wDepth = WeightedDepthRef(instance);
            if (occ == null || wDrag == null || wDepth == null ||
                occ.Length < 6 || wDrag.Length < 6 || wDepth.Length < 6)
            {
                result = default;
                return false;
            }

            var input = new NativeDragCube.DragInput
            {
                DirX = direction.x,
                DirY = direction.y,
                DirZ = direction.z,
                Mach = machNumber
            };

            for (int i = 0; i < 6; i++)
            {
                input.AreaOccluded[i] = occ[i];
                input.WeightedDrag[i] = wDrag[i];
                input.WeightedDepth[i] = wDepth[i];
            }

            if (NativeDragCube.EvalSurface(curveSetId, ref input, out NativeDragCube.DragOutput outData) != 0)
            {
                result = default;
                return false;
            }

            result = new DragCubeList.CubeData
            {
                dragVector = direction,
                liftForce = new Vector3(outData.LiftX, outData.LiftY, outData.LiftZ),
                area = outData.Area,
                areaDrag = outData.AreaDrag,
                depth = outData.Depth,
                crossSectionalArea = outData.CrossSectionalArea,
                exposedArea = outData.ExposedArea,
                dragCoeff = outData.DragCoeff,
                taperDot = outData.TaperDot
            };
            return true;
        }

        internal static uint ResolveCurveSetId(DragCubeList inst)
        {
            PhysicsGlobals.SurfaceCurvesList sc = inst.SurfaceCurves;
            PhysicsGlobals.LiftingSurfaceCurve blc = inst.BodyLiftCurve;
            if (blc == null || blc.liftCurve == null ||
                sc.dragCurveTail == null || sc.dragCurveSurface == null ||
                sc.dragCurveTip == null || sc.dragCurveMultiplier == null ||
                inst.DragCurveCd == null || inst.DragCurveCdPower == null ||
                inst.DragCurveMultiplier == null)
            {
                return 0;
            }

            FloatCurve tail = sc.dragCurveTail;
            FloatCurve surf = sc.dragCurveSurface;
            FloatCurve tip = sc.dragCurveTip;
            FloatCurve surfMult = sc.dragCurveMultiplier;
            FloatCurve cd = inst.DragCurveCd;
            FloatCurve cdPow = inst.DragCurveCdPower;
            FloatCurve mult = inst.DragCurveMultiplier;
            FloatCurve lift = blc.liftCurve;

            CurveTuple last = _lastTuple;
            if (last != null &&
                ReferenceEquals(last.Tail, tail) &&
                ReferenceEquals(last.Surf, surf) &&
                ReferenceEquals(last.Tip, tip) &&
                ReferenceEquals(last.SurfMult, surfMult) &&
                ReferenceEquals(last.Cd, cd) &&
                ReferenceEquals(last.CdPower, cdPow) &&
                ReferenceEquals(last.Mult, mult) &&
                ReferenceEquals(last.Lift, lift))
            {
                return last.Unsupported ? 0 : last.CurveSetId;
            }

            for (int i = 0; i < RegisteredTuples.Count; i++)
            {
                CurveTuple t = RegisteredTuples[i];
                if (ReferenceEquals(t.Tail, tail) &&
                    ReferenceEquals(t.Surf, surf) &&
                    ReferenceEquals(t.Tip, tip) &&
                    ReferenceEquals(t.SurfMult, surfMult) &&
                    ReferenceEquals(t.Cd, cd) &&
                    ReferenceEquals(t.CdPower, cdPow) &&
                    ReferenceEquals(t.Mult, mult) &&
                    ReferenceEquals(t.Lift, lift))
                {
                    _lastTuple = t;
                    return t.Unsupported ? 0 : t.CurveSetId;
                }
            }

            var tuple = new CurveTuple
            {
                Tail = tail,
                Surf = surf,
                Tip = tip,
                SurfMult = surfMult,
                Cd = cd,
                CdPower = cdPow,
                Mult = mult,
                Lift = lift
            };

            if (TryExtractKeys(tail, out var k0) &&
                TryExtractKeys(surf, out var k1) &&
                TryExtractKeys(tip, out var k2) &&
                TryExtractKeys(surfMult, out var k3) &&
                TryExtractKeys(cd, out var k4) &&
                TryExtractKeys(cdPow, out var k5) &&
                TryExtractKeys(mult, out var k6) &&
                TryExtractKeys(lift, out var k7))
            {
                tuple.CurveSetId = NativeDragCube.RegisterCurves(new[] { k0, k1, k2, k3, k4, k5, k6, k7 });
                tuple.Unsupported = tuple.CurveSetId == 0;
            }
            else
            {
                tuple.Unsupported = true;
            }

            RegisteredTuples.Add(tuple);
            _lastTuple = tuple;
            return tuple.Unsupported ? 0 : tuple.CurveSetId;
        }

        private static bool TryExtractKeys(FloatCurve fc, out NativeDragCube.NativeKeyframe[] keysOut)
        {
            AnimationCurve ac = fc?.Curve;
            if (ac == null || ac.length == 0)
            {
                keysOut = null;
                return false;
            }
            if (!IsClampWrap(ac.preWrapMode) || !IsClampWrap(ac.postWrapMode))
            {
                keysOut = null;
                return false;
            }

            Keyframe[] src = ac.keys;
            var dst = new NativeDragCube.NativeKeyframe[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                if (src[i].weightedMode != WeightedMode.None)
                {
                    keysOut = null;
                    return false;
                }
                dst[i] = new NativeDragCube.NativeKeyframe
                {
                    Time = src[i].time,
                    Value = src[i].value,
                    InTangent = src[i].inTangent,
                    OutTangent = src[i].outTangent
                };
            }
            keysOut = dst;
            return true;
        }

        private static bool IsClampWrap(WrapMode mode) =>
            mode == WrapMode.Clamp || mode == WrapMode.ClampForever || mode == WrapMode.Default;

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.DragCubeAddSurfaceDrag, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.DragCubeAddSurfaceDragRust : MetricId.DragCubeAddSurfaceDragStock, elapsed);
        }

        private static bool CubeDataApproxEqual(
            ref DragCubeList.CubeData a,
            ref DragCubeList.CubeData b,
            out string diff)
        {
            if (!Approx(a.area, b.area)) { diff = $"area {a.area} vs {b.area}"; return false; }
            if (!Approx(a.areaDrag, b.areaDrag)) { diff = $"areaDrag {a.areaDrag} vs {b.areaDrag}"; return false; }
            if (!Approx(a.depth, b.depth)) { diff = $"depth {a.depth} vs {b.depth}"; return false; }
            if (!Approx(a.crossSectionalArea, b.crossSectionalArea)) { diff = $"crossSectionalArea {a.crossSectionalArea} vs {b.crossSectionalArea}"; return false; }
            if (!Approx(a.exposedArea, b.exposedArea)) { diff = $"exposedArea {a.exposedArea} vs {b.exposedArea}"; return false; }
            if (!Approx(a.dragCoeff, b.dragCoeff)) { diff = $"dragCoeff {a.dragCoeff} vs {b.dragCoeff}"; return false; }
            if (!Approx(a.taperDot, b.taperDot)) { diff = $"taperDot {a.taperDot} vs {b.taperDot}"; return false; }
            if (!Approx(a.liftForce.x, b.liftForce.x) ||
                !Approx(a.liftForce.y, b.liftForce.y) ||
                !Approx(a.liftForce.z, b.liftForce.z))
            {
                diff = $"liftForce {a.liftForce} vs {b.liftForce}";
                return false;
            }
            diff = null;
            return true;
        }

        private static bool Approx(float a, float b)
        {
            float d = Mathf.Abs(a - b);
            return d <= Mathf.Max(1e-4f, 1e-4f * Mathf.Abs(a));
        }
    }
}
