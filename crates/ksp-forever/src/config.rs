use std::fs;
use std::path::Path;

#[derive(Clone, Debug, PartialEq)]
pub struct KspRustConfig {
    pub config_node_mode: String,
    pub drag_cube_mode: String,
    pub occlusion_mode: String,
    pub occ_convection_mode: String,
    pub conduction_mode: String,
    pub thermal_pass_mode: String,
    pub thermo_full_mode: String,
    pub drag_setup_mode: String,
    pub aero_mode: String,
    pub mass_stats_mode: String,
    pub orbit_mode: String,
    pub vessel_stats_mode: String,
    pub buoyancy_mode: String,
    pub pqs_mode: String,
    pub gc_heap_padding_mb: u32,
    pub gc_incremental_slice_ms: u32,
    pub gfx_mode: String,
    pub gfx_quality: String,
    pub gfx_sharpness: f32,
    pub gfx_reflex: String,
    pub gfx_frame_gen: String,
    pub gfx_dlss_preset: String,
    pub gfx_dlssg_mode: String,
    pub gfx_dlssg_preset: String,
    pub gfx_fg_multiplier: u32,
    pub profiler_enabled: bool,
    pub overlay_hotkey: String,
    pub ui_language: String,
}

impl Default for KspRustConfig {
    fn default() -> Self {
        Self {
            config_node_mode: "Rust".into(),
            drag_cube_mode: "Rust".into(),
            occlusion_mode: "Rust".into(),
            occ_convection_mode: "Rust".into(),
            conduction_mode: "Rust".into(),
            thermal_pass_mode: "Rust".into(),
            thermo_full_mode: "Rust".into(),
            drag_setup_mode: "Rust".into(),
            aero_mode: "Rust".into(),
            mass_stats_mode: "Rust".into(),
            orbit_mode: "Rust".into(),
            vessel_stats_mode: "Rust".into(),
            buoyancy_mode: "Rust".into(),
            pqs_mode: "Rust".into(),
            gc_heap_padding_mb: 256,
            gc_incremental_slice_ms: 2,
            gfx_mode: "Taau".into(),
            gfx_quality: "NativeAA".into(),
            gfx_sharpness: 0.50,
            gfx_reflex: "On".into(),
            gfx_frame_gen: "Off".into(),
            gfx_dlss_preset: "PresetM".into(),
            gfx_dlssg_mode: "On".into(),
            gfx_dlssg_preset: "PresetB".into(),
            gfx_fg_multiplier: 2,
            profiler_enabled: true,
            overlay_hotkey: "F11".into(),
            ui_language: "en".into(),
        }
    }
}

impl KspRustConfig {
    pub fn load(path: &Path) -> Self {
        let mut cfg = Self::default();
        let Ok(text) = fs::read_to_string(path) else {
            return cfg;
        };

        for raw in text.lines() {
            let line = raw.split("//").next().unwrap_or("").trim();
            if line.is_empty() {
                continue;
            }
            let Some((k, v)) = line.split_once('=') else {
                continue;
            };
            let key = k.trim();
            let val = v.trim();
            match key.to_ascii_lowercase().as_str() {
                "confignodemode" => cfg.config_node_mode = val.into(),
                "dragcubemode" => cfg.drag_cube_mode = val.into(),
                "occlusionmode" => cfg.occlusion_mode = val.into(),
                "occconvectionmode" => cfg.occ_convection_mode = val.into(),
                "conductionmode" => cfg.conduction_mode = val.into(),
                "thermalpassmode" => cfg.thermal_pass_mode = val.into(),
                "thermofullmode" => cfg.thermo_full_mode = val.into(),
                "dragsetupmode" => cfg.drag_setup_mode = val.into(),
                "aeromode" => cfg.aero_mode = val.into(),
                "massstatsmode" => cfg.mass_stats_mode = val.into(),
                "orbitmode" => cfg.orbit_mode = val.into(),
                "vesselstatsmode" => cfg.vessel_stats_mode = val.into(),
                "buoyancymode" => cfg.buoyancy_mode = val.into(),
                "pqsmode" => cfg.pqs_mode = val.into(),
                "gcheappaddingmb" => {
                    if let Ok(n) = val.parse::<u32>() {
                        cfg.gc_heap_padding_mb = n;
                    }
                }
                "gcincrementalslicems" => {
                    if let Ok(n) = val.parse::<u32>() {
                        cfg.gc_incremental_slice_ms = n;
                    }
                }
                "gfxmode" => cfg.gfx_mode = val.into(),
                "gfxquality" => cfg.gfx_quality = val.into(),
                "gfxsharpness" => {
                    if let Ok(f) = val.parse::<f32>() {
                        if f.is_finite() {
                            cfg.gfx_sharpness = f.clamp(0.0, 2.0);
                        }
                    }
                }
                "gfxreflex" => cfg.gfx_reflex = val.into(),
                "gfxframegen" => cfg.gfx_frame_gen = val.into(),
                "gfxdlsspreset" => cfg.gfx_dlss_preset = val.into(),
                "gfxdlssgmode" => cfg.gfx_dlssg_mode = val.into(),
                "gfxdlssgpreset" => cfg.gfx_dlssg_preset = val.into(),
                "gfxfgmultiplier" => {
                    if let Ok(m) = val.parse::<u32>() {
                        cfg.gfx_fg_multiplier = m.clamp(2, 6);
                    }
                }
                "profilerenabled" => {
                    if let Ok(b) = val.to_ascii_lowercase().parse::<bool>() {
                        cfg.profiler_enabled = b;
                    }
                }
                "overlayhotkey" => cfg.overlay_hotkey = val.into(),
                "uilanguage" => {
                    cfg.ui_language = if val.eq_ignore_ascii_case("ru") {
                        "ru".into()
                    } else {
                        "en".into()
                    };
                }
                _ => {}
            }
        }
        cfg
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let mut lines: Vec<String> = if path.exists() {
            fs::read_to_string(path)?
                .lines()
                .map(|s| s.to_string())
                .collect()
        } else {
            vec!["KSP_RUST_ACCEL".into(), "{".into(), "}".into()]
        };

        let pairs: [(&str, String); 28] = [
            ("ConfigNodeMode", self.config_node_mode.clone()),
            ("DragCubeMode", self.drag_cube_mode.clone()),
            ("OcclusionMode", self.occlusion_mode.clone()),
            ("OccConvectionMode", self.occ_convection_mode.clone()),
            ("ConductionMode", self.conduction_mode.clone()),
            ("ThermalPassMode", self.thermal_pass_mode.clone()),
            ("ThermoFullMode", self.thermo_full_mode.clone()),
            ("DragSetupMode", self.drag_setup_mode.clone()),
            ("AeroMode", self.aero_mode.clone()),
            ("MassStatsMode", self.mass_stats_mode.clone()),
            ("OrbitMode", self.orbit_mode.clone()),
            ("VesselStatsMode", self.vessel_stats_mode.clone()),
            ("BuoyancyMode", self.buoyancy_mode.clone()),
            ("PqsMode", self.pqs_mode.clone()),
            ("GcHeapPaddingMb", self.gc_heap_padding_mb.to_string()),
            (
                "GcIncrementalSliceMs",
                self.gc_incremental_slice_ms.to_string(),
            ),
            ("GfxMode", self.gfx_mode.clone()),
            ("GfxQuality", self.gfx_quality.clone()),
            ("GfxSharpness", format!("{:.2}", self.gfx_sharpness)),
            ("GfxReflex", self.gfx_reflex.clone()),
            ("GfxFrameGen", self.gfx_frame_gen.clone()),
            ("GfxDlssPreset", self.gfx_dlss_preset.clone()),
            ("GfxDlssgMode", self.gfx_dlssg_mode.clone()),
            ("GfxDlssgPreset", self.gfx_dlssg_preset.clone()),
            ("GfxFgMultiplier", self.gfx_fg_multiplier.to_string()),
            (
                "ProfilerEnabled",
                if self.profiler_enabled {
                    "True"
                } else {
                    "False"
                }
                .into(),
            ),
            ("OverlayHotkey", self.overlay_hotkey.clone()),
            ("UiLanguage", self.ui_language.clone()),
        ];

        for (k, v) in pairs {
            set_or_insert(&mut lines, k, &v);
        }

        fs::write(path, lines.join("\r\n") + "\r\n")
    }
}

fn set_or_insert(lines: &mut Vec<String>, key: &str, value: &str) {
    for line in lines.iter_mut() {
        let trimmed = line.trim_start();
        if trimmed.starts_with("//") {
            continue;
        }
        if let Some((k, _)) = trimmed.split_once('=') {
            if k.trim().eq_ignore_ascii_case(key) {
                *line = format!("    {key} = {value}");
                return;
            }
        }
    }
    if let Some(pos) = lines.iter().rposition(|l| l.trim() == "}") {
        lines.insert(pos, format!("    {key} = {value}"));
    } else {
        lines.push(format!("    {key} = {value}"));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn roundtrip_preserves_unknown_keys_and_updates_values() {
        let dir = std::env::temp_dir().join("ksp_forever_cfg_test");
        let _ = fs::create_dir_all(&dir);
        let p = dir.join("KspRustAccel.cfg");
        fs::write(
            &p,
            "KSP_RUST_ACCEL\n{\n    ShadowLogLimit = 42\n    GfxMode = Off\n}\n",
        )
        .unwrap();

        let mut cfg = KspRustConfig::load(&p);
        cfg.gfx_mode = "Dlss".into();
        cfg.gfx_sharpness = 1.45;
        cfg.pqs_mode = "Shadow".into();
        cfg.gfx_frame_gen = "DlssG2x".into();
        cfg.save(&p).unwrap();

        let reloaded = KspRustConfig::load(&p);
        assert_eq!(reloaded.gfx_mode, "Dlss");
        assert!((reloaded.gfx_sharpness - 1.45).abs() < 1e-4);
        assert_eq!(reloaded.pqs_mode, "Shadow");
        assert_eq!(reloaded.gfx_frame_gen, "DlssG2x");

        let raw = fs::read_to_string(&p).unwrap();
        assert!(raw.contains("ShadowLogLimit = 42"));
        let _ = fs::remove_dir_all(&dir);
    }
}
