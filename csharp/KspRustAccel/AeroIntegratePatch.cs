using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(FlightIntegrator), "Integrate", new[] { typeof(Part) })]
    internal static unsafe class AeroIntegratePatch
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

        private static readonly AccessTools.FieldRef<VesselModule, Vessel> VesselRef =
            AccessTools.FieldRefAccess<VesselModule, Vessel>("vessel");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> DragNoneRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("none");

        private static readonly AccessTools.FieldRef<DragCubeList, bool> RotateDragVectorRef =
            AccessTools.FieldRefAccess<DragCubeList, bool>("rotateDragVector");

        private static readonly AccessTools.FieldRef<DragCubeList, Quaternion> DragVectorRotationRef =
            AccessTools.FieldRefAccess<DragCubeList, Quaternion>("dragVectorRotation");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> AreaOccludedRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("areaOccluded");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> WeightedDragRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("weightedDrag");

        private static readonly AccessTools.FieldRef<DragCubeList, float[]> WeightedDepthRef =
            AccessTools.FieldRefAccess<DragCubeList, float[]>("weightedDepth");

        private static readonly AccessTools.FieldRef<DragCubeList, DragCubeList.CubeData> CubeDataRef =
            AccessTools.FieldRefAccess<DragCubeList, DragCubeList.CubeData>("cubeData");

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

        private static Part[] _dfsStack = new Part[256];
        private static Part[] _activeParts = new Part[256];
        private static Rigidbody[] _activeRbs = new Rigidbody[256];
        private static Rigidbody[] _partRbs = new Rigidbody[256];
        private static Rigidbody[] _servoRbs = new Rigidbody[256];
        private static NativeAeroStats.AeroIntegratePartInput[] _inBuf =
            new NativeAeroStats.AeroIntegratePartInput[256];
        private static NativeAeroStats.AeroIntegratePartOutput[] _outBuf =
            new NativeAeroStats.AeroIntegratePartOutput[256];

        [ThreadStatic]
        private static int _depth;

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.AeroMode;
            _profilerEnabled = config.ProfilerEnabled;
        }

        [HarmonyPrefix]
        private static bool Prefix(FlightIntegrator __instance, Part part, out long __state)
        {
            bool isTop = _depth == 0;
            _depth++;
            __state = (isTop && _profilerEnabled) ? Stopwatch.GetTimestamp() : 0;

            if (!isTop || _mode != AccelMode.Rust)
            {
                return true;
            }

            try
            {
                if (TryRunBatch(__instance, part))
                {
                    Record(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (MissingReferenceException)
            {
                VesselCache.Remove(__instance);
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Batched FlightIntegrator.Integrate failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            if (_depth == 1)
            {
                Record(__state, isRust: false);
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer()
        {
            if (_depth > 0) _depth--;
        }

        private static int FloatToBits(float f) => *(int*)&f;

        private static void EnsureCapacity(int cap)
        {
            if (_activeParts.Length >= cap) return;
            int newCap = Math.Max(cap, _activeParts.Length * 2);
            _activeParts = new Part[newCap];
            _activeRbs = new Rigidbody[newCap];
            _partRbs = new Rigidbody[newCap];
            _servoRbs = new Rigidbody[newCap];
            _inBuf = new NativeAeroStats.AeroIntegratePartInput[newCap];
            _outBuf = new NativeAeroStats.AeroIntegratePartOutput[newCap];
        }

        private static bool TryRunBatch(FlightIntegrator fi, Part root)
        {
            if (root == null) return false;
            Vessel vessel = VesselRef(fi);
            if (vessel == null || vessel.precalc == null) return false;

            Vector3 integAccel = (Vector3)vessel.precalc.integrationAccel;
            bool hasIntegAccel = integAccel.x != 0f || integAccel.y != 0f || integAccel.z != 0f;

            CachedAeroVessel cache = VesselCache.GetOrCreateValue(fi);
            Vector3d frameVel = Krakensbane.GetFrameVelocity();

            float machF = (float)fi.mach;
            float bodyLiftMachVal;
            if (machF == cache.LastMach)
            {
                bodyLiftMachVal = cache.LastBodyLiftMachVal;
            }
            else
            {
                bodyLiftMachVal = PhysicsGlobals.BodyLiftCurve.liftMachCurve.Evaluate(machF);
                cache.LastMach = machF;
                cache.LastBodyLiftMachVal = bodyLiftMachVal;
            }

            CelestialBody body = CurrentMainBodyRef(fi);
            bool bodyOcean = body != null && body.ocean;
            double oceanBaseKpa = bodyOcean ? body.oceanDensity * 1000.0 : 0.0;
            bool useSpherical = CacheDragCubesUseSphericalRef(fi);

            var batchParams = new NativeAeroStats.AeroIntegrateParams
            {
                FrameVelX = frameVel.x,
                FrameVelY = frameVel.y,
                FrameVelZ = frameVel.z,
                BuoyancyWaterAngDrag = CacheBuoyancyWaterAngRef(fi),
                PseudoReDragMult = fi.pseudoReDragMult,
                OceanBaseKpa = oceanBaseKpa,
                Mach = machF,
                DragMult = CacheDragMultRef(fi),
                DragCubeMult = CacheDragCubeMultRef(fi),
                AngDragMult = CacheAngDragMultRef(fi),
                BodyLiftMult = CacheBodyLiftMultRef(fi),
                BodyLiftMachVal = bodyLiftMachVal,
                BodyOcean = bodyOcean ? (byte)1 : (byte)0,
                UseSpherical = useSpherical ? (byte)1 : (byte)0,
                ApplyDrag = CacheApplyDragRef(fi) ? (byte)1 : (byte)0,
                ApplyDragNonPhys = CacheApplyDragNonPhysRef(fi) ? (byte)1 : (byte)0
            };

            ForceMode forceMode = CacheDragUsesAccelRef(fi) ? ForceMode.Acceleration : ForceMode.Force;

            int sp = 0;
            _dfsStack[sp++] = root;
            int activeCount = 0;

            while (sp > 0)
            {
                Part p = _dfsStack[--sp];
                if (p == null) continue;

                Rigidbody partRb = p.rb;
                bool hasPartRb = !ReferenceEquals(partRb, null) && partRb != null;
                if (hasPartRb)
                {
                    if (hasIntegAccel)
                    {
                        partRb.AddForce(integAccel, ForceMode.Acceleration);
                    }
                    Vector3d pf = p.force;
                    if (pf.x != 0.0 || pf.y != 0.0 || pf.z != 0.0)
                    {
                        partRb.AddForce((Vector3)pf);
                    }
                    Vector3d pt = p.torque;
                    if (pt.x != 0.0 || pt.y != 0.0 || pt.z != 0.0)
                    {
                        partRb.AddTorque((Vector3)pt);
                    }
                    List<Part.ForceHolder> forces = p.forces;
                    if (forces != null)
                    {
                        for (int fiIdx = forces.Count - 1; fiIdx >= 0; fiIdx--)
                        {
                            Part.ForceHolder fh = forces[fiIdx];
                            partRb.AddForceAtPosition((Vector3)fh.force, (Vector3)fh.pos);
                        }
                    }
                }

                Rigidbody servoRb = p.servoRb;
                bool hasServoRb = !ReferenceEquals(servoRb, null) && servoRb != null;
                if (hasServoRb && hasIntegAccel)
                {
                    servoRb.AddForce(integAccel, ForceMode.Acceleration);
                }

                if (p.forces != null && p.forces.Count > 0) p.forces.Clear();
                p.force.Zero();
                p.torque.Zero();

                Rigidbody rbActive = hasPartRb ? partRb : p.Rigidbody;
                if (!ReferenceEquals(rbActive, null) && rbActive != null && p.partTransform != null)
                {
                    EnsureCapacity(activeCount + 1);
                    _activeParts[activeCount] = p;
                    _activeRbs[activeCount] = rbActive;
                    _partRbs[activeCount] = hasPartRb ? partRb : null;
                    _servoRbs[activeCount] = hasServoRb ? servoRb : null;

                    DragCubeList cubes = p.DragCubes;
                    bool cubesNone = cubes == null || DragNoneRef(cubes);

                    uint flags = 0;
                    if (cubesNone) flags |= NativeAeroStats.AeroInCubesNone;
                    if (p.ShieldedFromAirstream) flags |= NativeAeroStats.AeroInShielded;
                    if (hasPartRb) flags |= NativeAeroStats.AeroInHasRb;
                    if (p.angularDragByFI) flags |= NativeAeroStats.AeroInAngDragByFi;
                    if (ReferenceEquals(rbActive, partRb) || rbActive == partRb) flags |= NativeAeroStats.AeroInSameRbAsActive;
                    if (p.hasLiftModule) flags |= NativeAeroStats.AeroInHasLiftModule;
                    if (p.bodyLiftOnlyUnattachedLiftActual && p.bodyLiftOnlyProvider != null && p.bodyLiftOnlyProvider.IsLifting)
                    {
                        flags |= NativeAeroStats.AeroInSkipBodyLift;
                    }

                    Vector3 rbVel = rbActive.velocity;
                    Quaternion partRot = p.partTransform.rotation;

                    var inp = new NativeAeroStats.AeroIntegratePartInput
                    {
                        AtmDensity = p.atmDensity,
                        StaticPressureAtm = p.staticPressureAtm,
                        SubmergedPortion = p.submergedPortion,
                        SubmergedLiftScalar = p.submergedLiftScalar,
                        RbVelX = rbVel.x,
                        RbVelY = rbVel.y,
                        RbVelZ = rbVel.z,
                        PartRotX = partRot.x,
                        PartRotY = partRot.y,
                        PartRotZ = partRot.z,
                        PartRotW = partRot.w,
                        PrevExposedArea = !cubesNone ? cubes.ExposedArea : 0f,
                        MaxDrag = p.maximum_drag,
                        AngularDrag = p.angularDrag,
                        WaterAngularDragMult = p.waterAngularDragMultiplier,
                        BodyLiftMult = p.bodyLiftMultiplier,
                        DragModel = (uint)p.dragModel
                    };

                    if (!cubesNone && (flags & NativeAeroStats.AeroInShielded) == 0 && (p.atmDensity > 0.0 || p.submergedPortion > 0.0))
                    {
                        if (RotateDragVectorRef(cubes))
                        {
                            flags |= NativeAeroStats.AeroInRotateDragVec;
                            Quaternion dq = DragVectorRotationRef(cubes);
                            inp.DragRotX = dq.x;
                            inp.DragRotY = dq.y;
                            inp.DragRotZ = dq.z;
                            inp.DragRotW = dq.w;
                        }

                        uint curveSetId = DragCubePatch.ResolveCurveSetId(cubes);
                        inp.CurveSetId = curveSetId;
                        if (curveSetId != 0)
                        {
                            float[] occ = AreaOccludedRef(cubes);
                            float[] wd = WeightedDragRef(cubes);
                            float[] wdep = WeightedDepthRef(cubes);
                            if (occ != null && wd != null && wdep != null &&
                                occ.Length >= 6 && wd.Length >= 6 && wdep.Length >= 6)
                            {
                                for (int f = 0; f < 6; f++)
                                {
                                    inp.AreaOccluded[f] = occ[f];
                                    inp.WeightedDrag[f] = wd[f];
                                    inp.WeightedDepth[f] = wdep[f];
                                }
                            }
                            else
                            {
                                inp.CurveSetId = 0;
                            }
                        }
                    }

                    inp.Flags = flags;
                    _inBuf[activeCount] = inp;
                    activeCount++;
                }

                List<Part> children = p.children;
                if (children != null)
                {
                    int childCount = children.Count;
                    if (childCount > 0)
                    {
                        if (sp + childCount > _dfsStack.Length)
                        {
                            Array.Resize(ref _dfsStack, Math.Max(_dfsStack.Length * 2, sp + childCount));
                        }
                        for (int c = childCount - 1; c >= 0; c--)
                        {
                            Part child = children[c];
                            if (child != null && child.isAttached)
                            {
                                _dfsStack[sp++] = child;
                            }
                        }
                    }
                }
            }

            if (activeCount == 0)
            {
                return true;
            }

            if (NativeAeroStats.IntegrateAeroBatch(ref batchParams, _inBuf, activeCount, _outBuf) != 0)
            {
                return false;
            }

            for (int i = 0; i < activeCount; i++)
            {
                Part p = _activeParts[i];
                Rigidbody rbActive = _activeRbs[i];
                Rigidbody partRb = _partRbs[i];
                Rigidbody servoRb = _servoRbs[i];
                ref NativeAeroStats.AeroIntegratePartOutput o = ref _outBuf[i];

                p.exposedArea = o.ExposedArea;
                p.aerodynamicArea = o.AerodynamicArea;
                p.dynamicPressurekPa = o.DynamicPressureKpa;
                p.submergedDynamicPressurekPa = o.SubmergedDynamicPressureKpa;
                p.dragVector = new Vector3(o.DragVecX, o.DragVecY, o.DragVecZ);
                p.dragVectorSqrMag = o.DragVecSqrMag;
                p.dragVectorMag = o.DragVecMag;
                p.dragVectorDir = new Vector3(o.DragVecDirX, o.DragVecDirY, o.DragVecDirZ);
                p.dragVectorDirLocal = new Vector3(o.DragVecDirLocalX, o.DragVecDirLocalY, o.DragVecDirLocalZ);
                p.dragScalar = o.DragScalar;

                uint outFlags = o.OutFlags;
                DragCubeList pCubes = p.DragCubes;
                if (pCubes != null && (outFlags & NativeAeroStats.AeroOutUpdatedCubeData) != 0)
                {
                    ref DragCubeList.CubeData cd = ref CubeDataRef(pCubes);
                    cd.dragVector = new Vector3(o.CubeDragVecX, o.CubeDragVecY, o.CubeDragVecZ);
                    cd.liftForce = new Vector3(o.CubeLiftX, o.CubeLiftY, o.CubeLiftZ);
                    cd.area = o.CubeArea;
                    cd.areaDrag = o.CubeAreaDrag;
                    cd.depth = o.CubeDepth;
                    cd.crossSectionalArea = o.CubeCrossSectionalArea;
                    cd.exposedArea = o.CubeExposedArea;
                    cd.dragCoeff = o.CubeDragCoeff;
                    cd.taperDot = o.CubeTaperDot;
                }
                else if (pCubes != null && (outFlags & NativeAeroStats.AeroOutNeedSetDragFallback) != 0)
                {
                    pCubes.SetDrag(p.dragVectorDirLocal, machF);
                    p.aerodynamicArea = pCubes.Area;
                }

                if ((outFlags & NativeAeroStats.AeroOutWriteAngDrag) != 0)
                {
                    if (!cache.Slots.TryGetValue(p, out PartAeroSlot slot))
                    {
                        slot = new PartAeroSlot();
                        cache.Slots[p] = slot;
                    }
                    float finalAngDrag = o.FinalAngDrag;
                    int bits = FloatToBits(finalAngDrag);
                    bool hasServo = !ReferenceEquals(servoRb, null);
                    if (hasServo)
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

                if ((outFlags & NativeAeroStats.AeroOutApplyDrag) != 0)
                {
                    ApplyAeroDragFn(fi, p, rbActive, forceMode);
                }
                else if ((outFlags & NativeAeroStats.AeroOutNeedCalcDragFallback) != 0)
                {
                    double dragVal = CalcDragValueFn(fi, p) * fi.pseudoReDragMult;
                    if (!double.IsNaN(dragVal) && dragVal != 0.0)
                    {
                        double dryFrac = (outFlags & NativeAeroStats.AeroOutSubmerged) != 0
                            ? (p.submergedPortion >= 1.0 ? 0.0 : 1.0 - p.submergedPortion)
                            : 1.0;
                        p.dragScalar = (float)(p.dynamicPressurekPa * dragVal * dryFrac) * batchParams.DragMult;
                        ApplyAeroDragFn(fi, p, rbActive, forceMode);
                    }
                }

                if ((outFlags & (1u << 7)) != 0)
                {
                    p.bodyLiftScalar = o.BodyLiftScalar;
                }
                if ((outFlags & NativeAeroStats.AeroOutApplyLift) != 0)
                {
                    ApplyAeroLiftFn(fi, p, rbActive, forceMode);
                }
                else if ((outFlags & NativeAeroStats.AeroOutNeedSetDragFallback) != 0 &&
                         p.bodyLiftScalar != 0f &&
                         (_inBuf[i].Flags & (NativeAeroStats.AeroInCubesNone | NativeAeroStats.AeroInHasLiftModule | NativeAeroStats.AeroInSkipBodyLift)) == 0)
                {
                    Vector3 liftForce = p.DragCubes.LiftForce;
                    if (liftForce != Vector3.zero && !liftForce.IsInvalid())
                    {
                        ApplyAeroLiftFn(fi, p, rbActive, forceMode);
                    }
                }
            }

            return true;
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiIntegrate, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiIntegrateRust : MetricId.FiIntegrateStock, elapsed);
        }
    }
}
