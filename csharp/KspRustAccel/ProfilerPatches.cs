using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    internal static class ProfilerPatches
    {
        public static void Install(Harmony harmony)
        {
            PatchMethod(harmony, typeof(FlightIntegrator), "FixedUpdate", Type.EmptyTypes, nameof(PreFiFixed), nameof(PostFiFixed));
            PatchMethod(harmony, typeof(FlightIntegrator), "UpdateOcclusion", new[] { typeof(bool) }, nameof(PreOcc), nameof(PostOcc));
            PatchMethod(harmony, typeof(FlightIntegrator), "UpdateRadiation", new[] { typeof(PartThermalData) }, nameof(PreRadiation), nameof(PostRadiation));
            PatchMethod(harmony, typeof(FlightIntegrator), "UpdateConvection", new[] { typeof(PartThermalData) }, nameof(PreConvection), nameof(PostConvection));
            PatchMethod(harmony, typeof(DragCubeList), "SetDrag", new[] { typeof(Vector3), typeof(float) }, nameof(PreSetDrag), nameof(PostSetDrag));

            // Phase 1 probes for remaining CPU hotspot candidates.
            PatchMethod(harmony, typeof(PQS), "BuildNormals", new[] { typeof(PQ) }, nameof(PrePqsBuild), nameof(PostPqsBuild));
            PatchMethod(harmony, typeof(PQS), "UpdateEdgeNormals", new[] { typeof(PQ) }, nameof(PrePqsEdge), nameof(PostPqsEdge));
            PatchMethod(harmony, typeof(PatchedConics), "_CalculatePatch", null, nameof(PreCalcPatch), nameof(PostCalcPatch));
            PatchMethod(harmony, typeof(Orbit), "_SolveClosestApproach", null, nameof(PreSolveClosest), nameof(PostSolveClosest));
            PatchMethod(harmony, typeof(Orbit), "_SolveSOI_BSP", null, nameof(PreSolveSoi), nameof(PostSolveSoi));
            PatchMethod(harmony, typeof(PartSet), "ProcessRequest", new[] { typeof(Part), typeof(PartSet.ResourcePrioritySet), typeof(double), typeof(bool), typeof(bool), typeof(bool) }, nameof(PreProcessReq), nameof(PostProcessReq));
            PatchMethod(harmony, typeof(PartSet), "GetConnectedResourceTotals", new[] { typeof(int), typeof(double).MakeByRefType(), typeof(double).MakeByRefType(), typeof(double), typeof(bool), typeof(bool) }, nameof(PreConnRes), nameof(PostConnRes));
            PatchMethod(harmony, typeof(ModuleLiftingSurface), "FixedUpdate", Type.EmptyTypes, nameof(PreLiftSurf), nameof(PostLiftSurf));
            PatchMethod(harmony, typeof(ModuleControlSurface), "FixedUpdate", Type.EmptyTypes, nameof(PreCtrlSurf), nameof(PostCtrlSurf));
        }

        private static void PatchMethod(
            Harmony harmony,
            Type targetType,
            string methodName,
            Type[] paramTypes,
            string prefixName,
            string postfixName)
        {
            try
            {
                MethodInfo target = paramTypes == null
                    ? AccessTools.Method(targetType, methodName)
                    : AccessTools.Method(targetType, methodName, paramTypes);

                if (target == null)
                {
                    UnityEngine.Debug.LogWarning($"[KspRustAccel] Profiler could not locate {targetType.Name}.{methodName}");
                    return;
                }

                var prefix = new HarmonyMethod(typeof(ProfilerPatches), prefixName);
                var postfix = new HarmonyMethod(typeof(ProfilerPatches), postfixName);
                harmony.Patch(target, prefix: prefix, postfix: postfix);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[KspRustAccel] Profiler hook skipped for {targetType.Name}.{methodName}: {ex.Message}");
            }
        }

        private static void PreFiFixed(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostFiFixed(long __state) => RuntimeProfiler.Record(MetricId.FlightIntegratorFixedUpdate, Stopwatch.GetTimestamp() - __state);

        private static void PreOcc(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostOcc(long __state) => RuntimeProfiler.Record(MetricId.FiUpdateOcclusion, Stopwatch.GetTimestamp() - __state);

        private static void PreRadiation(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostRadiation(long __state) => RuntimeProfiler.Record(MetricId.UpdateRadiation, Stopwatch.GetTimestamp() - __state);

        private static void PreConvection(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostConvection(long __state) => RuntimeProfiler.Record(MetricId.UpdateConvection, Stopwatch.GetTimestamp() - __state);

        private static void PreSetDrag(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostSetDrag(long __state) => RuntimeProfiler.Record(MetricId.DragCubeSetDrag, Stopwatch.GetTimestamp() - __state);

        private static void PrePqsBuild(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostPqsBuild(long __state) => RuntimeProfiler.Record(MetricId.PqsBuildNormals, Stopwatch.GetTimestamp() - __state);

        private static void PrePqsEdge(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostPqsEdge(long __state) => RuntimeProfiler.Record(MetricId.PqsUpdateEdgeNormals, Stopwatch.GetTimestamp() - __state);

        private static void PreCalcPatch(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostCalcPatch(long __state) => RuntimeProfiler.Record(MetricId.PatchedConicsCalcPatch, Stopwatch.GetTimestamp() - __state);

        private static void PreSolveClosest(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostSolveClosest(long __state) => RuntimeProfiler.Record(MetricId.OrbitSolveClosest, Stopwatch.GetTimestamp() - __state);

        private static void PreSolveSoi(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostSolveSoi(long __state) => RuntimeProfiler.Record(MetricId.OrbitSolveSoi, Stopwatch.GetTimestamp() - __state);

        private static void PreProcessReq(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostProcessReq(long __state) => RuntimeProfiler.Record(MetricId.PartSetProcessReq, Stopwatch.GetTimestamp() - __state);

        private static void PreConnRes(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostConnRes(long __state) => RuntimeProfiler.Record(MetricId.PartSetConnectedRes, Stopwatch.GetTimestamp() - __state);

        private static void PreLiftSurf(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostLiftSurf(long __state) => RuntimeProfiler.Record(MetricId.ModLiftSurfaceFixed, Stopwatch.GetTimestamp() - __state);

        private static void PreCtrlSurf(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void PostCtrlSurf(long __state) => RuntimeProfiler.Record(MetricId.ModCtrlSurfaceFixed, Stopwatch.GetTimestamp() - __state);
    }
}
