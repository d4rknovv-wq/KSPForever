using System;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(Orbit), "UpdateFromUT", new[] { typeof(double) })]
    internal static class OrbitPatch
    {
        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.OrbitMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool UpdateFromUtPrefix(Orbit __instance, double UT, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;
            if (__instance.referenceBody == null) return true;
            if (__instance.eccentricity < 1.0 && double.IsInfinity(UT)) return true;

            try
            {
                NativeOrbit.OrbitInput inp = PackInput(__instance, UT);
                if (NativeOrbit.UpdateFromUT(ref inp, out NativeOrbit.OrbitOutput o) != 0)
                {
                    return true;
                }

                __instance.ObT = o.Obt;
                __instance.meanAnomaly = o.MeanAnomaly;
                __instance.eccentricAnomaly = o.EccentricAnomaly;
                __instance.trueAnomaly = o.TrueAnomaly;
                __instance.pos = new Vector3d(o.PosX, o.PosY, o.PosZ);
                __instance.vel = new Vector3d(o.VelX, o.VelY, o.VelZ);
                __instance.radius = o.Radius;
                __instance.orbitalSpeed = o.OrbitalSpeed;
                __instance.orbitalEnergy = o.OrbitalEnergy;
                __instance.altitude = o.Altitude;
                __instance.orbitPercent = o.OrbitPercent;
                __instance.timeToPe = o.TimeToPe;
                __instance.timeToAp = o.TimeToAp;

                __instance.debugPos = (Vector3)__instance.pos;
                __instance.debugVel = (Vector3)__instance.vel;
                __instance.debugH = (Vector3)__instance.h;
                __instance.debugAN = (Vector3)__instance.an;
                __instance.debugEccVec = (Vector3)__instance.eccVec;

                Record(__state, isRust: true);
                return false;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust Orbit.UpdateFromUT failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void UpdateFromUtPostfix(Orbit __instance, double UT, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow || __instance.referenceBody == null) return;
            if (__instance.eccentricity < 1.0 && double.IsInfinity(UT)) return;

            try
            {
                NativeOrbit.OrbitInput inp = PackInput(__instance, UT);
                if (NativeOrbit.UpdateFromUT(ref inp, out NativeOrbit.OrbitOutput o) != 0) return;

                if (!Approx(__instance.ObT, o.Obt) ||
                    !Approx(__instance.eccentricAnomaly, o.EccentricAnomaly) ||
                    !Approx(__instance.trueAnomaly, o.TrueAnomaly) ||
                    !Approx(__instance.pos.x, o.PosX) ||
                    !Approx(__instance.pos.y, o.PosY) ||
                    !Approx(__instance.pos.z, o.PosZ) ||
                    !Approx(__instance.vel.x, o.VelX) ||
                    !Approx(__instance.vel.y, o.VelY) ||
                    !Approx(__instance.vel.z, o.VelZ) ||
                    !Approx(__instance.radius, o.Radius) ||
                    !Approx(__instance.timeToPe, o.TimeToPe))
                {
                    if (_shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError(
                            $"[KspRustAccel][Shadow] Orbit.UpdateFromUT mismatch (e={__instance.eccentricity:F4}): " +
                            $"r=({__instance.radius:G8} vs {o.Radius:G8}) pos=({__instance.pos.x:G6} vs {o.PosX:G6})");
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Orbit exception: {ex}");
                }
            }
        }

        private static NativeOrbit.OrbitInput PackInput(Orbit orb, double ut)
        {
            CelestialBody body = orb.referenceBody;
            Planetarium.CelestialFrame zup = Planetarium.Zup;
            return new NativeOrbit.OrbitInput
            {
                Ut = ut,
                Epoch = orb.epoch,
                ObtAtEpoch = orb.ObTAtEpoch,
                Period = orb.period,
                MeanMotion = orb.meanMotion,
                Eccentricity = orb.eccentricity,
                SemiMajorAxis = orb.semiMajorAxis,
                GravParameter = body.gravParameter,
                BodyRadius = body.Radius,
                InitialRotation = body.initialRotation,
                RotPeriodRecip = body.rotPeriodRecip,
                DirectRotAngle = body.directRotAngle,
                FrameXx = orb.OrbitFrame.X.x,
                FrameXy = orb.OrbitFrame.X.y,
                FrameXz = orb.OrbitFrame.X.z,
                FrameYx = orb.OrbitFrame.Y.x,
                FrameYy = orb.OrbitFrame.Y.y,
                FrameYz = orb.OrbitFrame.Y.z,
                ZupXx = zup.X.x,
                ZupXy = zup.X.y,
                ZupXz = zup.X.z,
                ZupYx = zup.Y.x,
                ZupYy = zup.Y.y,
                ZupYz = zup.Y.z,
                ZupZx = zup.Z.x,
                ZupZy = zup.Z.y,
                ZupZz = zup.Z.z,
                InverseRotation = body.inverseRotation ? (byte)1 : (byte)0
            };
        }

        private static bool Approx(double a, double b)
        {
            if (double.IsPositiveInfinity(a) && double.IsPositiveInfinity(b)) return true;
            if (double.IsNegativeInfinity(a) && double.IsNegativeInfinity(b)) return true;
            double d = Math.Abs(a - b);
            return d <= Math.Max(1e-6, 1e-6 * Math.Abs(a));
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.OrbitUpdateFromUT, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.OrbitUpdateFromUTRust : MetricId.OrbitUpdateFromUTStock, elapsed);
        }
    }

    [HarmonyPatch(typeof(Orbit), "UpdateFromFixedVectors", new[] { typeof(Vector3d), typeof(Vector3d), typeof(CelestialBody), typeof(double) })]
    internal static class OrbitFixedVecPatch
    {
        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.OrbitMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool Prefix(Orbit __instance, Vector3d pos, Vector3d vel, CelestialBody refBody, double UT, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;
            if (refBody == null) return true;

            try
            {
                NativeOrbit.OrbitFixedVecInput inp = PackInput(pos, vel, refBody, UT);
                if (NativeOrbit.UpdateFromFixedVectors(ref inp, out NativeOrbit.OrbitFixedVecOutput o) != 0)
                {
                    return true;
                }

                __instance.referenceBody = refBody;
                __instance.h = new Vector3d(o.HLocalX, o.HLocalY, o.HLocalZ);
                __instance.an = new Vector3d(o.AnX, o.AnY, o.AnZ);
                __instance.eccVec = new Vector3d(o.EccVecX, o.EccVecY, o.EccVecZ);
                __instance.OrbitFrame.X = new Vector3d(o.FrameXx, o.FrameXy, o.FrameXz);
                __instance.OrbitFrame.Y = new Vector3d(o.FrameYx, o.FrameYy, o.FrameYz);
                __instance.OrbitFrame.Z = new Vector3d(o.FrameZx, o.FrameZy, o.FrameZz);
                __instance.pos = new Vector3d(o.PosX, o.PosY, o.PosZ);
                __instance.vel = new Vector3d(o.VelX, o.VelY, o.VelZ);
                __instance.inclination = o.Inclination;
                __instance.LAN = o.Lan;
                __instance.eccentricity = o.Eccentricity;
                __instance.orbitalEnergy = o.OrbitalEnergy;
                __instance.semiMajorAxis = o.SemiMajorAxis;
                __instance.argumentOfPeriapsis = o.ArgumentOfPeriapsis;
                __instance.meanMotion = o.MeanMotion;
                __instance.trueAnomaly = o.TrueAnomaly;
                __instance.eccentricAnomaly = o.EccentricAnomaly;
                __instance.meanAnomaly = o.MeanAnomaly;
                __instance.meanAnomalyAtEpoch = o.MeanAnomaly;
                __instance.ObT = o.Obt;
                __instance.ObTAtEpoch = o.Obt;
                __instance.period = o.Period;
                __instance.orbitPercent = o.OrbitPercent;
                __instance.timeToPe = o.TimeToPe;
                __instance.timeToAp = o.TimeToAp;
                __instance.radius = o.Radius;
                __instance.altitude = o.Altitude;
                __instance.epoch = UT;

                __instance.debugPos = (Vector3)__instance.pos;
                __instance.debugVel = (Vector3)__instance.vel;
                __instance.debugH = (Vector3)__instance.h;
                __instance.debugAN = (Vector3)__instance.an;
                __instance.debugEccVec = (Vector3)__instance.eccVec;
                __instance.OrbitFrameX = (Vector3)__instance.OrbitFrame.X;
                __instance.OrbitFrameY = (Vector3)__instance.OrbitFrame.Y;
                __instance.OrbitFrameZ = (Vector3)__instance.OrbitFrame.Z;

                Record(__state, isRust: true);
                return false;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust Orbit.UpdateFromFixedVectors failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Orbit __instance, Vector3d pos, Vector3d vel, CelestialBody refBody, double UT, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow || refBody == null) return;
            try
            {
                NativeOrbit.OrbitFixedVecInput inp = PackInput(pos, vel, refBody, UT);
                if (NativeOrbit.UpdateFromFixedVectors(ref inp, out NativeOrbit.OrbitFixedVecOutput o) != 0) return;

                if (!Approx(__instance.semiMajorAxis, o.SemiMajorAxis) ||
                    !Approx(__instance.eccentricity, o.Eccentricity) ||
                    !Approx(__instance.inclination, o.Inclination) ||
                    !Approx(__instance.trueAnomaly, o.TrueAnomaly))
                {
                    if (_shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError(
                            $"[KspRustAccel][Shadow] Orbit.UpdateFromFixedVectors mismatch: " +
                            $"sma=({__instance.semiMajorAxis:G8} vs {o.SemiMajorAxis:G8}) e=({__instance.eccentricity:G8} vs {o.Eccentricity:G8})");
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Orbit.UpdateFromFixedVectors exception: {ex}");
                }
            }
        }

        private static NativeOrbit.OrbitFixedVecInput PackInput(Vector3d pos, Vector3d vel, CelestialBody refBody, double ut)
        {
            Planetarium.CelestialFrame zup = Planetarium.Zup;
            return new NativeOrbit.OrbitFixedVecInput
            {
                PosX = pos.x,
                PosY = pos.y,
                PosZ = pos.z,
                VelX = vel.x,
                VelY = vel.y,
                VelZ = vel.z,
                GravParameter = refBody.gravParameter,
                BodyRadius = refBody.Radius,
                Ut = ut,
                ZupXx = zup.X.x,
                ZupXy = zup.X.y,
                ZupXz = zup.X.z,
                ZupYx = zup.Y.x,
                ZupYy = zup.Y.y,
                ZupYz = zup.Y.z,
                ZupZx = zup.Z.x,
                ZupZy = zup.Z.y,
                ZupZz = zup.Z.z
            };
        }

        private static bool Approx(double a, double b)
        {
            if (double.IsPositiveInfinity(a) && double.IsPositiveInfinity(b)) return true;
            if (double.IsNegativeInfinity(a) && double.IsNegativeInfinity(b)) return true;
            double d = Math.Abs(a - b);
            return d <= Math.Max(1e-6, 1e-6 * Math.Abs(a));
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.OrbitUpdateFixed, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.OrbitUpdateFixedRust : MetricId.OrbitUpdateFixedStock, elapsed);
        }
    }
}
