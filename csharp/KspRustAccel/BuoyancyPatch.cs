using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(PartBuoyancy), "FixedUpdate")]
    internal static class BuoyancyPatch
    {
        private static readonly AccessTools.FieldRef<PartBuoyancy, Part> PartRef =
            AccessTools.FieldRefAccess<PartBuoyancy, Part>("part");

        private sealed class DryState
        {
            public bool ConfirmedNotInvoking;
        }

        private static readonly ConditionalWeakTable<PartBuoyancy, DryState> DryCache =
            new ConditionalWeakTable<PartBuoyancy, DryState>();

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.BuoyancyMode;
            _profilerEnabled = config.ProfilerEnabled;
        }

        [HarmonyPrefix]
        private static bool Prefix(PartBuoyancy __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                if (TryRunDryFastPath(__instance))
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
                    UnityEngine.Debug.LogError($"[KspRustAccel] Fast PartBuoyancy.FixedUpdate failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);
        }

        private static bool TryRunDryFastPath(PartBuoyancy pb)
        {
            pb.dead = false;
            if (!FlightGlobals.ready) return true;

            Part part = PartRef(pb);
            if (ReferenceEquals(part, null) || part == null) return true;
            Vessel vessel = part.vessel;
            if (ReferenceEquals(vessel, null) || vessel == null) return true;
            CelestialBody body = vessel.mainBody;
            if (ReferenceEquals(body, null) || body == null) return true;

            pb.body = body;
            if (!body.ocean || ReferenceEquals(part.rb, null) || part.rb == null)
            {
                return true;
            }

            double safeAlt = Math.Max(40.0, (double)vessel.vesselSize.magnitude + 20.0);
            bool drySafe = vessel.altitude > safeAlt;

            if (drySafe &&
                !vessel.Splashed &&
                !pb.splashed &&
                !pb.wasSplashed &&
                pb.submergedPortion == 0.0 &&
                pb.liftScalar <= 0.0 &&
                pb.splashedCounter == 0.0 &&
                pb.dragScalar >= PhysicsGlobals.BuoyancyWaterDragScalar)
            {
                DryState st = DryCache.GetOrCreateValue(pb);
                if (!st.ConfirmedNotInvoking)
                {
                    if (pb.IsInvoking())
                    {
                        return false;
                    }
                    st.ConfirmedNotInvoking = true;
                }

                double d = -vessel.altitude + vessel.waterOffset + pb.waterLevel;
                pb.depth = d;
                pb.minDepth = d;
                pb.maxDepth = d;
                part.depth = d;
                part.minDepth = d;
                part.maxDepth = d;
                part.WaterContact = false;
                part.submergedPortion = 0.0;
                part.submergedDragScalar = pb.dragScalar;
                part.submergedLiftScalar = 0.0;
                return true;
            }

            DryState s = DryCache.GetOrCreateValue(pb);
            s.ConfirmedNotInvoking = false;
            return false;
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.PartBuoyancyFixed, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.PartBuoyancyFixedRust : MetricId.PartBuoyancyFixedStock, elapsed);
        }
    }
}
