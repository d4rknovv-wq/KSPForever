using System;
using System.Diagnostics;
using System.IO;
using HarmonyLib;
using KSP.Localization;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(ConfigNode))]
    internal static class ConfigNodePatch
    {
        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.ConfigNodeMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ConfigNode.Load), new[] { typeof(string), typeof(bool) })]
        private static bool LoadPrefix(
            string fileFullName,
            bool bypassLocalization,
            ref ConfigNode __result,
            out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;

            if (_mode == AccelMode.Off)
            {
                return true;
            }

            if (_mode == AccelMode.Rust)
            {
                if (!File.Exists(fileFullName))
                {
                    UnityEngine.Debug.LogWarning("File '" + fileFullName + "' does not exist");
                    __result = null;
                    RecordLoad(__state, isRust: true);
                    return false;
                }

                try
                {
                    ConfigNode node = NativeConfigNode.LoadFile(fileFullName);
                    if (node != null && !bypassLocalization && Localizer.Instance != null)
                    {
                        Localizer.TranslateBranch(node);
                    }
                    __result = node;
                    RecordLoad(__state, isRust: true);
                    return false;
                }
                catch (Exception ex)
                {
                    if (!_rustFaultLogged)
                    {
                        _rustFaultLogged = true;
                        UnityEngine.Debug.LogError($"[KspRustAccel] Rust ConfigNode.Load failed for '{fileFullName}', falling back to Stock: {ex}");
                    }
                    return true;
                }
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ConfigNode.Load), new[] { typeof(string), typeof(bool) })]
        private static void LoadPostfix(
            string fileFullName,
            bool bypassLocalization,
            ConfigNode __result,
            bool __runOriginal,
            long __state)
        {
            if (!__runOriginal) return;
            if (_mode == AccelMode.Shadow && File.Exists(fileFullName))
            {
                try
                {
                    ConfigNode rust = NativeConfigNode.LoadFile(fileFullName);
                    if (rust != null && !bypassLocalization && Localizer.Instance != null)
                    {
                        Localizer.TranslateBranch(rust);
                    }
                    if (!TreesEqual(__result, rust, out string diff) && _shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ConfigNode.Load mismatch in '{fileFullName}': {diff}");
                    }
                }
                catch (Exception ex)
                {
                    if (_shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Exception on '{fileFullName}': {ex}");
                    }
                }
            }

            RecordLoad(__state, isRust: false);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ConfigNode.Parse), new[] { typeof(string) })]
        private static bool ParsePrefix(string s, ref ConfigNode __result, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;

            if (_mode != AccelMode.Rust)
            {
                return true;
            }

            if (s == null)
            {
                return true;
            }

            try
            {
                __result = NativeConfigNode.ParseString(s);
                if (_profilerEnabled && __state > 0)
                {
                    RuntimeProfiler.Record(MetricId.ConfigNodeParse, Stopwatch.GetTimestamp() - __state);
                }
                return false;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust ConfigNode.Parse failed, falling back to Stock: {ex}");
                }
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ConfigNode.Parse), new[] { typeof(string) })]
        private static void ParsePostfix(string s, ConfigNode __result, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            if (_mode == AccelMode.Shadow && s != null)
            {
                try
                {
                    ConfigNode rust = NativeConfigNode.ParseString(s);
                    if (!TreesEqual(__result, rust, out string diff) && _shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] ConfigNode.Parse mismatch: {diff}");
                    }
                }
                catch (Exception ex)
                {
                    if (_shadowMismatchCount < _shadowLogLimit)
                    {
                        _shadowMismatchCount++;
                        UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] Parse exception: {ex}");
                    }
                }
            }

            if (_profilerEnabled && __state > 0)
            {
                RuntimeProfiler.Record(MetricId.ConfigNodeParse, Stopwatch.GetTimestamp() - __state);
            }
        }

        private static void RecordLoad(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.ConfigNodeLoad, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.ConfigNodeLoadRust : MetricId.ConfigNodeLoadStock, elapsed);
        }

        private static bool TreesEqual(ConfigNode a, ConfigNode b, out string diff)
        {
            if (a == null && b == null)
            {
                diff = null;
                return true;
            }
            if (a == null || b == null)
            {
                diff = $"null mismatch (stock={(a == null ? "null" : "non-null")}, rust={(b == null ? "null" : "non-null")})";
                return false;
            }
            if (!string.Equals(a.name, b.name, StringComparison.Ordinal))
            {
                diff = $"node name '{a.name}' vs '{b.name}'";
                return false;
            }
            if (a.values.Count != b.values.Count)
            {
                diff = $"node '{a.name}' values count {a.values.Count} vs {b.values.Count}";
                return false;
            }
            for (int i = 0; i < a.values.Count; i++)
            {
                ConfigNode.Value va = a.values[i];
                ConfigNode.Value vb = b.values[i];
                if (!string.Equals(va.name, vb.name, StringComparison.Ordinal) ||
                    !string.Equals(va.value, vb.value, StringComparison.Ordinal))
                {
                    diff = $"node '{a.name}' value[{i}] '{va.name}={va.value}' vs '{vb.name}={vb.value}'";
                    return false;
                }
            }
            if (a.nodes.Count != b.nodes.Count)
            {
                diff = $"node '{a.name}' child nodes count {a.nodes.Count} vs {b.nodes.Count}";
                return false;
            }
            for (int i = 0; i < a.nodes.Count; i++)
            {
                if (!TreesEqual(a.nodes[i], b.nodes[i], out diff))
                {
                    return false;
                }
            }
            diff = null;
            return true;
        }
    }
}
