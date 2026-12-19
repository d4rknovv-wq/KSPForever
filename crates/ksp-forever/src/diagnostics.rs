use std::fs;
use std::path::Path;

#[derive(Clone, Debug, Default)]
#[allow(dead_code)]
pub struct HealthStatus {
    pub ksp_exe_ok: bool,
    pub rust_accel_ok: bool,
    pub gfx_d3d11_ok: bool,
    pub dlss_dll_ok: bool,
    pub fg_dx12_ok: bool,
    pub dxgi_proxy_enabled: bool,
    pub dxgi_proxy_disabled: bool,
    pub hags_enabled: bool,
}

#[derive(Clone, Debug, Default)]
pub struct LogReport {
    pub exists: bool,
    pub ksp_version: String,
    pub gpu_line: String,
    pub rust_init_line: String,
    pub gfx_init_line: String,
    pub exc_lines: Vec<String>,
    pub err_lines: Vec<String>,
}

pub fn check_health(ksp_root: &Path) -> HealthStatus {
    let plugins = ksp_root.join("KSP_x64_Data").join("Plugins").join("x86_64");
    let mod_dir = ksp_root.join("GameData").join("KspRustAccel");
    HealthStatus {
        ksp_exe_ok: ksp_root.join("KSP_x64.exe").exists(),
        rust_accel_ok: mod_dir.join("KspRustAccel.dll").exists()
            && (mod_dir.join("ksp_rust_accel.native").exists()
                || mod_dir.join("ksp_rust_accel.dll").exists()),
        gfx_d3d11_ok: plugins.join("ksp_gfx_d3d11.dll").exists(),
        dlss_dll_ok: plugins.join("nvngx_dlss.dll").exists(),
        fg_dx12_ok: plugins.join("ksp_fg_dx12.dll").exists()
            && plugins.join("sl.dlss_g.dll").exists(),
        dxgi_proxy_enabled: ksp_root.join("dxgi.dll").exists(),
        dxgi_proxy_disabled: ksp_root.join("dxgi.dll.disabled").exists(),
        hags_enabled: is_windows_hags_enabled(),
    }
}

pub fn is_windows_hags_enabled() -> bool {
    #[cfg(windows)]
    {
        use winreg::enums::HKEY_LOCAL_MACHINE;
        use winreg::RegKey;
        let hklm = RegKey::predef(HKEY_LOCAL_MACHINE);
        if let Ok(key) = hklm.open_subkey("SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers") {
            let val: Result<u32, _> = key.get_value("HwSchMode");
            return matches!(val, Ok(2));
        }
    }
    false
}

pub fn parse_ksp_log(ksp_root: &Path) -> LogReport {
    use std::io::{BufRead, BufReader};

    let mut rep = LogReport::default();
    let log_path = ksp_root.join("KSP.log");
    let Ok(file) = fs::File::open(log_path) else {
        return rep;
    };
    rep.exists = true;

    let mut reader = BufReader::new(file);
    let mut buf = Vec::with_capacity(512);
    while let Ok(n) = reader.read_until(b'\n', &mut buf) {
        if n == 0 {
            break;
        }
        let cow = String::from_utf8_lossy(&buf);
        let line = cow.trim();
        if rep.ksp_version.is_empty() && line.contains("Kerbal Space Program - ") {
            rep.ksp_version = line.to_string();
        } else if rep.gpu_line.is_empty() && line.starts_with("GPU:") {
            rep.gpu_line = line.to_string();
        } else if line.contains("[KspRustAccel] Initialized") {
            rep.rust_init_line = line.to_string();
        } else if line.contains("[KspRustAccel] ksp_gfx_d3d11 loaded") {
            rep.gfx_init_line = line.to_string();
        } else if line.starts_with("[EXC ") && rep.exc_lines.len() < 100 {
            rep.exc_lines.push(line.to_string());
        } else if line.starts_with("[ERR ") && rep.err_lines.len() < 100 {
            rep.err_lines.push(line.to_string());
        }
        buf.clear();
    }

    rep
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_ksp_log_summary_and_exceptions() {
        let dir = std::env::temp_dir().join("ksp_forever_diag_test");
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        fs::write(
            dir.join("KSP.log"),
            "Kerbal Space Program - 1.12.5.3190\nGPU: NVIDIA GeForce RTX\n[LOG] [KspRustAccel] Initialized (14 patch classes ok)\n[LOG] [KspRustAccel] ksp_gfx_d3d11 loaded (d3d11=1, dlss=1)\n[EXC 01:00:00] SampleException\n",
        )
        .unwrap();

        let rep = parse_ksp_log(&dir);
        assert!(rep.exists);
        assert!(rep.ksp_version.contains("1.12.5"));
        assert!(rep.gpu_line.contains("NVIDIA GeForce RTX"));
        assert!(rep.rust_init_line.contains("14 patch classes"));
        assert!(rep.gfx_init_line.contains("dlss=1"));
        assert_eq!(rep.exc_lines.len(), 1);
        let _ = fs::remove_dir_all(&dir);
    }
}
