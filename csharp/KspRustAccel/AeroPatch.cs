using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(FlightIntegrator), "UpdateAerodynamics", new[] { typeof(Part) })]
    internal static class AeroPatch
    {
        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> CacheDragCubesUseSphericalRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("cacheDragCubesUseSpherical");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> CacheApplyDragRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("cacheApplyDrag");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> CacheApplyDragNonPhysRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("cacheApplyDragToNonPhysicsParts");

        private static readonly AccessTools.FieldRef<FlightIntegrator, bool> CacheDragUsesAccelRef =
            AccessTools.FieldRefAccess<FlightIntegrator, bool>("cacheDragUsesAcceleration");

        private static readonly AccessTools.FieldRef<FlightIntegrator, float> CacheDragMultRef =
            AccessTools.FieldRefAccess<FlightIntegrator, float>("cacheDragMultiplier");

        private static readonly AccessTools.FieldRef<FlightIntegrator, float> CacheDragCubeMultRef =
            AccessTools.FieldRefAccess<FlightIntegrator, float>("cacheDragCubeMultiplier");

        private static readonly AccessTools.FieldRef<FlightIntegrator, float> CacheAngDragMultRef =
            AccessTools.FieldRefAccess<FlightIntegrator, float>("cacheAngularDragMultiplier");

        private static readonly AccessTools.FieldRef<FlightIntegrator, float> CacheBodyLiftMultRef =
            AccessTools.FieldRefAccess<FlightIntegrator, float>("cacheBodyLiftMultiplier");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheBuoyancyWaterAngRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheBuoyancyWaterAngularDragScalar");

        private static readonly AccessTools.FieldRef<FlightIntegrator, CelestialBody> CurrentMainBodyRef =
            AccessTools.FieldRefAccess<FlightIntegrator, CelestialBody>("currentMainBody");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> DragNoneRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("none");

        private static readonly Func<FlightIntegrator, Part, double> CalcDragValueFn =
            AccessTools.MethodDelegate<Func<FlightIntegrator, Part, double>>(
                AccessTools.Method(typeof(FlightIntegrator), "CalculateDragValue", new[] { typeof(Part) }));

        private static readonly Action<FlightIntegrator, Part, Rigidbody, ForceMode> ApplyAeroDragFn =
            AccessTools.MethodDelegate<Action<FlightIntegrator, Part, Rigidbody, ForceMode>>(
                AccessTools.Method(typeof(FlightIntegrator), "ApplyAeroDrag", new[] { typeof(Part), typeof(Rigidbody), typeof(ForceMode) }));

        private static readonly Action<FlightIntegrator, Part, Rigidbody, ForceMode> ApplyAeroLiftFn =
            AccessTools.MethodDelegate<Action<FlightIntegrator, Part, Rigidbody, ForceMode>>(
                AccessTools.Method(typeof(FlightIntegrator), "ApplyAeroLift", new[] { typeof(Part), typeof(Rigidbody), typeof(ForceMode) }));

        private sealed class PartAeroSlot
        {
            public Rigidbody LastRb;
            public int LastAngDragBits;
            public bool Applied;
        }

        private sealed class CachedAeroVessel
        {
            public readonly Dictionary<Part, PartAeroSlot> Slots = new Dictionary<Part, PartAeroSlot>(128);
            public float LastMach = float.NaN;
            public float LastBodyLiftMachVal = 1f;
        }

        private static readonly ConditionalWeakTable<FlightIntegrator, CachedAeroVessel> VesselCache =
            new ConditionalWeakTable<FlightIntegrator, CachedAeroVessel>();

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.AeroMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool Prefix(FlightIntegrator __instance, Part part, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                if (TryRunFast(__instance, part))
                {
                    Record(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (MissingReferenceException)
            {
                CachedAeroVessel cache = VesselCache.GetOrCreateValue(__instance);
                if (part != null && cache.Slots.TryGetValue(part, out PartAeroSlot slot))
                {
                    slot.Applied = false;
                    slot.LastRb = null;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Fast UpdateAerodynamics failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(FlightIntegrator __instance, Part part, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);
            if (_mode == AccelMode.Shadow && _shadowMismatchCount < _shadowLogLimit && part != null)
            {
                // In Shadow mode, stock already ran; sanity-check dynamicPressurekPa consistency.
                if (double.IsNaN(part.dynamicPressurekPa))
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] UpdateAerodynamics NaN dynamicPressurekPa on '{part.name}'");
                }
            }
        }

        private static unsafe int FloatToBits(float f) => *(int*)&f;

        private static bool TryRunFast(FlightIntegrator fi, Part part)
        {
            if (part == null) return false;
            Rigidbody rbActive = part.Rigidbody;
            if (ReferenceEquals(rbActive, null) || rbActive == null)
            {
                return true;
            }

            CachedAeroVessel cache = VesselCache.GetOrCreateValue(fi);
            if (!cache.Slots.TryGetValue(part, out PartAeroSlot slot))
            {
                slot = new PartAeroSlot();
                cache.Slots[part] = slot;
            }

            Rigidbody partRb = part.rb;
            bool hasRb = ReferenceEquals(partRb, slot.LastRb) && slot.Applied
                ? !ReferenceEquals(partRb, null)
                : (!ReferenceEquals(partRb, null) && partRb != null);

            Rigidbody servoRb = part.servoRb;
            bool hasServoRb = !ReferenceEquals(servoRb, null) && servoRb != null;

            DragCubeList cubes = part.DragCubes;
            bool cubesNone = cubes == null || DragNoneRef(cubes);
            bool useSpherical = CacheDragCubesUseSphericalRef(fi);

            part.aerodynamicArea = 0.0;
            part.exposedArea = !cubesNone ? cubes.ExposedArea : part.maximum_drag;

            part.submergedDynamicPressurekPa = 0.0;
            part.dynamicPressurekPa = 0.0;

            Vector3d frameVel = Krakensbane.GetFrameVelocity();
            Vector3 rbVel = rbActive.velocity;
            Vector3 dragVec = new Vector3(
                (float)(rbVel.x + frameVel.x),
                (float)(rbVel.y + frameVel.y),
                (float)(rbVel.z + frameVel.z));
            part.dragVector = dragVec;

            float sqrMag = dragVec.x * dragVec.x + dragVec.y * dragVec.y + dragVec.z * dragVec.z;
            part.dragVectorSqrMag = sqrMag;

            bool hasVel = sqrMag != 0f;
            if (hasVel)
            {
                float mag = (float)Math.Sqrt(sqrMag);
                part.dragVectorMag = mag;
                Vector3 dir = new Vector3(dragVec.x / mag, dragVec.y / mag, dragVec.z / mag);
                part.dragVectorDir = dir;
                part.dragVectorDirLocal = -part.partTransform.InverseTransformDirection(dir);
                part.dragScalar = 0f;
            }
            else
            {
                part.dragVectorMag = 0f;
                part.dragVectorDir = Vector3.zero;
                part.dragVectorDirLocal = Vector3.zero;
                part.dragScalar = 0f;
            }

            float finalAngDrag = 0f;
            bool writeAngDrag = hasRb && part.angularDragByFI;

            double subPortion = part.submergedPortion;
            if (part.ShieldedFromAirstream || (part.atmDensity <= 0.0 && subPortion <= 0.0))
            {
                ApplyAngularDragIfDirty(partRb, servoRb, hasRb, hasServoRb, writeAngDrag, finalAngDrag, slot);
                return true;
            }

            float machF = (float)fi.mach;
            if (!cubesNone)
            {
                cubes.SetDrag(part.dragVectorDirLocal, machF);
                part.aerodynamicArea = cubes.Area;
            }
            else
            {
                part.aerodynamicArea = part.maximum_drag;
            }

            if (!(CacheApplyDragRef(fi) && hasVel) ||
                (!ReferenceEquals(rbActive, partRb) && rbActive != partRb && !CacheApplyDragNonPhysRef(fi)))
            {
                ApplyAngularDragIfDirty(partRb, servoRb, hasRb, hasServoRb, writeAngDrag, finalAngDrag, slot);
                return true;
            }

            double dryFrac = 1.0;
            bool submerged = false;
            double angQ = 0.0;
            CelestialBody body = CurrentMainBodyRef(fi);

            if (body != null && body.ocean && subPortion > 0.0)
            {
                submerged = true;
                double subBase = body.oceanDensity * 1000.0;
                if (subPortion >= 1.0)
                {
                    dryFrac = 0.0;
                    part.submergedDynamicPressurekPa = subBase;
                    angQ = subBase * CacheBuoyancyWaterAngRef(fi) * part.waterAngularDragMultiplier;
                }
                else
                {
                    dryFrac = 1.0 - subPortion;
                    part.dynamicPressurekPa = part.atmDensity;
                    part.submergedDynamicPressurekPa = subBase;
                    angQ = part.staticPressureAtm * dryFrac +
                           subBase * subPortion * CacheBuoyancyWaterAngRef(fi) * part.waterAngularDragMultiplier;
                }
            }
            else
            {
                part.dynamicPressurekPa = part.atmDensity;
                angQ = part.staticPressureAtm;
            }

            double qFactor = 0.0005 * sqrMag;
            part.dynamicPressurekPa *= qFactor;
            part.submergedDynamicPressurekPa *= qFactor;

            if (writeAngDrag)
            {
                if (submerged)
                {
                    angQ += part.dynamicPressurekPa * 0.00986923266716013 * dryFrac;
                    angQ += part.submergedDynamicPressurekPa * 0.00986923266716013 * CacheBuoyancyWaterAngRef(fi) * part.waterAngularDragMultiplier * subPortion;
                }
                else
                {
                    angQ += part.dynamicPressurekPa * 0.00986923266716013;
                }
                if (angQ <= 0.0) angQ = 0.0;
                finalAngDrag = part.angularDrag * (float)angQ * CacheAngDragMultRef(fi);
            }

            ApplyAngularDragIfDirty(partRb, servoRb, hasRb, hasServoRb, writeAngDrag, finalAngDrag, slot);

            double dragVal;
            if (part.dragModel == Part.DragModel.CUBE ||
                (part.dragModel == Part.DragModel.DEFAULT && !useSpherical && !cubesNone))
            {
                dragVal = (double)(cubes.AreaDrag * CacheDragCubeMultRef(fi));
            }
            else
            {
                dragVal = CalcDragValueFn(fi, part);
            }
            dragVal *= fi.pseudoReDragMult;

            ForceMode mode = CacheDragUsesAccelRef(fi) ? ForceMode.Acceleration : ForceMode.Force;
            if (double.IsNaN(dragVal) || dragVal == 0.0)
            {
                part.dragScalar = 0f;
            }
            else
            {
                part.dragScalar = (float)(part.dynamicPressurekPa * dragVal * dryFrac) * CacheDragMultRef(fi);
                ApplyAeroDragFn(fi, part, rbActive, mode);
            }

            if (!part.hasLiftModule)
            {
                bool skipLift = part.bodyLiftOnlyUnattachedLiftActual &&
                                part.bodyLiftOnlyProvider != null &&
                                part.bodyLiftOnlyProvider.IsLifting;
                if (!skipLift)
                {
                    double liftQ = submerged
                        ? (part.dynamicPressurekPa * dryFrac + part.submergedDynamicPressurekPa * part.submergedLiftScalar * subPortion)
                        : part.dynamicPressurekPa;

                    float machCurveVal;
                    if (machF == cache.LastMach)
                    {
                        machCurveVal = cache.LastBodyLiftMachVal;
                    }
                    else
                    {
                        machCurveVal = PhysicsGlobals.BodyLiftCurve.liftMachCurve.Evaluate(machF);
                        cache.LastMach = machF;
                        cache.LastBodyLiftMachVal = machCurveVal;
                    }

                    part.bodyLiftScalar = (float)liftQ * part.bodyLiftMultiplier * CacheBodyLiftMultRef(fi) * machCurveVal;
                    if (part.bodyLiftScalar != 0f && !cubesNone)
                    {
                        Vector3 liftForce = cubes.LiftForce;
                        if (liftForce != Vector3.zero && !liftForce.IsInvalid())
                        {
                            ApplyAeroLiftFn(fi, part, rbActive, mode);
                        }
                    }
                }
            }

            return true;
        }

        private static void ApplyAngularDragIfDirty(
            Rigidbody partRb,
            Rigidbody servoRb,
            bool hasRb,
            bool hasServoRb,
            bool writeAngDrag,
            float finalAngDrag,
            PartAeroSlot slot)
        {
            if (!writeAngDrag) return;
            int bits = FloatToBits(finalAngDrag);
            if (hasServoRb)
            {
                partRb.angularDrag = finalAngDrag;
                servoRb.angularDrag = partRb.angularDrag;
                slot.LastRb = partRb;
                slot.LastAngDragBits = bits;
                slot.Applied = true;
            }
            else if (!slot.Applied || !ReferenceEquals(partRb, slot.LastRb) || bits != slot.LastAngDragBits)
            {
                partRb.angularDrag = finalAngDrag;
                slot.LastRb = partRb;
                slot.LastAngDragBits = bits;
                slot.Applied = true;
            }
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiUpdateAerodynamics, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiUpdateAerodynamicsRust : MetricId.FiUpdateAerodynamicsStock, elapsed);
        }
    }
}
