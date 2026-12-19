//! Direct NVAPI DRS (Driver Profile Settings) integration for NVIDIA DLSS-G presets A / B / C.
//!
//! Uses official NVAPI DRS setting IDs from `NvApiDriverSettings.h`:
//! - `NGX_DLSS_FG_OVERRIDE_ID` = `0x10E41E03` (`1` = ON)
//! - `NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID` = `0x10E41DF1` (`1` = A, `2` = B, `3` = C)

use std::ffi::{c_char, c_void};

const NVAPI_UNICODE_STRING_MAX: usize = 2048;
const NVDRS_DWORD_TYPE: u32 = 0;

const NGX_DLSS_FG_OVERRIDE_ID: u32 = 0x10E4_1E03;
const NGX_DLSS_FG_OVERRIDE_ON: u32 = 1;
const NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID: u32 = 0x10E4_1DF1;

const NVAPI_OK: i32 = 0;
const NVAPI_EXECUTABLE_ALREADY_IN_USE: i32 = -167;

const fn make_nvapi_version<T>(ver: u32) -> u32 {
    (std::mem::size_of::<T>() as u32) | (ver << 16)
}

#[repr(C)]
struct NvDrsProfileV1 {
    version: u32,
    profile_name: [u16; NVAPI_UNICODE_STRING_MAX],
    gpu_support: u32,
    is_predefined: u32,
    num_of_apps: u32,
    num_of_settings: u32,
}

#[repr(C)]
struct NvDrsApplicationV1 {
    version: u32,
    is_predefined: u32,
    app_name: [u16; NVAPI_UNICODE_STRING_MAX],
    user_friendly_name: [u16; NVAPI_UNICODE_STRING_MAX],
    launcher: [u16; NVAPI_UNICODE_STRING_MAX],
}

#[repr(C, packed(4))]
struct NvDrsSettingV1 {
    version: u32,
    setting_name: [u16; NVAPI_UNICODE_STRING_MAX],
    setting_id: u32,
    setting_type: u32,
    setting_location: u32,
    is_current_predefined: u32,
    is_predefined_valid: u32,
    predefined_u32: u32,
    _predefined_pad: [u8; 4096],
    current_u32: u32,
    _current_pad: [u8; 4096],
}

const _: () = assert!(std::mem::size_of::<NvDrsProfileV1>() == 4116);
const _: () = assert!(std::mem::size_of::<NvDrsApplicationV1>() == 12296);
const _: () = assert!(std::mem::size_of::<NvDrsSettingV1>() == 12320);

fn copy_nv_unicode(dst: &mut [u16; NVAPI_UNICODE_STRING_MAX], src: &str) {
    dst.fill(0);
    let mut i = 0;
    for unit in src.encode_utf16() {
        if i + 1 >= NVAPI_UNICODE_STRING_MAX {
            break;
        }
        dst[i] = unit;
        i += 1;
    }
}

pub fn preset_to_u32(preset: &str) -> u32 {
    match preset.trim().to_ascii_uppercase().as_str() {
        "PRESETA" | "A" => 1,
        "PRESETC" | "C" => 3,
        _ => 2, // Default Preset B
    }
}

pub fn preset_letter(preset: &str) -> &'static str {
    match preset_to_u32(preset) {
        1 => "A",
        3 => "C",
        _ => "B",
    }
}

#[cfg(target_os = "windows")]
extern "system" {
    fn LoadLibraryW(lp_lib_file_name: *const u16) -> *mut c_void;
    fn GetProcAddress(h_module: *mut c_void, lp_proc_name: *const c_char) -> *mut c_void;
    fn FreeLibrary(h_lib_module: *mut c_void) -> i32;
}

/// Applies the requested DLSS-G preset (`PresetA`, `PresetB`, `PresetC`) to the
/// NVIDIA driver profile for `KSP_x64.exe` via NVAPI DRS.
#[cfg(target_os = "windows")]
pub fn apply_dlssg_preset(preset: &str) -> Result<u32, String> {
    let preset_val = preset_to_u32(preset);

    type FnQueryInterface = unsafe extern "C" fn(u32) -> *mut c_void;
    type FnInit = unsafe extern "C" fn() -> i32;
    type FnCreateSession = unsafe extern "C" fn(*mut *mut c_void) -> i32;
    type FnDestroySession = unsafe extern "C" fn(*mut c_void) -> i32;
    type FnLoadSettings = unsafe extern "C" fn(*mut c_void) -> i32;
    type FnSaveSettings = unsafe extern "C" fn(*mut c_void) -> i32;
    type FnFindApp = unsafe extern "C" fn(
        *mut c_void,
        *mut u16,
        *mut *mut c_void,
        *mut NvDrsApplicationV1,
    ) -> i32;
    type FnFindProfile =
        unsafe extern "C" fn(*mut c_void, *mut u16, *mut *mut c_void) -> i32;
    type FnCreateProfile =
        unsafe extern "C" fn(*mut c_void, *mut NvDrsProfileV1, *mut *mut c_void) -> i32;
    type FnCreateApp =
        unsafe extern "C" fn(*mut c_void, *mut c_void, *mut NvDrsApplicationV1) -> i32;
    type FnSetSetting =
        unsafe extern "C" fn(*mut c_void, *mut c_void, *mut NvDrsSettingV1) -> i32;

    unsafe {
        let dll_name: Vec<u16> = "nvapi64.dll\0".encode_utf16().collect();
        let h_mod = LoadLibraryW(dll_name.as_ptr());
        if h_mod.is_null() {
            return Err("nvapi64.dll не найдена (драйвер NVIDIA не установлен).".into());
        }

        let proc_name = b"nvapi_QueryInterface\0";
        let qi_ptr = GetProcAddress(h_mod, proc_name.as_ptr() as *const c_char);
        if qi_ptr.is_null() {
            FreeLibrary(h_mod);
            return Err("Не удалось найти nvapi_QueryInterface.".into());
        }
        let query: FnQueryInterface = std::mem::transmute(qi_ptr);

        macro_rules! resolve {
            ($id:expr, $ty:ty, $name:literal) => {{
                let p = query($id);
                if p.is_null() {
                    FreeLibrary(h_mod);
                    return Err(format!("Функция NVAPI {} недоступна.", $name));
                }
                std::mem::transmute::<*mut c_void, $ty>(p)
            }};
        }

        let p_init = resolve!(0x0150_e828, FnInit, "NvAPI_Initialize");
        let p_create_session =
            resolve!(0x0694_d52e, FnCreateSession, "NvAPI_DRS_CreateSession");
        let p_destroy_session =
            resolve!(0xdad9_cff8, FnDestroySession, "NvAPI_DRS_DestroySession");
        let p_load_settings =
            resolve!(0x375d_bd6b, FnLoadSettings, "NvAPI_DRS_LoadSettings");
        let p_save_settings =
            resolve!(0xfcbc_7e14, FnSaveSettings, "NvAPI_DRS_SaveSettings");
        let p_find_app = resolve!(
            0xeee5_66b2,
            FnFindApp,
            "NvAPI_DRS_FindApplicationByName"
        );
        let p_find_profile =
            resolve!(0x7e4a_9a0b, FnFindProfile, "NvAPI_DRS_FindProfileByName");
        let p_create_profile =
            resolve!(0xcc17_6068, FnCreateProfile, "NvAPI_DRS_CreateProfile");
        let p_create_app =
            resolve!(0x4347_a9de, FnCreateApp, "NvAPI_DRS_CreateApplication");
        let p_set_setting = resolve!(0x577d_d202, FnSetSetting, "NvAPI_DRS_SetSetting");

        let rc = p_init();
        if rc != NVAPI_OK {
            FreeLibrary(h_mod);
            return Err(format!("NvAPI_Initialize вернул код {rc}."));
        }

        let mut h_session: *mut c_void = std::ptr::null_mut();
        let rc = p_create_session(&mut h_session);
        if rc != NVAPI_OK || h_session.is_null() {
            FreeLibrary(h_mod);
            return Err(format!("NvAPI_DRS_CreateSession вернул код {rc}."));
        }

        let finish = |res: Result<u32, String>| -> Result<u32, String> {
            p_destroy_session(h_session);
            FreeLibrary(h_mod);
            res
        };

        let rc = p_load_settings(h_session);
        if rc != NVAPI_OK {
            return finish(Err(format!("NvAPI_DRS_LoadSettings вернул код {rc}.")));
        }

        let mut app_name = [0u16; NVAPI_UNICODE_STRING_MAX];
        copy_nv_unicode(&mut app_name, "KSP_x64.exe");

        let mut app = Box::new(std::mem::zeroed::<NvDrsApplicationV1>());
        app.version = make_nvapi_version::<NvDrsApplicationV1>(1);

        let mut h_profile: *mut c_void = std::ptr::null_mut();
        let rc = p_find_app(h_session, app_name.as_mut_ptr(), &mut h_profile, app.as_mut());

        if rc != NVAPI_OK || h_profile.is_null() {
            let mut prof_name = [0u16; NVAPI_UNICODE_STRING_MAX];
            copy_nv_unicode(&mut prof_name, "Kerbal Space Program");
            let rc2 = p_find_profile(h_session, prof_name.as_mut_ptr(), &mut h_profile);
            if rc2 != NVAPI_OK || h_profile.is_null() {
                let mut prof = Box::new(std::mem::zeroed::<NvDrsProfileV1>());
                prof.version = make_nvapi_version::<NvDrsProfileV1>(1);
                copy_nv_unicode(&mut prof.profile_name, "Kerbal Space Program");
                let rc3 = p_create_profile(h_session, prof.as_mut(), &mut h_profile);
                if rc3 != NVAPI_OK || h_profile.is_null() {
                    return finish(Err(format!(
                        "Не удалось создать профиль NVIDIA (код {rc3})."
                    )));
                }
            }

            let mut new_app = Box::new(std::mem::zeroed::<NvDrsApplicationV1>());
            new_app.version = make_nvapi_version::<NvDrsApplicationV1>(1);
            new_app.is_predefined = 0;
            copy_nv_unicode(&mut new_app.app_name, "KSP_x64.exe");
            copy_nv_unicode(&mut new_app.user_friendly_name, "Kerbal Space Program");
            let rc_add = p_create_app(h_session, h_profile, new_app.as_mut());
            if rc_add != NVAPI_OK && rc_add != NVAPI_EXECUTABLE_ALREADY_IN_USE {
                return finish(Err(format!(
                    "Не удалось привязать KSP_x64.exe к профилю (код {rc_add})."
                )));
            }
        }

        let mut s_override = Box::new(std::mem::zeroed::<NvDrsSettingV1>());
        s_override.version = make_nvapi_version::<NvDrsSettingV1>(1);
        s_override.setting_id = NGX_DLSS_FG_OVERRIDE_ID;
        s_override.setting_type = NVDRS_DWORD_TYPE;
        s_override.current_u32 = NGX_DLSS_FG_OVERRIDE_ON;
        let rc = p_set_setting(h_session, h_profile, s_override.as_mut());
        if rc != NVAPI_OK {
            return finish(Err(format!(
                "Не удалось включить NGX_DLSS_FG_OVERRIDE (код {rc})."
            )));
        }

        let mut s_preset = Box::new(std::mem::zeroed::<NvDrsSettingV1>());
        s_preset.version = make_nvapi_version::<NvDrsSettingV1>(1);
        s_preset.setting_id = NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID;
        s_preset.setting_type = NVDRS_DWORD_TYPE;
        s_preset.current_u32 = preset_val;
        let rc = p_set_setting(h_session, h_profile, s_preset.as_mut());
        if rc != NVAPI_OK {
            return finish(Err(format!(
                "Не удалось записать пресет DLSS-G (код {rc})."
            )));
        }

        let rc = p_save_settings(h_session);
        if rc != NVAPI_OK {
            return finish(Err(format!("NvAPI_DRS_SaveSettings вернул код {rc}.")));
        }

        finish(Ok(preset_val))
    }
}

#[cfg(not(target_os = "windows"))]
pub fn apply_dlssg_preset(preset: &str) -> Result<u32, String> {
    let _ = preset;
    Err("NVAPI DRS доступен только на Windows.".into())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn preset_mapping_and_sizes() {
        assert_eq!(std::mem::size_of::<NvDrsProfileV1>(), 4116);
        assert_eq!(std::mem::size_of::<NvDrsApplicationV1>(), 12296);
        assert_eq!(std::mem::size_of::<NvDrsSettingV1>(), 12320);
        assert_eq!(preset_to_u32("PresetA"), 1);
        assert_eq!(preset_to_u32("PresetB"), 2);
        assert_eq!(preset_to_u32("PresetC"), 3);
        assert_eq!(preset_to_u32("unknown"), 2);
        assert_eq!(preset_letter("PresetA"), "A");
        assert_eq!(preset_letter("PresetB"), "B");
        assert_eq!(preset_letter("PresetC"), "C");
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn drs_apply_preset_b_succeeds_or_reports_missing_driver() {
        match apply_dlssg_preset("PresetB") {
            Ok(val) => assert_eq!(val, 2),
            Err(e) => assert!(
                e.contains("nvapi64.dll") || e.contains("NVAPI"),
                "Unexpected error: {e}"
            ),
        }
    }
}
