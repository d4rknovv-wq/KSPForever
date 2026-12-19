use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::fs;
use std::path::{Path, PathBuf};

const PROTECTED_DIRS: &[&str] = &["squad", "squadexpansion", "ksprustaccel"];

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ModEntry {
    pub name: String,
    pub enabled: bool,
    pub protected: bool,
    pub file_count: usize,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
pub struct ModProfiles {
    pub profiles: BTreeMap<String, Vec<String>>,
}

impl ModProfiles {
    pub fn load(path: &Path) -> Self {
        let Ok(txt) = fs::read_to_string(path) else {
            return Self::default();
        };
        serde_json::from_str(&txt).unwrap_or_default()
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        let json = serde_json::to_string_pretty(self).map_err(std::io::Error::other)?;
        fs::write(path, json)
    }
}

pub fn is_protected(name: &str) -> bool {
    let lower = name.to_ascii_lowercase();
    PROTECTED_DIRS.iter().any(|p| *p == lower)
}

pub fn scan_mods(ksp_root: &Path) -> Vec<ModEntry> {
    let mut out = Vec::new();
    collect_dir(&ksp_root.join("GameData"), true, &mut out);
    collect_dir(&ksp_root.join("GameData_Disabled"), false, &mut out);
    out.sort_by(|a, b| {
        a.name
            .to_ascii_lowercase()
            .cmp(&b.name.to_ascii_lowercase())
    });
    out
}

fn collect_dir(dir: &Path, enabled: bool, out: &mut Vec<ModEntry>) {
    let Ok(rd) = fs::read_dir(dir) else {
        return;
    };
    for entry in rd.flatten() {
        let path = entry.path();
        if !path.is_dir() {
            continue;
        }
        let Some(name) = path.file_name().and_then(|s| s.to_str()) else {
            continue;
        };
        let protected = is_protected(name);
        let file_count = count_files(&path);
        out.push(ModEntry {
            name: name.to_string(),
            enabled,
            protected,
            file_count,
        });
    }
}

fn count_files(dir: &Path) -> usize {
    let mut n = 0;
    let Ok(rd) = fs::read_dir(dir) else {
        return 0;
    };
    for entry in rd.flatten() {
        let p = entry.path();
        if p.is_dir() {
            n += count_files(&p);
        } else {
            n += 1;
        }
    }
    n
}

pub fn set_mod_enabled(ksp_root: &Path, mod_name: &str, enable: bool) -> std::io::Result<()> {
    if is_protected(mod_name) {
        return Err(std::io::Error::new(
            std::io::ErrorKind::PermissionDenied,
            format!("'{mod_name}' is protected and cannot be disabled"),
        ));
    }

    let enabled_dir = ksp_root.join("GameData").join(mod_name);
    let disabled_dir = ksp_root.join("GameData_Disabled").join(mod_name);

    let (src, dst): (PathBuf, PathBuf) = if enable {
        (disabled_dir, enabled_dir)
    } else {
        fs::create_dir_all(ksp_root.join("GameData_Disabled"))?;
        (enabled_dir, disabled_dir)
    };

    if !src.exists() {
        return Ok(());
    }
    if dst.exists() {
        return Err(std::io::Error::new(
            std::io::ErrorKind::AlreadyExists,
            format!("Destination already exists: {}", dst.display()),
        ));
    }
    fs::rename(src, dst)
}

pub fn has_module_manager(ksp_root: &Path) -> Option<String> {
    let gd = ksp_root.join("GameData");
    let Ok(rd) = fs::read_dir(gd) else {
        return None;
    };
    for entry in rd.flatten() {
        let name = entry.file_name().to_string_lossy().to_string();
        let lower = name.to_ascii_lowercase();
        if lower.starts_with("modulemanager") && lower.ends_with(".dll") {
            return Some(name);
        }
    }
    None
}

pub fn clear_mm_cache(ksp_root: &Path) -> std::io::Result<bool> {
    let gd = ksp_root.join("GameData");
    let mut removed = false;
    for name in [
        "ModuleManager.ConfigCache",
        "ModuleManager.ConfigSHA",
        "ModuleManager.Physics",
        "ModuleManager.TechTree",
    ] {
        let p = gd.join(name);
        if p.exists() {
            fs::remove_file(p)?;
            removed = true;
        }
    }
    Ok(removed)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn toggle_mod_and_protect_stock() {
        let dir = std::env::temp_dir().join("ksp_forever_mods_test");
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(dir.join("GameData").join("Squad")).unwrap();
        fs::create_dir_all(dir.join("GameData").join("CoolMod")).unwrap();
        fs::write(
            dir.join("GameData").join("CoolMod").join("test.cfg"),
            "PART{}",
        )
        .unwrap();

        assert!(set_mod_enabled(&dir, "Squad", false).is_err());
        set_mod_enabled(&dir, "CoolMod", false).unwrap();

        let mods = scan_mods(&dir);
        let cool = mods.iter().find(|m| m.name == "CoolMod").unwrap();
        assert!(!cool.enabled);
        assert_eq!(cool.file_count, 1);

        set_mod_enabled(&dir, "CoolMod", true).unwrap();
        let mods2 = scan_mods(&dir);
        assert!(mods2.iter().find(|m| m.name == "CoolMod").unwrap().enabled);

        let _ = fs::remove_dir_all(&dir);
    }
}
