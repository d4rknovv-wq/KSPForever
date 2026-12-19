using System;
using System.IO;
using UnityEngine;

namespace KspRustAccel
{
    internal enum AccelMode
    {
        Off,
        Shadow,
        Rust
    }

    internal sealed class AccelConfig
    {
        public AccelMode ConfigNodeMode { get; private set; } = AccelMode.Rust;
        public AccelMode DragCubeMode { get; private set; } = AccelMode.Rust;
        public AccelMode OcclusionMode { get; private set; } = AccelMode.Rust;
        public AccelMode OccConvectionMode { get; private set; } = AccelMode.Rust;
        public AccelMode ConductionMode { get; private set; } = AccelMode.Rust;
        public AccelMode ThermalPassMode { get; private set; } = AccelMode.Rust;
        public AccelMode ThermoFullMode { get; private set; } = AccelMode.Rust;
        public AccelMode DragSetupMode { get; private set; } = AccelMode.Rust;
        public AccelMode AeroMode { get; private set; } = AccelMode.Rust;
        public AccelMode MassStatsMode { get; private set; } = AccelMode.Rust;
        public AccelMode OrbitMode { get; private set; } = AccelMode.Rust;
        public AccelMode VesselStatsMode { get; private set; } = AccelMode.Rust;
        public AccelMode BuoyancyMode { get; private set; } = AccelMode.Rust;
        public AccelMode PqsMode { get; private set; } = AccelMode.Rust;
        public int GcHeapPaddingMb { get; private set; } = 256;
        public int GcIncrementalSliceMs { get; private set; } = 2;
        public GfxMode GfxMode { get; set; } = GfxMode.Taau;
        public GfxQuality GfxQuality { get; set; } = GfxQuality.NativeAA;
        public float GfxSharpness { get; set; } = 0.50f;
        public GfxReflexMode GfxReflex { get; set; } = GfxReflexMode.On;
        public GfxFrameGenMode GfxFrameGen { get; set; } = GfxFrameGenMode.Off;
        public GfxDlssPreset GfxDlssPreset { get; set; } = GfxDlssPreset.PresetM;
        public GfxDlssgSubMode GfxDlssgMode { get; set; } = GfxDlssgSubMode.On;
        public GfxDlssgPreset GfxDlssgPreset { get; set; } = GfxDlssgPreset.PresetB;
        public int GfxFgMultiplier { get; set; } = 2;
        public bool ProfilerEnabled { get; private set; } = true;
        public KeyCode OverlayHotkey { get; private set; } = KeyCode.F11;
        public string UiLanguage { get; set; } = "en";
        public int ShadowLogLimit { get; private set; } = 20;

        public static AccelConfig Load(string cfgPath)
        {
            var cfg = new AccelConfig();
            if (!File.Exists(cfgPath))
            {
                return cfg;
            }

            // Simple key = value parser so we never recurse into ConfigNode.Load during startup.
            foreach (string raw in File.ReadAllLines(cfgPath))
            {
                int commentIdx = raw.IndexOf("//", StringComparison.Ordinal);
                string line = (commentIdx >= 0 ? raw.Substring(0, commentIdx) : raw).Trim();
                if (line.Length == 0) continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                if (string.Equals(key, "ConfigNodeMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.ConfigNodeMode = mode;
                    }
                }
                else if (string.Equals(key, "DragCubeMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.DragCubeMode = mode;
                    }
                }
                else if (string.Equals(key, "OcclusionMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.OcclusionMode = mode;
                    }
                }
                else if (string.Equals(key, "ConductionMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.ConductionMode = mode;
                    }
                }
                else if (string.Equals(key, "MassStatsMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.MassStatsMode = mode;
                    }
                }
                else if (string.Equals(key, "OccConvectionMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.OccConvectionMode = mode;
                    }
                }
                else if (string.Equals(key, "OrbitMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.OrbitMode = mode;
                    }
                }
                else if (string.Equals(key, "ThermalPassMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.ThermalPassMode = mode;
                    }
                }
                else if (string.Equals(key, "ThermoFullMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.ThermoFullMode = mode;
                    }
                }
                else if (string.Equals(key, "DragSetupMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.DragSetupMode = mode;
                    }
                }
                else if (string.Equals(key, "AeroMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.AeroMode = mode;
                    }
                }
                else if (string.Equals(key, "VesselStatsMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.VesselStatsMode = mode;
                    }
                }
                else if (string.Equals(key, "BuoyancyMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.BuoyancyMode = mode;
                    }
                }
                else if (string.Equals(key, "PqsMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out AccelMode mode))
                    {
                        cfg.PqsMode = mode;
                    }
                }
                else if (string.Equals(key, "GcHeapPaddingMb", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(val, out int mb) && mb >= 0)
                    {
                        cfg.GcHeapPaddingMb = mb;
                    }
                }
                else if (string.Equals(key, "GcIncrementalSliceMs", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(val, out int ms) && ms >= 0)
                    {
                        cfg.GcIncrementalSliceMs = ms;
                    }
                }
                else if (string.Equals(key, "GfxMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxMode gm))
                    {
                        cfg.GfxMode = gm;
                    }
                }
                else if (string.Equals(key, "GfxQuality", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxQuality gq))
                    {
                        cfg.GfxQuality = gq;
                    }
                }
                else if (string.Equals(key, "GfxSharpness", StringComparison.OrdinalIgnoreCase))
                {
                    if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sh))
                    {
                        cfg.GfxSharpness = Mathf.Clamp(sh, 0f, 2f);
                    }
                }
                else if (string.Equals(key, "GfxReflex", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxReflexMode rm))
                    {
                        cfg.GfxReflex = rm;
                    }
                }
                else if (string.Equals(key, "GfxFrameGen", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxFrameGenMode fgm))
                    {
                        cfg.GfxFrameGen = fgm;
                    }
                }
                else if (string.Equals(key, "GfxDlssPreset", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxDlssPreset dp))
                    {
                        cfg.GfxDlssPreset = dp;
                    }
                    else
                    {
                        string up = val.Trim().ToUpperInvariant();
                        if (up == "K") cfg.GfxDlssPreset = GfxDlssPreset.PresetK;
                        else if (up == "J") cfg.GfxDlssPreset = GfxDlssPreset.PresetJ;
                        else if (up == "AUTO" || up == "DEFAULT") cfg.GfxDlssPreset = GfxDlssPreset.Auto;
                        else if (up == "E") cfg.GfxDlssPreset = GfxDlssPreset.PresetE;
                        else if (up == "F") cfg.GfxDlssPreset = GfxDlssPreset.PresetF;
                        else if (up == "L") cfg.GfxDlssPreset = GfxDlssPreset.PresetL;
                        else if (up == "M") cfg.GfxDlssPreset = GfxDlssPreset.PresetM;
                    }
                }
                else if (string.Equals(key, "GfxDlssgMode", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxDlssgSubMode dm))
                    {
                        cfg.GfxDlssgMode = dm;
                    }
                }
                else if (string.Equals(key, "GfxDlssgPreset", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out GfxDlssgPreset dgp))
                    {
                        cfg.GfxDlssgPreset = dgp;
                    }
                    else
                    {
                        string up = val.Trim().ToUpperInvariant();
                        if (up == "A") cfg.GfxDlssgPreset = GfxDlssgPreset.PresetA;
                        else if (up == "B") cfg.GfxDlssgPreset = GfxDlssgPreset.PresetB;
                        else if (up == "C") cfg.GfxDlssgPreset = GfxDlssgPreset.PresetC;
                    }
                }
                else if (string.Equals(key, "GfxFgMultiplier", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(val, out int mult))
                    {
                        cfg.GfxFgMultiplier = Mathf.Clamp(mult, 2, 6);
                    }
                }
                else if (string.Equals(key, "ProfilerEnabled", StringComparison.OrdinalIgnoreCase))
                {
                    if (bool.TryParse(val, out bool enabled))
                    {
                        cfg.ProfilerEnabled = enabled;
                    }
                }
                else if (string.Equals(key, "OverlayHotkey", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse(val, true, out KeyCode kc))
                    {
                        cfg.OverlayHotkey = kc;
                    }
                }
                else if (string.Equals(key, "UiLanguage", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.UiLanguage = string.Equals(val, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
                }
                else if (string.Equals(key, "ShadowLogLimit", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(val, out int limit) && limit >= 0)
                    {
                        cfg.ShadowLogLimit = limit;
                    }
                }
            }

            return cfg;
        }

        public void SaveGfxSettings(string cfgPath)
        {
            if (string.IsNullOrEmpty(cfgPath)) return;
            var lines = File.Exists(cfgPath)
                ? new System.Collections.Generic.List<string>(File.ReadAllLines(cfgPath))
                : new System.Collections.Generic.List<string> { "KSP_RUST_ACCEL", "{", "}" };

            SetOrInsert(lines, "GfxMode", GfxMode.ToString());
            SetOrInsert(lines, "GfxQuality", GfxQuality.ToString());
            SetOrInsert(lines, "GfxSharpness", GfxSharpness.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            SetOrInsert(lines, "GfxReflex", GfxReflex.ToString());
            SetOrInsert(lines, "GfxFrameGen", GfxFrameGen.ToString());
            SetOrInsert(lines, "GfxDlssPreset", GfxDlssPreset.ToString());
            SetOrInsert(lines, "GfxDlssgMode", GfxDlssgMode.ToString());
            SetOrInsert(lines, "GfxDlssgPreset", GfxDlssgPreset.ToString());
            SetOrInsert(lines, "GfxFgMultiplier", GfxFgMultiplier.ToString());
            SetOrInsert(lines, "UiLanguage", string.Equals(UiLanguage, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en");
            File.WriteAllLines(cfgPath, lines.ToArray());
        }

        private static void SetOrInsert(System.Collections.Generic.List<string> lines, string key, string value)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith(key + " ", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = $"    {key} = {value}";
                    return;
                }
            }
            int closeIdx = lines.FindLastIndex(l => l.Trim() == "}");
            if (closeIdx >= 0)
            {
                lines.Insert(closeIdx, $"    {key} = {value}");
            }
            else
            {
                lines.Add($"    {key} = {value}");
            }
        }
    }
}
