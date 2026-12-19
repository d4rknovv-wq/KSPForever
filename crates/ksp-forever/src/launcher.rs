use std::fs;
use std::path::Path;
use std::process::{Child, Command};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[allow(dead_code)]
pub enum ProcessPriority {
    Normal,
    AboveNormal,
    High,
}

#[allow(dead_code)]
impl ProcessPriority {
    pub fn label(self) -> &'static str {
        match self {
            Self::Normal => "Normal",
            Self::AboveNormal => "Above Normal (Recommended)",
            Self::High => "High",
        }
    }
}

#[derive(Clone, Debug)]
pub struct LaunchOptions {
    pub popup_window: bool,
    pub force_d3d11: bool,
    pub extra_args: String,
    pub clear_mm_cache: bool,
    pub priority: ProcessPriority,
}

impl Default for LaunchOptions {
    fn default() -> Self {
        Self {
            popup_window: false,
            force_d3d11: true,
            extra_args: String::new(),
            clear_mm_cache: false,
            priority: ProcessPriority::AboveNormal,
        }
    }
}

pub fn toggle_dxgi_proxy(ksp_root: &Path, enable: bool) -> std::io::Result<()> {
    let active = ksp_root.join("dxgi.dll");
    let disabled = ksp_root.join("dxgi.dll.disabled");
    if enable {
        if !active.exists() && disabled.exists() {
            fs::rename(disabled, active)?;
        } else if !active.exists() && !disabled.exists() {
            return Err(std::io::Error::new(
                std::io::ErrorKind::NotFound,
                "dxgi.dll proxy not found in KSP folder",
            ));
        }
    } else if active.exists() {
        fs::rename(active, disabled)?;
    }
    Ok(())
}

pub fn launch_ksp(ksp_root: &Path, opts: &LaunchOptions) -> std::io::Result<Child> {
    let exe = ksp_root.join("KSP_x64.exe");
    if !exe.exists() {
        return Err(std::io::Error::new(
            std::io::ErrorKind::NotFound,
            format!("KSP_x64.exe not found at {}", exe.display()),
        ));
    }

    if opts.clear_mm_cache {
        let _ = crate::mods::clear_mm_cache(ksp_root);
    }

    let mut cmd = Command::new(&exe);
    cmd.current_dir(ksp_root);
    if opts.popup_window {
        cmd.arg("-popupwindow");
    }
    if opts.force_d3d11 {
        cmd.arg("-force-d3d11");
    }
    for tok in opts.extra_args.split_whitespace() {
        cmd.arg(tok);
    }

    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        let flags: u32 = match opts.priority {
            ProcessPriority::Normal => 0x0000_0020,
            ProcessPriority::AboveNormal => 0x0000_8000,
            ProcessPriority::High => 0x0000_0080,
        };
        cmd.creation_flags(flags);
    }

    cmd.spawn()
}

pub fn open_path_in_explorer(path: &Path) {
    #[cfg(windows)]
    {
        let _ = Command::new("explorer").arg(path).spawn();
    }
    #[cfg(not(windows))]
    {
        let _ = path;
    }
}
