using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(PQS), "BuildNormals", new[] { typeof(PQ) })]
    internal static class PqsNormalsPatch
    {
        private static readonly FieldInfo TriNormalsField =
            AccessTools.Field(typeof(PQS), "triNormals");

        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.PqsMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        private static bool Prefix(PQ quad, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust || quad == null) return true;

            try
            {
                Vector3d[] verts = PQS.verts;
                int[][] idxArr = PQS.cacheIndices;
                int vc = PQS.cacheVertCount;
                int tc = PQS.cacheTriCount;
                Vector3[] vertNormals = quad.vertNormals;
                Vector3[] triNormals = TriNormalsField != null
                    ? TriNormalsField.GetValue(null) as Vector3[]
                    : null;

                if (verts == null || idxArr == null || idxArr.Length == 0 || idxArr[0] == null || vertNormals == null)
                {
                    return true;
                }

                int rc = NativePqsNormals.BuildNormals(verts, vc, idxArr[0], tc, triNormals, vertNormals);
                if (rc == 0)
                {
                    if (_profilerEnabled)
                    {
                        RuntimeProfiler.Record(MetricId.PqsBuildNormals, Stopwatch.GetTimestamp() - __state);
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] PqsNormalsPatch Rust fault, falling back to C#: {ex}");
                }
            }

            return true;
        }

        [HarmonyPostfix]
        private static void Postfix(PQ quad, long __state, bool __runOriginal)
        {
            if (!__runOriginal) return;

            if (_profilerEnabled)
            {
                RuntimeProfiler.Record(MetricId.PqsBuildNormals, Stopwatch.GetTimestamp() - __state);
            }

            if (_mode == AccelMode.Shadow && quad != null && _shadowMismatchCount < _shadowLogLimit)
            {
                try
                {
                    Vector3d[] verts = PQS.verts;
                    int[][] idxArr = PQS.cacheIndices;
                    int vc = PQS.cacheVertCount;
                    int tc = PQS.cacheTriCount;
                    Vector3[] stockNorms = quad.vertNormals;
                    if (verts == null || idxArr == null || idxArr.Length == 0 || idxArr[0] == null || stockNorms == null || vc <= 0)
                    {
                        return;
                    }

                    var rustNorms = new Vector3[vc];
                    int rc = NativePqsNormals.BuildNormals(verts, vc, idxArr[0], tc, null, rustNorms);
                    if (rc != 0) return;

                    float maxDiff = 0f;
                    for (int i = 0; i < vc; i++)
                    {
                        float d = (stockNorms[i] - rustNorms[i]).magnitude;
                        if (d > maxDiff) maxDiff = d;
                    }
                    if (maxDiff > 1e-4f)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogWarning($"[KspRustAccel] PqsNormals Shadow mismatch maxDiff={maxDiff:E3}");
                    }
                }
                catch
                {
                }
            }
        }
    }
}
