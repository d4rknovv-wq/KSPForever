using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(VesselPrecalculate), "CalculatePhysicsStats")]
    internal static class VesselStatsPatch
    {
        private static readonly AccessTools.FieldRef<VesselPrecalculate, Vessel> VesselRef =
            AccessTools.FieldRefAccess<VesselPrecalculate, Vessel>("vessel");

        private static readonly AccessTools.FieldRef<VesselPrecalculate, bool> FirstStatsRunCompleteRef =
            AccessTools.FieldRefAccess<VesselPrecalculate, bool>("firstStatsRunComplete");

        private static NativeVesselStats.VesselPhysPartInput[] _partBuf =
            new NativeVesselStats.VesselPhysPartInput[256];

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.VesselStatsMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool Prefix(VesselPrecalculate __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            Vessel v = VesselRef(__instance);
            if (v == null || !v.loaded) return true;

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
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust VesselPrecalculate.CalculatePhysicsStats failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(VesselPrecalculate __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            RunShadow(__instance);
        }

        private static int PackParts(Vessel vessel, out NativeVesselStats.VesselPhysParams physParams)
        {
            physParams = default;
            if (vessel == null || !vessel.loaded) return -1;

            List<Part> parts = vessel.parts;
            if (parts == null) return -1;
            int totalParts = parts.Count;
            if (totalParts == 0) return 0;

            Transform refTr = vessel.ReferenceTransform;
            if (refTr == null) return -1;

            if (vessel.packed)
            {
                Physics.SyncTransforms();
            }

            if (_partBuf.Length < totalParts)
            {
                _partBuf = new NativeVesselStats.VesselPhysPartInput[Math.Max(totalParts, _partBuf.Length * 2)];
            }

            Quaternion refRot = refTr.rotation;
            Vector3d frameVel = Krakensbane.GetFrameVelocity();
            physParams = new NativeVesselStats.VesselPhysParams
            {
                RefRotX = refRot.x,
                RefRotY = refRot.y,
                RefRotZ = refRot.z,
                RefRotW = refRot.w,
                FrameVelX = frameVel.x,
                FrameVelY = frameVel.y,
                FrameVelZ = frameVel.z,
                Packed = vessel.packed ? (byte)1 : (byte)0
            };

            int n = 0;
            for (int i = 0; i < totalParts; i++)
            {
                Part p = parts[i];
                Rigidbody rb = p.rb;
                if (ReferenceEquals(rb, null) || rb == null) continue;

                Vector3 wcom = rb.worldCenterOfMass;
                Vector3 vel = rb.velocity;
                Vector3 angVel = rb.angularVelocity;
                Vector3 rbPos = rb.position;
                Quaternion partRot = p.transform.rotation;
                Vector3 inertia = rb.inertiaTensor;
                Quaternion inertiaRot = rb.inertiaTensorRotation;

                _partBuf[n++] = new NativeVesselStats.VesselPhysPartInput
                {
                    PhysicsMass = p.physicsMass,
                    RbMass = rb.mass,
                    WcomX = wcom.x,
                    WcomY = wcom.y,
                    WcomZ = wcom.z,
                    VelX = vel.x,
                    VelY = vel.y,
                    VelZ = vel.z,
                    AngVelX = angVel.x,
                    AngVelY = angVel.y,
                    AngVelZ = angVel.z,
                    RbPosX = rbPos.x,
                    RbPosY = rbPos.y,
                    RbPosZ = rbPos.z,
                    PartRotX = partRot.x,
                    PartRotY = partRot.y,
                    PartRotZ = partRot.z,
                    PartRotW = partRot.w,
                    InertiaX = inertia.x,
                    InertiaY = inertia.y,
                    InertiaZ = inertia.z,
                    InertiaRotX = inertiaRot.x,
                    InertiaRotY = inertiaRot.y,
                    InertiaRotZ = inertiaRot.z,
                    InertiaRotW = inertiaRot.w
                };
            }
            return n;
        }

        private static bool TryRunRust(VesselPrecalculate vp)
        {
            Vessel vessel = VesselRef(vp);
            int n = PackParts(vessel, out NativeVesselStats.VesselPhysParams physParams);
            if (n < 0) return false;
            if (n == 0)
            {
                return false;
            }

            if (NativeVesselStats.Compute(ref physParams, _partBuf, n, out NativeVesselStats.VesselPhysOutput o) != 0)
            {
                return false;
            }
            if (o.HasMass == 0)
            {
                return false;
            }

            vessel.totalMass = o.TotalMass;
            vessel.CoMD = new Vector3d(o.ComDX, o.ComDY, o.ComDZ);
            vessel.rb_velocityD = new Vector3d(o.RbVelDX, o.RbVelDY, o.RbVelDZ);
            vessel.velocityD = new Vector3d(o.VelDX, o.VelDY, o.VelDZ);
            vessel.CoM = (Vector3)vessel.CoMD;
            vessel.localCoM = vessel.vesselTransform.InverseTransformPoint(vessel.CoM);
            vessel.rb_velocity = (Vector3)vessel.rb_velocityD;
            vessel.angularVelocityD = new Vector3d(o.AngVelDX, o.AngVelDY, o.AngVelDZ);
            vessel.angularVelocity = (Vector3)vessel.angularVelocityD;

            if (o.HasMoi != 0)
            {
                vessel.MOI = new Vector3(o.MoiX, o.MoiY, o.MoiZ);
                vessel.angularMomentum = new Vector3(o.AngMomX, o.AngMomY, o.AngMomZ);
            }
            else
            {
                vessel.MOI = Vector3.zero;
                vessel.angularMomentum = Vector3.zero;
            }

            FirstStatsRunCompleteRef(vp) = true;
            return true;
        }

        private static void RunShadow(VesselPrecalculate vp)
        {
            try
            {
                Vessel vessel = VesselRef(vp);
                int n = PackParts(vessel, out NativeVesselStats.VesselPhysParams physParams);
                if (n <= 0) return;
                if (NativeVesselStats.Compute(ref physParams, _partBuf, n, out NativeVesselStats.VesselPhysOutput o) != 0) return;
                if (o.HasMass == 0) return;

                double errMass = Math.Abs(vessel.totalMass - o.TotalMass) / Math.Max(1.0, Math.Abs(vessel.totalMass));
                double errMoi = o.HasMoi != 0
                    ? Math.Abs(vessel.MOI.x - o.MoiX) / Math.Max(1.0, Math.Abs(vessel.MOI.x))
                    : 0.0;
                if ((errMass > 1e-9 || errMoi > 1e-4) && _shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError(
                        $"[KspRustAccel][Shadow] VesselStats mismatch on '{vessel.vesselName}': " +
                        $"mass=({vessel.totalMass:G9} vs {o.TotalMass:G9}), moiX=({vessel.MOI.x:G6} vs {o.MoiX:G6})");
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] VesselStats exception: {ex}");
                }
            }
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.VesselPhysStats, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.VesselPhysStatsRust : MetricId.VesselPhysStatsStock, elapsed);
        }
    }
}
