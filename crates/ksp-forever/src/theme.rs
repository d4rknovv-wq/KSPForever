use eframe::egui::{
    self, Color32, FontData, FontDefinitions, FontFamily, FontId, Pos2, Rounding, Stroke,
    TextStyle, Vec2,
};
use std::fs;

pub struct Colors;

impl Colors {
    pub const BG_CANVAS: Color32 = Color32::from_rgb(13, 17, 23);
    pub const BG_SIDEBAR: Color32 = Color32::from_rgb(17, 22, 32);
    pub const BG_CARD: Color32 = Color32::from_rgb(22, 28, 40);
    pub const BG_CARD_HOVER: Color32 = Color32::from_rgb(30, 38, 54);
    pub const BG_CONTROL: Color32 = Color32::from_rgb(32, 39, 52);
    pub const BORDER: Color32 = Color32::from_rgb(39, 49, 66);

    pub const ACCENT: Color32 = Color32::from_rgb(47, 129, 247);
    pub const ACCENT_HOVER: Color32 = Color32::from_rgb(68, 147, 248);
    pub const SUCCESS: Color32 = Color32::from_rgb(63, 185, 80);
    pub const WARNING: Color32 = Color32::from_rgb(210, 153, 34);
    pub const DANGER: Color32 = Color32::from_rgb(248, 81, 73);

    pub const TEXT_PRIMARY: Color32 = Color32::from_rgb(240, 246, 252);
    pub const TEXT_MUTED: Color32 = Color32::from_rgb(139, 148, 158);
}

pub fn apply_theme(ctx: &egui::Context) {
    install_fonts(ctx);

    let mut style = (*ctx.style()).clone();
    style.spacing.item_spacing = Vec2::new(10.0, 10.0);
    style.spacing.button_padding = Vec2::new(14.0, 7.0);
    style.spacing.interact_size = Vec2::new(40.0, 28.0);
    style.spacing.slider_width = 210.0;

    style.text_styles.insert(
        TextStyle::Heading,
        FontId::new(20.0, FontFamily::Proportional),
    );
    style
        .text_styles
        .insert(TextStyle::Body, FontId::new(13.5, FontFamily::Proportional));
    style.text_styles.insert(
        TextStyle::Button,
        FontId::new(13.5, FontFamily::Proportional),
    );
    style.text_styles.insert(
        TextStyle::Small,
        FontId::new(11.5, FontFamily::Proportional),
    );
    style.text_styles.insert(
        TextStyle::Monospace,
        FontId::new(12.0, FontFamily::Monospace),
    );

    let mut v = egui::Visuals::dark();
    v.panel_fill = Colors::BG_CANVAS;
    v.window_fill = Colors::BG_CARD;
    v.extreme_bg_color = Color32::from_rgb(10, 13, 18);
    v.faint_bg_color = Colors::BG_CARD;

    v.window_rounding = Rounding::same(10.0);
    v.menu_rounding = Rounding::same(8.0);

    v.widgets.noninteractive.bg_fill = Colors::BG_CARD;
    v.widgets.noninteractive.bg_stroke = Stroke::new(1.0_f32, Colors::BORDER);
    v.widgets.noninteractive.fg_stroke = Stroke::new(1.0_f32, Colors::TEXT_PRIMARY);
    v.widgets.noninteractive.rounding = Rounding::same(8.0);

    v.widgets.inactive.bg_fill = Colors::BG_CONTROL;
    v.widgets.inactive.bg_stroke = Stroke::new(1.0_f32, Colors::BORDER);
    v.widgets.inactive.fg_stroke = Stroke::new(1.0_f32, Colors::TEXT_PRIMARY);
    v.widgets.inactive.rounding = Rounding::same(8.0);

    v.widgets.hovered.bg_fill = Colors::BG_CARD_HOVER;
    v.widgets.hovered.bg_stroke = Stroke::new(1.0_f32, Colors::ACCENT);
    v.widgets.hovered.fg_stroke = Stroke::new(1.0_f32, Colors::TEXT_PRIMARY);
    v.widgets.hovered.rounding = Rounding::same(8.0);

    v.widgets.active.bg_fill = Colors::ACCENT;
    v.widgets.active.bg_stroke = Stroke::new(1.0_f32, Colors::ACCENT_HOVER);
    v.widgets.active.fg_stroke = Stroke::new(1.0_f32, Color32::WHITE);
    v.widgets.active.rounding = Rounding::same(8.0);

    v.selection.bg_fill = Colors::ACCENT;
    v.selection.stroke = Stroke::new(1.0_f32, Color32::WHITE);

    style.visuals = v;
    ctx.set_style(style);
}

fn install_fonts(ctx: &egui::Context) {
    let mut fonts = FontDefinitions::default();
    let fonts_dir = std::env::var_os("WINDIR")
        .map(std::path::PathBuf::from)
        .unwrap_or_else(|| std::path::PathBuf::from(r"C:\Windows"))
        .join("Fonts");
    let regular_path = fonts_dir.join("segoeui.ttf");
    let semibold_path = fonts_dir.join("seguisb.ttf");

    let mut fallback = fonts
        .families
        .get(&FontFamily::Proportional)
        .cloned()
        .unwrap_or_default();

    if let Ok(bytes) = fs::read(&regular_path) {
        fonts
            .font_data
            .insert("segoe_ui".into(), FontData::from_owned(bytes));
        if let Some(fam) = fonts.families.get_mut(&FontFamily::Proportional) {
            fam.insert(0, "segoe_ui".into());
        }
        fallback.insert(0, "segoe_ui".into());
    }

    if let Ok(bytes) = fs::read(&semibold_path) {
        fonts
            .font_data
            .insert("segoe_ui_sb".into(), FontData::from_owned(bytes));
        fallback.insert(0, "segoe_ui_sb".into());
    }

    fonts
        .families
        .insert(FontFamily::Name("semibold".into()), fallback);

    ctx.set_fonts(fonts);
}

pub fn semibold(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("semibold".into()))
}

pub fn card_frame<R>(ui: &mut egui::Ui, add_contents: impl FnOnce(&mut egui::Ui) -> R) -> R {
    egui::Frame::none()
        .fill(Colors::BG_CARD)
        .stroke(Stroke::new(1.0_f32, Colors::BORDER))
        .rounding(Rounding::same(10.0))
        .inner_margin(egui::Margin::symmetric(16.0, 14.0))
        .show(ui, add_contents)
        .inner
}

pub fn toggle_switch(ui: &mut egui::Ui, on: &mut bool) -> egui::Response {
    let desired_size = Vec2::new(40.0, 22.0);
    let (rect, mut response) = ui.allocate_exact_size(desired_size, egui::Sense::click());
    if response.clicked() {
        *on = !*on;
        response.mark_changed();
    }
    response.widget_info(|| {
        egui::WidgetInfo::selected(egui::WidgetType::Checkbox, ui.is_enabled(), *on, "")
    });

    if ui.is_rect_visible(rect) {
        let how_on = ui.ctx().animate_bool_responsive(response.id, *on);
        let bg = if *on {
            Colors::ACCENT
        } else {
            Color32::from_rgb(48, 54, 61)
        };
        let border = if response.hovered() {
            Colors::ACCENT_HOVER
        } else {
            Colors::BORDER
        };
        ui.painter()
            .rect(rect, Rounding::same(11.0), bg, Stroke::new(1.0_f32, border));

        let radius = rect.height() * 0.5 - 3.0;
        let circle_x = egui::lerp(
            (rect.left() + radius + 3.0)..=(rect.right() - radius - 3.0),
            how_on,
        );
        let center = Pos2::new(circle_x, rect.center().y);
        ui.painter().circle_filled(center, radius, Color32::WHITE);
    }

    response
}

pub fn segmented_selector(
    ui: &mut egui::Ui,
    current: &mut String,
    options: &[(&str, &str)],
) -> bool {
    let mut changed = false;
    egui::Frame::none()
        .fill(Color32::from_rgb(13, 17, 23))
        .stroke(Stroke::new(1.0_f32, Colors::BORDER))
        .rounding(Rounding::same(8.0))
        .inner_margin(egui::Margin::same(3.0))
        .show(ui, |ui| {
            ui.horizontal_wrapped(|ui| {
                ui.spacing_mut().item_spacing.x = 4.0;
                for &(val, label) in options {
                    let active = current.eq_ignore_ascii_case(val);
                    let fill = if active {
                        Colors::ACCENT
                    } else {
                        Color32::TRANSPARENT
                    };
                    let text_col = if active {
                        Color32::WHITE
                    } else {
                        Colors::TEXT_MUTED
                    };
                    let btn =
                        egui::Button::new(egui::RichText::new(label).color(text_col).size(13.0))
                            .fill(fill)
                            .stroke(Stroke::NONE)
                            .rounding(Rounding::same(6.0));
                    if ui.add(btn).clicked() && !active {
                        *current = val.to_string();
                        changed = true;
                    }
                }
            });
        });
    changed
}

pub fn status_badge(ui: &mut egui::Ui, text: &str, color: Color32) {
    let bg = Color32::from_rgba_unmultiplied(color.r(), color.g(), color.b(), 28);
    let border = Color32::from_rgba_unmultiplied(color.r(), color.g(), color.b(), 95);
    egui::Frame::none()
        .fill(bg)
        .stroke(Stroke::new(1.0_f32, border))
        .rounding(Rounding::same(6.0))
        .inner_margin(egui::Margin::symmetric(8.0, 3.0))
        .show(ui, |ui| {
            ui.label(egui::RichText::new(text).color(color).size(12.0));
        });
}

pub fn draw_hero_banner(ui: &mut egui::Ui, subtitle: &str, gfx_summary: &str) {
    let desired = Vec2::new(ui.available_width(), 126.0);
    let (rect, _) = ui.allocate_exact_size(desired, egui::Sense::hover());
    if !ui.is_rect_visible(rect) {
        return;
    }

    let p = ui.painter_at(rect);
    p.rect(
        rect,
        Rounding::same(12.0),
        Color32::from_rgb(15, 22, 36),
        Stroke::new(1.0_f32, Colors::BORDER),
    );

    // Subtle orbital horizon glow on the right side
    let glow_center = Pos2::new(rect.right() - 120.0, rect.bottom() + 260.0);
    p.circle_filled(
        glow_center,
        310.0,
        Color32::from_rgba_unmultiplied(31, 111, 235, 32),
    );
    p.circle_stroke(
        glow_center,
        310.0,
        Stroke::new(2.0_f32, Color32::from_rgba_unmultiplied(88, 166, 255, 85)),
    );
    p.circle_filled(
        Pos2::new(rect.right() - 120.0, rect.bottom() + 268.0),
        304.0,
        Color32::from_rgb(13, 19, 30),
    );

    // Crisp star dots
    let stars = [
        (0.18, 0.22, 1.3),
        (0.32, 0.15, 1.0),
        (0.55, 0.28, 1.5),
        (0.68, 0.18, 1.1),
        (0.79, 0.34, 1.4),
        (0.88, 0.21, 1.2),
        (0.92, 0.45, 1.0),
        (0.45, 0.42, 0.9),
    ];
    for (sx, sy, r) in stars {
        let pos = Pos2::new(
            rect.left() + rect.width() * sx,
            rect.top() + rect.height() * sy,
        );
        p.circle_filled(pos, r, Color32::from_rgba_unmultiplied(220, 235, 255, 150));
    }

    let text_left = rect.left() + 22.0;
    p.text(
        Pos2::new(text_left, rect.top() + 24.0),
        egui::Align2::LEFT_TOP,
        "Kerbal Space Program",
        semibold(23.0),
        Colors::TEXT_PRIMARY,
    );
    p.text(
        Pos2::new(text_left, rect.top() + 56.0),
        egui::Align2::LEFT_TOP,
        subtitle,
        FontId::new(13.0, FontFamily::Proportional),
        Colors::TEXT_MUTED,
    );
    p.text(
        Pos2::new(text_left, rect.top() + 86.0),
        egui::Align2::LEFT_TOP,
        gfx_summary,
        FontId::new(12.5, FontFamily::Proportional),
        Color32::from_rgb(121, 192, 255),
    );
}
