#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod config;
mod diagnostics;
mod launcher;
mod mods;
mod nvapi_drs;
mod saves;
mod theme;

use config::KspRustConfig;
use diagnostics::{check_health, parse_ksp_log, HealthStatus, LogReport};
use eframe::egui::{self, Color32, Rounding, Stroke, Vec2};
use launcher::{
    launch_ksp, open_path_in_explorer, toggle_dxgi_proxy, LaunchOptions, ProcessPriority,
};
use mods::{has_module_manager, scan_mods, set_mod_enabled, ModEntry, ModProfiles};
use saves::{create_save_backup, restore_backup, scan_backups, scan_saves, BackupEntry, SaveEntry};
use std::path::PathBuf;
use theme::{
    apply_theme, card_frame, draw_hero_banner, segmented_selector, semibold, status_badge,
    toggle_switch, Colors,
};

#[derive(Clone, Copy, PartialEq, Eq)]
enum NavTab {
    Home,
    Graphics,
    Mods,
    Saves,
    Advanced,
}

impl NavTab {
    fn title(self, ru: bool) -> &'static str {
        match (self, ru) {
            (Self::Home, false) => "Home",
            (Self::Graphics, false) => "Graphics",
            (Self::Mods, false) => "Mods",
            (Self::Saves, false) => "Saves",
            (Self::Advanced, false) => "Advanced",
            (Self::Home, true) => "Главная",
            (Self::Graphics, true) => "Графика",
            (Self::Mods, true) => "Моды",
            (Self::Saves, true) => "Сохранения",
            (Self::Advanced, true) => "Дополнительно",
        }
    }
}

struct KspForeverApp {
    ksp_root: PathBuf,
    tab: NavTab,
    cfg: KspRustConfig,
    cfg_dirty: bool,
    health: HealthStatus,
    log_report: LogReport,
    mods: Vec<ModEntry>,
    profiles: ModProfiles,
    new_profile_name: String,
    mod_filter: String,
    mm_dll: Option<String>,
    saves: Vec<SaveEntry>,
    backups: Vec<BackupEntry>,
    confirm_restore_path: Option<PathBuf>,
    launch_opts: LaunchOptions,
    status_msg: String,
}

impl KspForeverApp {
    fn new(cc: &eframe::CreationContext<'_>) -> Self {
        apply_theme(&cc.egui_ctx);
        let ksp_root = detect_ksp_root();
        let mut app = Self {
            ksp_root,
            tab: NavTab::Home,
            cfg: KspRustConfig::default(),
            cfg_dirty: false,
            health: HealthStatus::default(),
            log_report: LogReport::default(),
            mods: Vec::new(),
            profiles: ModProfiles::default(),
            new_profile_name: String::new(),
            mod_filter: String::new(),
            mm_dll: None,
            saves: Vec::new(),
            backups: Vec::new(),
            confirm_restore_path: None,
            launch_opts: LaunchOptions::default(),
            status_msg: "Ready to launch.".into(),
        };
        app.refresh_all();
        app.status_msg = app.tr("Ready to launch.", "Всё готово к запуску.").into();
        app
    }

    fn is_ru(&self) -> bool {
        self.cfg.ui_language.eq_ignore_ascii_case("ru")
    }

    fn tr<'a>(&self, en: &'a str, ru: &'a str) -> &'a str {
        if self.is_ru() {
            ru
        } else {
            en
        }
    }

    fn cfg_path(&self) -> PathBuf {
        self.ksp_root
            .join("GameData")
            .join("KspRustAccel")
            .join("KspRustAccel.cfg")
    }

    fn profiles_path(&self) -> PathBuf {
        self.ksp_root.join("kspforever_profiles.json")
    }

    fn refresh_all(&mut self) {
        self.cfg = KspRustConfig::load(&self.cfg_path());
        self.cfg_dirty = false;
        self.health = check_health(&self.ksp_root);
        self.log_report = parse_ksp_log(&self.ksp_root);
        self.mods = scan_mods(&self.ksp_root);
        self.profiles = ModProfiles::load(&self.profiles_path());
        self.mm_dll = has_module_manager(&self.ksp_root);
        self.saves = scan_saves(&self.ksp_root);
        self.backups = scan_backups(&self.ksp_root);
        self.confirm_restore_path = None;
    }

    fn save_config(&mut self) {
        let ru = self.is_ru();
        match self.cfg.save(&self.cfg_path()) {
            Ok(()) => {
                self.cfg_dirty = false;
                if self.cfg.gfx_frame_gen.eq_ignore_ascii_case("DlssG2x") {
                    match nvapi_drs::apply_dlssg_preset(&self.cfg.gfx_dlssg_preset) {
                        Ok(_) => {
                            let letter = nvapi_drs::preset_letter(&self.cfg.gfx_dlssg_preset);
                            self.status_msg = if ru {
                                format!("Настройки сохранены (DLSS-G пресет {letter} записан в профиль NVIDIA).")
                            } else {
                                format!("Settings saved (DLSS-G preset {letter} written to NVIDIA profile).")
                            };
                        }
                        Err(e) => {
                            self.status_msg = if ru {
                                format!("Сохранено, но профиль NVIDIA не обновлён: {e}")
                            } else {
                                format!("Saved, but NVIDIA profile was not updated: {e}")
                            };
                        }
                    }
                } else {
                    self.status_msg = self.tr("Settings saved.", "Настройки сохранены.").into();
                }
            }
            Err(e) => {
                self.status_msg = if ru {
                    format!("Не удалось сохранить настройки: {e}")
                } else {
                    format!("Failed to save settings: {e}")
                };
            }
        }
    }

    fn all_cpu_rust(&self) -> bool {
        [
            &self.cfg.config_node_mode,
            &self.cfg.drag_cube_mode,
            &self.cfg.occlusion_mode,
            &self.cfg.occ_convection_mode,
            &self.cfg.conduction_mode,
            &self.cfg.thermal_pass_mode,
            &self.cfg.thermo_full_mode,
            &self.cfg.drag_setup_mode,
            &self.cfg.aero_mode,
            &self.cfg.mass_stats_mode,
            &self.cfg.orbit_mode,
            &self.cfg.vessel_stats_mode,
            &self.cfg.buoyancy_mode,
            &self.cfg.pqs_mode,
        ]
        .iter()
        .all(|m| m.eq_ignore_ascii_case("Rust"))
    }

    fn set_all_cpu(&mut self, mode: &str) {
        self.cfg.config_node_mode = mode.into();
        self.cfg.drag_cube_mode = mode.into();
        self.cfg.occlusion_mode = mode.into();
        self.cfg.occ_convection_mode = mode.into();
        self.cfg.conduction_mode = mode.into();
        self.cfg.thermal_pass_mode = mode.into();
        self.cfg.thermo_full_mode = mode.into();
        self.cfg.drag_setup_mode = mode.into();
        self.cfg.aero_mode = mode.into();
        self.cfg.mass_stats_mode = mode.into();
        self.cfg.orbit_mode = mode.into();
        self.cfg.vessel_stats_mode = mode.into();
        self.cfg.buoyancy_mode = mode.into();
        self.cfg.pqs_mode = mode.into();
        self.cfg_dirty = true;
    }

    fn graphics_summary_text(&self) -> String {
        let ru = self.is_ru();
        let mode_str = match self.cfg.gfx_mode.to_ascii_lowercase().as_str() {
            "dlss" => {
                if self.cfg.gfx_quality.eq_ignore_ascii_case("NativeAA") {
                    "NVIDIA DLAA (100%)"
                } else {
                    "NVIDIA DLSS 4"
                }
            }
            "fsr3" => "AMD FSR 3.1 / 4",
            "taau" => "TAAU v2",
            "fsr1" => "AMD FSR 1.0",
            _ => {
                if ru {
                    "Без апскейла"
                } else {
                    "No upscaler"
                }
            }
        };
        let mult = self.cfg.gfx_fg_multiplier.clamp(2, 6);
        let fg_str = match self.cfg.gfx_frame_gen.to_ascii_lowercase().as_str() {
            "dlssg2x" => format!(
                " • DLSS-G {} ({})",
                if ru { "×2" } else { "×2" },
                nvapi_drs::preset_letter(&self.cfg.gfx_dlssg_preset)
            ),
            "fsrfg" => format!(" • FSR FG ×{mult}"),
            "multifg" => format!(
                " • {} ×{mult}",
                if ru { "Мульти-FG" } else { "Multi-FG" }
            ),
            _ => String::new(),
        };
        let reflex_str = match self.cfg.gfx_reflex.to_ascii_lowercase().as_str() {
            "on" => {
                if ru {
                    " • Reflex Вкл"
                } else {
                    " • Reflex On"
                }
            }
            "onboost" => " • Reflex Boost",
            _ => "",
        };
        if ru {
            format!("Графика: {mode_str}{fg_str}{reflex_str}")
        } else {
            format!("Graphics: {mode_str}{fg_str}{reflex_str}")
        }
    }
}

impl eframe::App for KspForeverApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        egui::SidePanel::left("sidebar")
            .resizable(false)
            .exact_width(210.0)
            .frame(
                egui::Frame::none()
                    .fill(Colors::BG_SIDEBAR)
                    .stroke(Stroke::new(1.0_f32, Colors::BORDER))
                    .inner_margin(egui::Margin::symmetric(14.0, 18.0)),
            )
            .show(ctx, |ui| {
                let ru = self.is_ru();
                ui.label(
                    egui::RichText::new("KSPForever")
                        .font(semibold(20.0))
                        .color(Colors::TEXT_PRIMARY),
                );
                ui.label(
                    egui::RichText::new(self.tr(
                        "Launcher & engine accelerator",
                        "Лаунчер и ускорение игры",
                    ))
                    .size(12.0)
                    .color(Colors::TEXT_MUTED),
                );
                ui.add_space(10.0);
                if segmented_selector(
                    ui,
                    &mut self.cfg.ui_language,
                    &[("en", "EN"), ("ru", "RU")],
                ) {
                    let _ = self.cfg.save(&self.cfg_path());
                    let new_ru = self.is_ru();
                    self.status_msg = if new_ru {
                        "Язык переключён на русский.".into()
                    } else {
                        "Language switched to English.".into()
                    };
                }
                ui.add_space(14.0);

                for tab in [
                    NavTab::Home,
                    NavTab::Graphics,
                    NavTab::Mods,
                    NavTab::Saves,
                    NavTab::Advanced,
                ] {
                    let active = self.tab == tab;
                    let (rect, resp) = ui.allocate_exact_size(
                        Vec2::new(ui.available_width(), 36.0),
                        egui::Sense::click(),
                    );
                    if resp.clicked() {
                        self.tab = tab;
                    }

                    let bg = if active {
                        Colors::BG_CARD_HOVER
                    } else if resp.hovered() {
                        Color32::from_rgb(24, 31, 44)
                    } else {
                        Color32::TRANSPARENT
                    };
                    ui.painter().rect_filled(rect, Rounding::same(8.0), bg);

                    if active {
                        let bar = egui::Rect::from_min_size(
                            egui::pos2(rect.left() + 4.0, rect.top() + 8.0),
                            Vec2::new(3.0, rect.height() - 16.0),
                        );
                        ui.painter()
                            .rect_filled(bar, Rounding::same(2.0), Colors::ACCENT);
                    }

                    let text_col = if active {
                        Colors::TEXT_PRIMARY
                    } else if resp.hovered() {
                        Color32::from_rgb(210, 220, 232)
                    } else {
                        Colors::TEXT_MUTED
                    };
                    ui.painter().text(
                        egui::pos2(rect.left() + 16.0, rect.center().y),
                        egui::Align2::LEFT_CENTER,
                        tab.title(ru),
                        if active {
                            semibold(14.0)
                        } else {
                            egui::FontId::new(14.0, egui::FontFamily::Proportional)
                        },
                        text_col,
                    );
                }

                ui.with_layout(egui::Layout::bottom_up(egui::Align::LEFT), |ui| {
                    ui.add_space(4.0);
                    if ui
                        .add_sized(
                            [ui.available_width(), 30.0],
                            egui::Button::new(self.tr("Open game folder", "Открыть папку игры")),
                        )
                        .clicked()
                    {
                        open_path_in_explorer(&self.ksp_root);
                    }
                    if ui
                        .add_sized(
                            [ui.available_width(), 30.0],
                            egui::Button::new(self.tr("Refresh data", "Обновить данные")),
                        )
                        .clicked()
                    {
                        self.refresh_all();
                        self.status_msg = self.tr("Data refreshed.", "Данные обновлены.").into();
                    }
                });
            });

        egui::TopBottomPanel::bottom("status_bar")
            .frame(
                egui::Frame::none()
                    .fill(Colors::BG_SIDEBAR)
                    .stroke(Stroke::new(1.0_f32, Colors::BORDER))
                    .inner_margin(egui::Margin::symmetric(18.0, 8.0)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    ui.label(
                        egui::RichText::new(&self.status_msg)
                            .size(12.0)
                            .color(Colors::TEXT_MUTED),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        if self.cfg_dirty {
                            let save_btn = egui::Button::new(
                                egui::RichText::new(
                                    self.tr("Save changes", "Сохранить изменения"),
                                )
                                .color(Color32::WHITE)
                                .size(12.5),
                            )
                            .fill(Colors::ACCENT)
                            .rounding(Rounding::same(6.0));
                            if ui.add(save_btn).clicked() {
                                self.save_config();
                            }
                            ui.label(
                                egui::RichText::new(self.tr(
                                    "Unsaved changes",
                                    "Есть несохранённые настройки",
                                ))
                                .size(12.0)
                                .color(Colors::WARNING),
                            );
                        } else {
                            ui.label(
                                egui::RichText::new(self.tr(
                                    "In-game overlay: Alt+F11",
                                    "Оверлей в игре: Alt+F11",
                                ))
                                .size(12.0)
                                .color(Colors::TEXT_MUTED),
                            );
                        }
                    });
                });
            });

        egui::CentralPanel::default()
            .frame(
                egui::Frame::none()
                    .fill(Colors::BG_CANVAS)
                    .inner_margin(egui::Margin::symmetric(24.0, 20.0)),
            )
            .show(ctx, |ui| {
                egui::ScrollArea::vertical().show(ui, |ui| match self.tab {
                    NavTab::Home => self.draw_home(ui),
                    NavTab::Graphics => self.draw_graphics(ui),
                    NavTab::Mods => self.draw_mods(ui),
                    NavTab::Saves => self.draw_saves(ui),
                    NavTab::Advanced => self.draw_advanced(ui),
                });
            });
    }
}

impl KspForeverApp {
    fn draw_home(&mut self, ui: &mut egui::Ui) {
        let ru = self.is_ru();
        let ver_hint = if self.log_report.ksp_version.is_empty() {
            self.tr(
                "Version 1.12.5 • Rust CPU Acceleration + DLSS 4 / FSR / FG",
                "Версия 1.12.5 • Ускорение CPU (Rust) + DLSS 4 / FSR / FG",
            )
        } else {
            self.tr(
                "KSP 1.12.5 • Rust Physics Acceleration + RTX DLSS 4",
                "KSP 1.12.5 • Ускорение физики Rust + RTX DLSS 4",
            )
        };
        let summary = self.graphics_summary_text();
        draw_hero_banner(ui, ver_hint, &summary);
        ui.add_space(16.0);

        card_frame(ui, |ui| {
            ui.horizontal(|ui| {
                let play_btn = egui::Button::new(
                    egui::RichText::new(self.tr("  Launch KSP  ", "  Играть в KSP  "))
                        .font(semibold(16.0))
                        .color(Color32::WHITE),
                )
                .fill(Colors::ACCENT)
                .rounding(Rounding::same(8.0));

                if ui.add_sized([200.0, 44.0], play_btn).clicked() {
                    if self.cfg_dirty {
                        self.save_config();
                    }
                    if self.cfg.gfx_frame_gen.eq_ignore_ascii_case("DlssG2x") {
                        let _ = nvapi_drs::apply_dlssg_preset(&self.cfg.gfx_dlssg_preset);
                    }
                    match launch_ksp(&self.ksp_root, &self.launch_opts) {
                        Ok(child) => {
                            self.status_msg = if ru {
                                format!("Игра запущена (PID {}). Хорошего полёта!", child.id())
                            } else {
                                format!("Game launched (PID {}). Have a great flight!", child.id())
                            };
                        }
                        Err(e) => {
                            self.status_msg = if ru {
                                format!("Ошибка запуска: {e}")
                            } else {
                                format!("Launch failed: {e}")
                            };
                        }
                    }
                }

                ui.add_space(12.0);
                ui.vertical(|ui| {
                    ui.checkbox(
                        &mut self.launch_opts.popup_window,
                        if ru {
                            "Запуск в окне без рамки"
                        } else {
                            "Borderless window mode"
                        },
                    );
                    let mut high_prio = self.launch_opts.priority != ProcessPriority::Normal;
                    if ui
                        .checkbox(
                            &mut high_prio,
                            self.tr("High CPU priority", "Повышенный приоритет процессора"),
                        )
                        .changed()
                    {
                        self.launch_opts.priority = if high_prio {
                            ProcessPriority::AboveNormal
                        } else {
                            ProcessPriority::Normal
                        };
                    }
                });
            });
        });

        ui.add_space(14.0);
        ui.label(
            egui::RichText::new(self.tr("Quick Graphics Presets", "Быстрые профили графики"))
                .font(semibold(15.0))
                .color(Colors::TEXT_PRIMARY),
        );
        ui.add_space(4.0);

        let is_max_fps = self.cfg.gfx_mode.eq_ignore_ascii_case("Dlss")
            && self.cfg.gfx_quality.eq_ignore_ascii_case("Quality")
            && self.cfg.gfx_frame_gen.eq_ignore_ascii_case("DlssG2x");
        let is_balanced = self.cfg.gfx_mode.eq_ignore_ascii_case("Dlss")
            && self.cfg.gfx_quality.eq_ignore_ascii_case("NativeAA")
            && self.cfg.gfx_frame_gen.eq_ignore_ascii_case("DlssG2x");
        let is_crisp = self.cfg.gfx_mode.eq_ignore_ascii_case("Dlss")
            && self.cfg.gfx_quality.eq_ignore_ascii_case("NativeAA")
            && self.cfg.gfx_frame_gen.eq_ignore_ascii_case("Off");

        ui.columns(3, |cols| {
            if preset_card(
                &mut cols[0],
                if ru { "Максимум FPS" } else { "Max FPS" },
                if ru {
                    "DLSS Качество (67%) + Генерация кадров ×2 + Reflex Boost"
                } else {
                    "DLSS Quality (67%) + Frame Gen ×2 + Reflex Boost"
                },
                is_max_fps,
                ru,
            ) {
                self.cfg.gfx_mode = "Dlss".into();
                self.cfg.gfx_quality = "Quality".into();
                self.cfg.gfx_sharpness = 0.65;
                self.cfg.gfx_reflex = "OnBoost".into();
                self.cfg.gfx_frame_gen = "DlssG2x".into();
                self.save_config();
            }
            if preset_card(
                &mut cols[1],
                if ru {
                    "Баланс (рекомендуем)"
                } else {
                    "Balanced (Recommended)"
                },
                if ru {
                    "DLAA 100% чёткость + Генерация кадров ×2 + Reflex"
                } else {
                    "DLAA 100% clarity + Frame Gen ×2 + Reflex"
                },
                is_balanced,
                ru,
            ) {
                self.cfg.gfx_mode = "Dlss".into();
                self.cfg.gfx_quality = "NativeAA".into();
                self.cfg.gfx_sharpness = 0.50;
                self.cfg.gfx_reflex = "On".into();
                self.cfg.gfx_frame_gen = "DlssG2x".into();
                self.save_config();
            }
            if preset_card(
                &mut cols[2],
                if ru {
                    "Максимум чёткости"
                } else {
                    "Max Clarity"
                },
                if ru {
                    "DLAA 100% без генерации кадров и повышенная резкость"
                } else {
                    "DLAA 100% with no Frame Gen and extra sharpness"
                },
                is_crisp,
                ru,
            ) {
                self.cfg.gfx_mode = "Dlss".into();
                self.cfg.gfx_quality = "NativeAA".into();
                self.cfg.gfx_sharpness = 0.75;
                self.cfg.gfx_reflex = "On".into();
                self.cfg.gfx_frame_gen = "Off".into();
                self.save_config();
            }
        });

        ui.add_space(14.0);
        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr("System Readiness", "Готовность системы"))
                    .font(semibold(15.0))
                    .color(Colors::TEXT_PRIMARY),
            );
            ui.add_space(6.0);
            ui.columns(2, |cols| {
                health_line(
                    &mut cols[0],
                    if ru {
                        "Ускорение физики (Rust)"
                    } else {
                        "Rust physics engine"
                    },
                    self.health.rust_accel_ok,
                    if ru { "Активно" } else { "Active" },
                    if ru { "Не найдено" } else { "Missing" },
                );
                health_line(
                    &mut cols[0],
                    "NVIDIA DLSS 4 / DLAA",
                    self.health.dlss_dll_ok,
                    if ru { "Готово" } else { "Ready" },
                    if ru { "Резерв TAAU" } else { "TAAU fallback" },
                );
                health_line(
                    &mut cols[1],
                    if ru {
                        "Генерация кадров (FG)"
                    } else {
                        "Frame Generation (FG)"
                    },
                    self.health.fg_dx12_ok && self.health.dxgi_proxy_enabled,
                    if ru { "Подключено" } else { "Enabled" },
                    if ru { "Отключено" } else { "Disabled" },
                );
                health_line(
                    &mut cols[1],
                    if ru {
                        "Планировщик GPU (HAGS)"
                    } else {
                        "GPU Scheduler (HAGS)"
                    },
                    self.health.hags_enabled,
                    if ru { "Включён" } else { "Enabled" },
                    if ru {
                        "Выключен в Windows"
                    } else {
                        "Off in Windows"
                    },
                );
            });
        });
    }

    fn draw_graphics(&mut self, ui: &mut egui::Ui) {
        let ru = self.is_ru();
        ui.label(
            egui::RichText::new(self.tr("Graphics Settings", "Настройки графики"))
                .font(semibold(20.0))
                .color(Colors::TEXT_PRIMARY),
        );
        ui.label(
            egui::RichText::new(self.tr(
                "Adjust settings here or live in-game with Alt+F11.",
                "Изменения можно менять здесь или прямо в игре по клавише Alt+F11.",
            ))
            .color(Colors::TEXT_MUTED),
        );
        ui.add_space(12.0);

        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr("Anti-Aliasing & Upscaling", "Сглаживание и апскейл"))
                    .font(semibold(15.0)),
            );
            ui.add_space(4.0);
            if segmented_selector(
                ui,
                &mut self.cfg.gfx_mode,
                &[
                    ("Off", if ru { "Выкл" } else { "Off" }),
                    ("Dlss", "DLSS 4 / DLAA"),
                    ("Fsr3", "FSR 3.1 / 4"),
                    ("Taau", "TAAU v2"),
                    ("Fsr1", "FSR 1"),
                ],
            ) {
                self.cfg_dirty = true;
            }
            let mode_hint = match self.cfg.gfx_mode.to_ascii_lowercase().as_str() {
                "dlss" => self.tr(
                    "Best quality on RTX: NVIDIA Transformer model with Reactive Mask.",
                    "Лучшее качество для RTX: трансформерная модель NVIDIA с Reactive Mask.",
                ),
                "fsr3" => self.tr(
                    "Official FidelityFX SDK 2.4: FSR 3.1 for any GPU and FSR 4 on RDNA 4.",
                    "Официальный FidelityFX SDK 2.4: FSR 3.1 для любых GPU и FSR 4 на RDNA 4.",
                ),
                "taau" => self.tr(
                    "Temporal anti-aliasing with Karis + Catmull-Rom + EASU for any GPU.",
                    "Обновлённое сглаживание Karis + Catmull-Rom + EASU для любых видеокарт.",
                ),
                "fsr1" => self.tr(
                    "Lightweight spatial upscaling & sharpening filter (AMD FSR 1.0).",
                    "Лёгкий пространственный фильтр резкости AMD FSR 1.0.",
                ),
                _ => self.tr(
                    "Standard game rendering without post-processing.",
                    "Стандартный рендер игры без постобработки.",
                ),
            };
            ui.label(
                egui::RichText::new(mode_hint)
                    .size(12.0)
                    .color(Colors::TEXT_MUTED),
            );

            if self.cfg.gfx_mode.eq_ignore_ascii_case("Dlss") {
                ui.add_space(6.0);
                ui.horizontal(|ui| {
                    ui.label(
                        egui::RichText::new(self.tr("DLSS 4 Model:", "Модель DLSS 4:"))
                            .font(semibold(13.5)),
                    );
                    if segmented_selector(
                        ui,
                        &mut self.cfg.gfx_dlss_preset,
                        &[
                            ("Auto", "Auto"),
                            ("PresetE", "E"),
                            ("PresetF", "F"),
                            ("PresetJ", "J"),
                            ("PresetK", "K"),
                            ("PresetL", "L"),
                            ("PresetM", "M"),
                        ],
                    ) {
                        self.cfg_dirty = true;
                    }
                });
            }

            ui.add_space(10.0);
            ui.label(
                egui::RichText::new(self.tr("Quality & Resolution", "Качество и разрешение"))
                    .font(semibold(14.0)),
            );
            if segmented_selector(
                ui,
                &mut self.cfg.gfx_quality,
                &[
                    ("NativeAA", "100% (DLAA)"),
                    ("UltraQuality", if ru { "77% Ультра" } else { "77% Ultra Q" }),
                    ("Quality", if ru { "67% Качество" } else { "67% Quality" }),
                    ("Balanced", if ru { "59% Баланс" } else { "59% Balanced" }),
                    ("Performance", if ru { "50% Макс. FPS" } else { "50% Perf" }),
                ],
            ) {
                self.cfg_dirty = true;
            }

            ui.add_space(10.0);
            ui.horizontal(|ui| {
                ui.label(
                    egui::RichText::new(self.tr("Sharpness (RCAS):", "Чёткость изображения:"))
                        .font(semibold(14.0)),
                );
                if ui
                    .add(egui::Slider::new(&mut self.cfg.gfx_sharpness, 0.0..=2.0).step_by(0.05))
                    .changed()
                {
                    self.cfg_dirty = true;
                }
                let sharp_desc = if self.cfg.gfx_sharpness < 0.2 {
                    self.tr("Soft", "Мягко")
                } else if self.cfg.gfx_sharpness < 0.7 {
                    self.tr("Optimal", "Оптимально")
                } else if self.cfg.gfx_sharpness < 1.3 {
                    self.tr("Sharp", "Чётко")
                } else {
                    self.tr("Ultra sharp", "Максимально чётко")
                };
                ui.label(egui::RichText::new(sharp_desc).color(Colors::TEXT_MUTED));
            });
        });

        ui.add_space(12.0);
        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr(
                    "Smoothness & Responsiveness",
                    "Плавность и отзывчивость управления",
                ))
                .font(semibold(15.0)),
            );
            ui.add_space(6.0);

            ui.label(
                egui::RichText::new(self.tr(
                    "Frame Generation (DX11 → DX12)",
                    "Генерация кадров (DX11 → DX12)",
                ))
                .font(semibold(14.0)),
            );
            if segmented_selector(
                ui,
                &mut self.cfg.gfx_frame_gen,
                &[
                    ("Off", if ru { "Выкл" } else { "Off" }),
                    ("DlssG2x", "DLSS-G (RTX)"),
                    ("FsrFg", "FSR FG"),
                    ("MultiFg", if ru { "Мульти-FG" } else { "Multi-FG" }),
                ],
            ) {
                if !self.cfg.gfx_frame_gen.eq_ignore_ascii_case("Off")
                    && self.cfg.gfx_reflex.eq_ignore_ascii_case("Off")
                {
                    self.cfg.gfx_reflex = "On".into();
                }
                self.cfg_dirty = true;
            }
            if self.cfg.gfx_frame_gen.eq_ignore_ascii_case("DlssG2x") {
                ui.add_space(6.0);
                ui.horizontal(|ui| {
                    ui.label(
                        egui::RichText::new(self.tr("DLSS-G Preset:", "Модель DLSS-G:"))
                            .size(13.0)
                            .color(Colors::TEXT_MUTED),
                    );
                    if segmented_selector(
                        ui,
                        &mut self.cfg.gfx_dlssg_preset,
                        &[("PresetA", "A"), ("PresetB", "B"), ("PresetC", "C")],
                    ) {
                        self.cfg_dirty = true;
                        match nvapi_drs::apply_dlssg_preset(&self.cfg.gfx_dlssg_preset) {
                            Ok(_) => {
                                let letter = nvapi_drs::preset_letter(&self.cfg.gfx_dlssg_preset);
                                self.status_msg = if ru {
                                    format!("DLSS-G пресет {letter} записан в профиль NVIDIA для KSP_x64.exe.")
                                } else {
                                    format!("DLSS-G preset {letter} written to NVIDIA profile for KSP_x64.exe.")
                                };
                            }
                            Err(e) => {
                                self.status_msg = if ru {
                                    format!("Профиль NVIDIA не обновлён: {e}")
                                } else {
                                    format!("NVIDIA profile update failed: {e}")
                                };
                            }
                        }
                    }
                });
                let fg_preset_hint = match nvapi_drs::preset_to_u32(&self.cfg.gfx_dlssg_preset) {
                    1 => self.tr(
                        "A — baseline frame generation model (balanced quality & stability).",
                        "A — базовая модель генерации кадров (баланс качества и стабильности).",
                    ),
                    3 => self.tr(
                        "C — fastest model with lower latency (lighter optical flow).",
                        "C — максимальная скорость и ниже задержка (более лёгкий optical flow).",
                    ),
                    _ => self.tr(
                        "B — cleaner HUD and better stability (less ghosting & text shimmer).",
                        "B — стабильнее и чище HUD (меньше двоения и мерцания текста).",
                    ),
                };
                ui.label(
                    egui::RichText::new(fg_preset_hint)
                        .size(11.5)
                        .color(Colors::TEXT_MUTED),
                );
            }

            ui.add_space(6.0);
            let mut mult_str = self.cfg.gfx_fg_multiplier.clamp(2, 6).to_string();
            ui.horizontal(|ui| {
                ui.label(
                    egui::RichText::new(self.tr("Frame Multiplier:", "Множитель кадров:"))
                        .font(semibold(13.5)),
                );
                if segmented_selector(
                    ui,
                    &mut mult_str,
                    &[
                        ("2", "×2"),
                        ("3", "×3"),
                        ("4", "×4"),
                        ("5", "×5"),
                        ("6", "×6"),
                    ],
                ) {
                    if let Ok(m) = mult_str.parse::<u32>() {
                        self.cfg.gfx_fg_multiplier = m;
                        self.cfg_dirty = true;
                    }
                }
            });
            ui.label(
                egui::RichText::new(self.tr(
                    "DLSS-G runs at ×2 on RTX 40 (up to ×4 on RTX 50); use Multi-FG or FSR FG for ×3–×6.",
                    "DLSS-G работает в режиме ×2 на RTX 40 (и до ×4 на RTX 50); для ×3–×6 выберите «Мульти-FG» или «FSR FG».",
                ))
                .size(11.5)
                .color(Colors::TEXT_MUTED),
            );

            ui.add_space(10.0);
            ui.label(
                egui::RichText::new(self.tr(
                    "Input Latency Reduction (NVIDIA Reflex)",
                    "Снижение задержки ввода (NVIDIA Reflex)",
                ))
                .font(semibold(14.0)),
            );
            if segmented_selector(
                ui,
                &mut self.cfg.gfx_reflex,
                &[
                    ("Off", if ru { "Выкл" } else { "Off" }),
                    ("On", if ru { "Вкл" } else { "On" }),
                    ("OnBoost", if ru { "Вкл + Ускорение" } else { "On + Boost" }),
                ],
            ) {
                self.cfg_dirty = true;
            }
        });

        ui.add_space(10.0);
        egui::CollapsingHeader::new(self.tr(
            "DX12 Bridge Compatibility (startup troubleshooting)",
            "Совместимость DX12-моста (для устранения проблем запуска)",
        ))
        .default_open(false)
        .show(ui, |ui| {
            card_frame(ui, |ui| {
                ui.horizontal(|ui| {
                    let proxy_on = self.health.dxgi_proxy_enabled;
                    ui.vertical(|ui| {
                        ui.label(self.tr(
                            "dxgi.dll proxy (required for DX12 Frame Generation)",
                            "Прокси dxgi.dll (нужен для генерации кадров)",
                        ));
                        ui.label(
                            egui::RichText::new(self.tr(
                                "Temporarily disable the bridge if the game fails to launch after a GPU driver update.",
                                "Если игра не запускается после обновления драйвера видеокарты, временно отключите мост.",
                            ))
                            .size(12.0)
                            .color(Colors::TEXT_MUTED),
                        );
                    });
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let label = if proxy_on {
                            self.tr("Disable bridge", "Отключить мост")
                        } else {
                            self.tr("Enable bridge", "Включить мост")
                        };
                        if ui.button(label).clicked() {
                            match toggle_dxgi_proxy(&self.ksp_root, !proxy_on) {
                                Ok(()) => {
                                    self.health = check_health(&self.ksp_root);
                                    self.status_msg = if !proxy_on {
                                        self.tr(
                                            "Frame Generation bridge enabled.",
                                            "Мост генерации кадров включён.",
                                        )
                                        .into()
                                    } else {
                                        self.tr(
                                            "Bridge disabled — game will launch in standard DX11 mode.",
                                            "Мост отключён — игра запустится в стандартном режиме DX11.",
                                        )
                                        .into()
                                    };
                                }
                                Err(e) => {
                                    self.status_msg = if ru {
                                        format!("Ошибка переключения моста: {e}")
                                    } else {
                                        format!("Failed to toggle bridge: {e}")
                                    };
                                }
                            }
                        }
                    });
                });
            });
        });
    }

    fn draw_mods(&mut self, ui: &mut egui::Ui) {
        let ru = self.is_ru();
        ui.horizontal(|ui| {
            ui.label(
                egui::RichText::new(self.tr("Mods (GameData)", "Моды (GameData)"))
                    .font(semibold(20.0))
                    .color(Colors::TEXT_PRIMARY),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if ui
                    .button(self.tr("Open GameData", "Открыть GameData"))
                    .clicked()
                {
                    open_path_in_explorer(&self.ksp_root.join("GameData"));
                }
                if let Some(mm) = &self.mm_dll {
                    status_badge(ui, &format!("ModuleManager: {mm}"), Colors::SUCCESS);
                } else {
                    status_badge(
                        ui,
                        self.tr("ModuleManager not found", "ModuleManager не найден"),
                        Colors::TEXT_MUTED,
                    );
                }
            });
        });
        ui.label(
            egui::RichText::new(self.tr(
                "Disabled mods are safely moved to GameData_Disabled and are never deleted.",
                "Отключённые моды безопасно переносятся в GameData_Disabled и не удаляются.",
            ))
            .color(Colors::TEXT_MUTED),
        );
        ui.add_space(10.0);

        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr("Mod Profiles", "Профили сборок")).font(semibold(14.0)),
            );
            ui.horizontal(|ui| {
                ui.add(
                    egui::TextEdit::singleline(&mut self.new_profile_name).hint_text(if ru {
                        "Название профиля..."
                    } else {
                        "Profile name..."
                    }),
                );
                if ui
                    .button(self.tr("Save current set", "Сохранить текущий набор"))
                    .clicked()
                    && !self.new_profile_name.trim().is_empty()
                {
                    let name = self.new_profile_name.trim().to_string();
                    let active: Vec<String> = self
                        .mods
                        .iter()
                        .filter(|m| m.enabled && !m.protected)
                        .map(|m| m.name.clone())
                        .collect();
                    self.profiles.profiles.insert(name.clone(), active);
                    let _ = self.profiles.save(&self.profiles_path());
                    self.status_msg = if ru {
                        format!("Профиль «{name}» сохранён.")
                    } else {
                        format!("Profile \"{name}\" saved.")
                    };
                    self.new_profile_name.clear();
                }
            });

            let pnames: Vec<String> = self.profiles.profiles.keys().cloned().collect();
            for pname in pnames {
                ui.horizontal(|ui| {
                    ui.label(&pname);
                    if ui.button(self.tr("Apply", "Применить")).clicked() {
                        if let Some(list) = self.profiles.profiles.get(&pname).cloned() {
                            for m in &self.mods {
                                if m.protected {
                                    continue;
                                }
                                let want = list.iter().any(|x| x == &m.name);
                                let _ = set_mod_enabled(&self.ksp_root, &m.name, want);
                            }
                            self.mods = scan_mods(&self.ksp_root);
                            self.status_msg = if ru {
                                format!("Профиль «{pname}» применён.")
                            } else {
                                format!("Profile \"{pname}\" applied.")
                            };
                        }
                    }
                    if ui.button(self.tr("Delete", "Удалить")).clicked() {
                        self.profiles.profiles.remove(&pname);
                        let _ = self.profiles.save(&self.profiles_path());
                    }
                });
            }
        });

        ui.add_space(10.0);
        ui.horizontal(|ui| {
            ui.label(self.tr("Search mod:", "Поиск мода:"));
            ui.add(
                egui::TextEdit::singleline(&mut self.mod_filter).hint_text(if ru {
                    "Фильтр по названию..."
                } else {
                    "Filter by name..."
                }),
            );
        });
        ui.add_space(6.0);

        let filter = self.mod_filter.to_ascii_lowercase();
        let user_mods: Vec<ModEntry> = self
            .mods
            .iter()
            .filter(|m| {
                !m.protected && (filter.is_empty() || m.name.to_ascii_lowercase().contains(&filter))
            })
            .cloned()
            .collect();

        card_frame(ui, |ui| {
            if user_mods.is_empty() {
                ui.label(
                    egui::RichText::new(self.tr(
                        "No third-party mods found — clean install with KspRustAccel.",
                        "Сторонние моды не найдены — установлена чистая сборка с ускорителем KspRustAccel.",
                    ))
                    .color(Colors::TEXT_MUTED),
                );
            } else {
                for m in user_mods {
                    ui.horizontal(|ui| {
                        let mut en = m.enabled;
                        if toggle_switch(ui, &mut en).changed() {
                            match set_mod_enabled(&self.ksp_root, &m.name, en) {
                                Ok(()) => {
                                    self.mods = scan_mods(&self.ksp_root);
                                    self.status_msg = if ru {
                                        format!(
                                            "Мод «{}» {}.",
                                            m.name,
                                            if en { "включён" } else { "отключён" }
                                        )
                                    } else {
                                        format!(
                                            "Mod \"{}\" {}.",
                                            m.name,
                                            if en { "enabled" } else { "disabled" }
                                        )
                                    };
                                }
                                Err(e) => {
                                    self.status_msg = if ru {
                                        format!("Ошибка: {e}")
                                    } else {
                                        format!("Error: {e}")
                                    };
                                }
                            }
                        }
                        ui.label(egui::RichText::new(&m.name).font(semibold(13.5)));
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            ui.label(
                                egui::RichText::new(if ru {
                                    format!("{} файлов", m.file_count)
                                } else {
                                    format!("{} files", m.file_count)
                                })
                                .size(12.0)
                                .color(Colors::TEXT_MUTED),
                            );
                        });
                    });
                }
            }
        });

        ui.add_space(8.0);
        egui::CollapsingHeader::new(self.tr(
            "Core game folders (protected)",
            "Системные папки игры (защищены от отключения)",
        ))
        .default_open(false)
        .show(ui, |ui| {
            card_frame(ui, |ui| {
                for m in self.mods.iter().filter(|m| m.protected) {
                    ui.horizontal(|ui| {
                        ui.label(&m.name);
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            status_badge(
                                ui,
                                self.tr("Protected", "Защищено"),
                                Colors::WARNING,
                            );
                        });
                    });
                }
            });
        });
    }

    fn draw_saves(&mut self, ui: &mut egui::Ui) {
        let ru = self.is_ru();
        ui.label(
            egui::RichText::new(self.tr("Saves & Backups", "Сохранения и резервные копии"))
                .font(semibold(20.0))
                .color(Colors::TEXT_PRIMARY),
        );
        ui.label(
            egui::RichText::new(self.tr(
                "Create quick ZIP backups of your campaigns before installing new mods.",
                "Делайте быстрые ZIP-копии кампаний перед установкой новых модов.",
            ))
            .color(Colors::TEXT_MUTED),
        );
        ui.add_space(12.0);

        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr("Your Campaigns", "Ваши кампании"))
                    .font(semibold(15.0)),
            );
            ui.add_space(6.0);
            if self.saves.is_empty() {
                ui.label(
                    egui::RichText::new(self.tr(
                        "No campaigns found in saves folder yet.",
                        "В папке saves пока нет кампаний.",
                    ))
                    .color(Colors::TEXT_MUTED),
                );
            } else {
                for s in self.saves.clone() {
                    ui.horizontal(|ui| {
                        ui.label(egui::RichText::new(&s.name).font(semibold(14.0)));
                        ui.label(
                            egui::RichText::new(if ru {
                                format!("{} файлов", s.file_count)
                            } else {
                                format!("{} files", s.file_count)
                            })
                            .size(12.0)
                            .color(Colors::TEXT_MUTED),
                        );
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            if ui
                                .button(self.tr("Create backup (.zip)", "Создать копию (.zip)"))
                                .clicked()
                            {
                                match create_save_backup(&self.ksp_root, &s.name) {
                                    Ok(zp) => {
                                        self.backups = scan_backups(&self.ksp_root);
                                        let zname = zp
                                            .file_name()
                                            .map(|n| n.to_string_lossy().to_string())
                                            .unwrap_or_default();
                                        self.status_msg = if ru {
                                            format!("Копия создана: {zname}")
                                        } else {
                                            format!("Backup created: {zname}")
                                        };
                                    }
                                    Err(e) => {
                                        self.status_msg = if ru {
                                            format!("Ошибка копирования: {e}")
                                        } else {
                                            format!("Backup failed: {e}")
                                        };
                                    }
                                }
                            }
                        });
                    });
                }
            }
        });

        ui.add_space(12.0);
        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr("Backups", "Резервные копии")).font(semibold(15.0)),
            );
            ui.add_space(6.0);
            if self.backups.is_empty() {
                ui.label(
                    egui::RichText::new(self.tr(
                        "No backups yet. Click \"Create backup (.zip)\" above.",
                        "Копий пока нет. Нажмите «Создать копию (.zip)» выше.",
                    ))
                    .color(Colors::TEXT_MUTED),
                );
            } else {
                for b in self.backups.clone() {
                    ui.horizontal(|ui| {
                        ui.label(&b.file_name);
                        ui.label(
                            egui::RichText::new(if ru {
                                format!("{:.1} КБ", b.size_bytes as f64 / 1024.0)
                            } else {
                                format!("{:.1} KB", b.size_bytes as f64 / 1024.0)
                            })
                            .size(12.0)
                            .color(Colors::TEXT_MUTED),
                        );
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            let confirming = self.confirm_restore_path.as_ref() == Some(&b.path);
                            if confirming {
                                if ui.button(self.tr("Cancel", "Отмена")).clicked() {
                                    self.confirm_restore_path = None;
                                }
                                let confirm_btn = egui::Button::new(
                                    egui::RichText::new(
                                        self.tr("Confirm overwrite", "Подтвердить замену"),
                                    )
                                    .color(Color32::WHITE),
                                )
                                .fill(Colors::DANGER);
                                if ui.add(confirm_btn).clicked() {
                                    match restore_backup(&self.ksp_root, &b.path) {
                                        Ok(()) => {
                                            self.saves = scan_saves(&self.ksp_root);
                                            self.confirm_restore_path = None;
                                            self.status_msg = if ru {
                                                format!("Сохранение «{}» восстановлено.", b.file_name)
                                            } else {
                                                format!("Save \"{}\" restored.", b.file_name)
                                            };
                                        }
                                        Err(e) => {
                                            self.status_msg = if ru {
                                                format!("Ошибка восстановления: {e}")
                                            } else {
                                                format!("Restore failed: {e}")
                                            };
                                        }
                                    }
                                }
                            } else if ui.button(self.tr("Restore", "Восстановить")).clicked() {
                                self.confirm_restore_path = Some(b.path.clone());
                            }
                        });
                    });
                }
            }
        });
    }

    fn draw_advanced(&mut self, ui: &mut egui::Ui) {
        let ru = self.is_ru();
        ui.label(
            egui::RichText::new(self.tr(
                "Advanced & Diagnostics",
                "Дополнительно и диагностика",
            ))
            .font(semibold(20.0))
            .color(Colors::TEXT_PRIMARY),
        );
        ui.add_space(12.0);

        card_frame(ui, |ui| {
            ui.horizontal(|ui| {
                let mut all_on = self.all_cpu_rust();
                if toggle_switch(ui, &mut all_on).changed() {
                    self.set_all_cpu(if all_on { "Rust" } else { "Off" });
                }
                ui.vertical(|ui| {
                    ui.label(
                        egui::RichText::new(self.tr(
                            "Full Rust physics & loading acceleration (14 modules)",
                            "Полное ускорение физики и загрузки на Rust (14 модулей)",
                        ))
                        .font(semibold(14.0)),
                    );
                    ui.label(
                        egui::RichText::new(self.tr(
                            "Accelerates orbits, aerodynamics, thermodynamics, buoyancy, and terrain normals up to 11×.",
                            "Ускоряет расчёт орбит, аэродинамики, нагрева, буксировки и рельефа планет до 11×.",
                        ))
                        .size(12.0)
                        .color(Colors::TEXT_MUTED),
                    );
                });
            });

            ui.add_space(8.0);
            egui::CollapsingHeader::new(self.tr(
                "Per-module tuning (advanced)",
                "Тонкая настройка модулей (для продвинутых)",
            ))
            .default_open(false)
            .show(ui, |ui| {
                let mut dirty = false;
                cpu_row(ui, self.tr("Config loading (ConfigNode)", "Загрузка конфигов (ConfigNode)"), &mut self.cfg.config_node_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Drag cubes (DragCube)", "Сопротивление (DragCube)"), &mut self.cfg.drag_cube_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Aero profile setup (DragSetup)", "Расчёт аэро-профиля (DragSetup)"), &mut self.cfg.drag_setup_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Aerodynamics (Multithreaded)", "Аэродинамика (Многопоточная)"), &mut self.cfg.aero_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Solar occlusion", "Солнечная окклюзия"), &mut self.cfg.occlusion_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Shock convection (OccConvection)", "Ударный нагрев (OccConvection)"), &mut self.cfg.occ_convection_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Heat conduction", "Теплопроводность"), &mut self.cfg.conduction_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Thermal integrator (Pass)", "Тепловой интегратор (Pass)"), &mut self.cfg.thermal_pass_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Full thermodynamics (FI)", "Полная термодинамика (FI)"), &mut self.cfg.thermo_full_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Vessel mass & resources", "Масса и ресурсы корабля"), &mut self.cfg.mass_stats_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Orbital solver (Kepler)", "Орбитальный расчёт (Kepler)"), &mut self.cfg.orbit_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Vessel physics (VesselStats)", "Физика корабля (VesselStats)"), &mut self.cfg.vessel_stats_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Part buoyancy (Buoyancy)", "Плавучесть деталей (Buoyancy)"), &mut self.cfg.buoyancy_mode, &mut dirty, ru);
                cpu_row(ui, self.tr("Terrain normals (PQS)", "Нормали рельефа планет (PQS)"), &mut self.cfg.pqs_mode, &mut dirty, ru);
                if dirty {
                    self.cfg_dirty = true;
                }
            });
        });

        ui.add_space(10.0);
        card_frame(ui, |ui| {
            ui.label(
                egui::RichText::new(self.tr(
                    "Memory, Overlay & Launch",
                    "Память, оверлей и запуск",
                ))
                .font(semibold(15.0)),
            );
            ui.add_space(6.0);
            ui.horizontal(|ui| {
                ui.label(self.tr(
                    "GC heap padding (MB):",
                    "Запас памяти сборщика мусора (МБ):",
                ));
                if ui
                    .add(egui::DragValue::new(&mut self.cfg.gc_heap_padding_mb).range(0..=1024))
                    .changed()
                {
                    self.cfg_dirty = true;
                }
                ui.label(self.tr("GC slice (ms):", "Пауза GC (мс):"));
                if ui
                    .add(egui::DragValue::new(&mut self.cfg.gc_incremental_slice_ms).range(0..=16))
                    .changed()
                {
                    self.cfg_dirty = true;
                }
            });
            ui.horizontal(|ui| {
                if ui
                    .checkbox(
                        &mut self.cfg.profiler_enabled,
                        if ru {
                            "Включить счётчики профилировщика"
                        } else {
                            "Enable profiler counters"
                        },
                    )
                    .changed()
                {
                    self.cfg_dirty = true;
                }
                ui.label(self.tr("Overlay hotkey: Alt+", "Клавиша оверлея: Alt+"));
                if ui
                    .add_sized(
                        [70.0, 24.0],
                        egui::TextEdit::singleline(&mut self.cfg.overlay_hotkey),
                    )
                    .changed()
                {
                    self.cfg_dirty = true;
                }
            });
            ui.checkbox(
                &mut self.launch_opts.force_d3d11,
                if ru {
                    "Принудительный DirectX 11 (-force-d3d11, нужен для DLSS/FG)"
                } else {
                    "Force DirectX 11 (-force-d3d11, required for DLSS/FG)"
                },
            );
            ui.checkbox(
                &mut self.launch_opts.clear_mm_cache,
                if ru {
                    "Очищать кэш ModuleManager перед следующим запуском"
                } else {
                    "Clear ModuleManager cache before next launch"
                },
            );
            ui.horizontal(|ui| {
                ui.label(self.tr("Extra launch args:", "Доп. параметры запуска:"));
                ui.text_edit_singleline(&mut self.launch_opts.extra_args);
            });
        });

        ui.add_space(10.0);
        card_frame(ui, |ui| {
            ui.horizontal(|ui| {
                ui.label(
                    egui::RichText::new(self.tr("KSP.log Health Check", "Проверка журнала KSP.log"))
                        .font(semibold(15.0)),
                );
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    if ui.button(self.tr("Open KSP.log", "Открыть KSP.log")).clicked() {
                        open_path_in_explorer(&self.ksp_root.join("KSP.log"));
                    }
                    if !self.log_report.exists {
                        status_badge(
                            ui,
                            self.tr("Log not found", "Лог не найден"),
                            Colors::TEXT_MUTED,
                        );
                    } else if self.log_report.exc_lines.is_empty() {
                        status_badge(
                            ui,
                            self.tr("No [EXC] errors found", "Ошибок [EXC] не найдено"),
                            Colors::SUCCESS,
                        );
                    } else {
                        status_badge(
                            ui,
                            &if ru {
                                format!("Найдено [EXC]: {}", self.log_report.exc_lines.len())
                            } else {
                                format!("Found [EXC]: {}", self.log_report.exc_lines.len())
                            },
                            Colors::DANGER,
                        );
                    }
                });
            });

            if self.log_report.exists {
                if !self.log_report.rust_init_line.is_empty() {
                    ui.label(
                        egui::RichText::new(&self.log_report.rust_init_line)
                            .size(11.5)
                            .color(Colors::TEXT_MUTED),
                    );
                }
                if !self.log_report.gfx_init_line.is_empty() {
                    ui.label(
                        egui::RichText::new(&self.log_report.gfx_init_line)
                            .size(11.5)
                            .color(Colors::TEXT_MUTED),
                    );
                }
                if !self.log_report.exc_lines.is_empty() {
                    egui::CollapsingHeader::new(self.tr(
                        "Show [EXC] error list",
                        "Показать список ошибок [EXC]",
                    ))
                    .default_open(false)
                    .show(ui, |ui| {
                        for line in &self.log_report.exc_lines {
                            ui.label(egui::RichText::new(line).monospace().size(11.5));
                        }
                    });
                }
            }
        });
    }
}

fn preset_card(ui: &mut egui::Ui, title: &str, desc: &str, active: bool, ru: bool) -> bool {
    let fill = if active {
        Color32::from_rgb(24, 42, 68)
    } else {
        Colors::BG_CARD
    };
    let stroke = if active {
        Stroke::new(1.5_f32, Colors::ACCENT)
    } else {
        Stroke::new(1.0_f32, Colors::BORDER)
    };
    let resp = egui::Frame::none()
        .fill(fill)
        .stroke(stroke)
        .rounding(Rounding::same(10.0))
        .inner_margin(egui::Margin::symmetric(14.0, 12.0))
        .show(ui, |ui| {
            ui.set_min_height(84.0);
            ui.horizontal(|ui| {
                ui.label(
                    egui::RichText::new(title)
                        .font(semibold(14.0))
                        .color(Colors::TEXT_PRIMARY),
                );
                if active {
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        status_badge(ui, if ru { "Выбран" } else { "Selected" }, Colors::ACCENT);
                    });
                }
            });
            ui.add_space(4.0);
            ui.label(
                egui::RichText::new(desc)
                    .size(12.0)
                    .color(Colors::TEXT_MUTED),
            );
        })
        .response;
    resp.interact(egui::Sense::click()).clicked()
}

fn health_line(ui: &mut egui::Ui, title: &str, ok: bool, ok_label: &str, fail_label: &str) {
    ui.horizontal(|ui| {
        ui.label(title);
        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
            status_badge(
                ui,
                if ok { ok_label } else { fail_label },
                if ok { Colors::SUCCESS } else { Colors::WARNING },
            );
        });
    });
}

fn cpu_row(ui: &mut egui::Ui, label: &str, val: &mut String, dirty: &mut bool, ru: bool) {
    ui.horizontal(|ui| {
        ui.add_sized([260.0, 22.0], egui::Label::new(label));
        if segmented_selector(
            ui,
            val,
            &[
                ("Off", if ru { "Выкл" } else { "Off" }),
                ("Shadow", if ru { "Тест" } else { "Shadow" }),
                ("Rust", "Rust"),
            ],
        ) {
            *dirty = true;
        }
    });
}

fn detect_ksp_root() -> PathBuf {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            if dir.join("KSP_x64.exe").exists() {
                return dir.to_path_buf();
            }
        }
    }
    if let Ok(cwd) = std::env::current_dir() {
        if cwd.join("KSP_x64.exe").exists() {
            return cwd;
        }
    }
    PathBuf::from(r"d:\SteamLibrary\steamapps\common\Kerbal Space Program")
}

fn main() -> eframe::Result<()> {
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size([960.0, 660.0])
            .with_min_inner_size([800.0, 540.0])
            .with_title("KSPForever — Kerbal Space Program Launcher"),
        ..Default::default()
    };
    eframe::run_native(
        "KSPForever",
        options,
        Box::new(|cc| Ok(Box::new(KspForeverApp::new(cc)))),
    )
}
