//! Batched cylinder occlusion solver matching KSP's `UpdateOcclusionSolar` / `UpdateOcclusionBody`.

use std::cell::RefCell;

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct OcclusionParams {
    pub dir_x: f32,
    pub dir_y: f32,
    pub dir_z: f32,
    pub qx: f32,
    pub qy: f32,
    pub qz: f32,
    pub qw: f32,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct PartBoxInput {
    pub m00: f32,
    pub m01: f32,
    pub m02: f32,
    pub m03: f32,
    pub m10: f32,
    pub m11: f32,
    pub m12: f32,
    pub m13: f32,
    pub m20: f32,
    pub m21: f32,
    pub m22: f32,
    pub m23: f32,
    pub wc_x: f32,
    pub wc_y: f32,
    pub wc_z: f32,
    pub ws_x: f32,
    pub ws_y: f32,
    pub ws_z: f32,
}

#[derive(Debug, Clone, Copy, Default)]
struct ProjectedPart {
    max_dot: f64,
    ext_x: f64,
    ext_y: f64,
    neg_cx: f64,
    neg_cy: f64,
    min_x: f64,
    max_x: f64,
    min_y: f64,
    max_y: f64,
}

#[derive(Debug, Clone, Copy, Default)]
struct Occluder {
    ext_x: f64,
    ext_y: f64,
    neg_cx: f64,
    neg_cy: f64,
}

struct Scratch {
    parts: Vec<ProjectedPart>,
    order: Vec<usize>,
    occluders: Vec<Occluder>,
}

thread_local! {
    static SCRATCH: RefCell<Scratch> = const {
        RefCell::new(Scratch {
            parts: Vec::new(),
            order: Vec::new(),
            occluders: Vec::new(),
        })
    };
}

/// Computes `sunAreaMultiplier` / `bodyAreaMultiplier` for all `parts` in a single batched pass.
///
/// Returns the number of active occluders.
pub fn compute_cylinder_occlusion(
    params: &OcclusionParams,
    parts: &[PartBoxInput],
    out_mults: &mut [f64],
) -> usize {
    let count = parts.len().min(out_mults.len());
    if count == 0 {
        return 0;
    }

    // Precompute X and Z rows of `Quaternion * Vector3` once per vessel.
    let qx = params.qx;
    let qy = params.qy;
    let qz = params.qz;
    let qw = params.qw;
    let n = qx * 2.0;
    let n2 = qy * 2.0;
    let n3 = qz * 2.0;
    let n4 = qx * n;
    let n5 = qy * n2;
    let n6 = qz * n3;
    let n7 = qx * n2;
    let n8 = qx * n3;
    let n9 = qy * n3;
    let n10 = qw * n;
    let n11 = qw * n2;
    let n12 = qw * n3;

    let rx = [1.0 - (n5 + n6), n7 - n12, n8 + n11];
    let rz = [n8 - n11, n9 + n10, 1.0 - (n4 + n5)];

    let dx = params.dir_x as f64;
    let dy = params.dir_y as f64;
    let dz = params.dir_z as f64;

    SCRATCH.with(|cell| {
        let sc = &mut *cell.borrow_mut();
        sc.parts.clear();
        sc.order.clear();
        sc.occluders.clear();

        if sc.parts.capacity() < count {
            sc.parts.reserve(count - sc.parts.capacity());
        }
        if sc.order.capacity() < count {
            sc.order.reserve(count - sc.order.capacity());
        }
        if sc.occluders.capacity() < count {
            sc.occluders.reserve(count - sc.occluders.capacity());
        }

        for (idx, p) in parts[..count].iter().enumerate() {
            let cx = p.m00 * p.wc_x + p.m01 * p.wc_y + p.m02 * p.wc_z + p.m03;
            let cy = p.m10 * p.wc_x + p.m11 * p.wc_y + p.m12 * p.wc_z + p.m13;
            let cz = p.m20 * p.wc_x + p.m21 * p.wc_y + p.m22 * p.wc_z + p.m23;

            let hx = 0.5 * p.ws_x;
            let hy = 0.5 * p.ws_y;
            let hz = 0.5 * p.ws_z;

            let e0x = p.m00 * hx;
            let e0y = p.m10 * hx;
            let e0z = p.m20 * hx;

            let e1x = p.m01 * hy;
            let e1y = p.m11 * hy;
            let e1z = p.m21 * hy;

            let e2x = p.m02 * hz;
            let e2y = p.m12 * hz;
            let e2z = p.m22 * hz;

            let max_dot = (cx as f64 * dx + cy as f64 * dy + cz as f64 * dz)
                + (e0x as f64 * dx + e0y as f64 * dy + e0z as f64 * dz).abs()
                + (e1x as f64 * dx + e1y as f64 * dy + e1z as f64 * dz).abs()
                + (e2x as f64 * dx + e2y as f64 * dy + e2z as f64 * dz).abs();

            let proj_cx = rx[0] * cx + rx[1] * cy + rx[2] * cz;
            let ext_x = (rx[0] * e0x + rx[1] * e0y + rx[2] * e0z).abs()
                + (rx[0] * e1x + rx[1] * e1y + rx[2] * e1z).abs()
                + (rx[0] * e2x + rx[1] * e2y + rx[2] * e2z).abs();

            let proj_cy = rz[0] * cx + rz[1] * cy + rz[2] * cz;
            let ext_y = (rz[0] * e0x + rz[1] * e0y + rz[2] * e0z).abs()
                + (rz[0] * e1x + rz[1] * e1y + rz[2] * e1z).abs()
                + (rz[0] * e2x + rz[1] * e2y + rz[2] * e2z).abs();

            let min_x = (proj_cx - ext_x) as f64;
            let max_x = (proj_cx + ext_x) as f64;
            let min_y = (proj_cy - ext_y) as f64;
            let max_y = (proj_cy + ext_y) as f64;

            sc.parts.push(ProjectedPart {
                max_dot,
                ext_x: ext_x as f64,
                ext_y: ext_y as f64,
                neg_cx: -(proj_cx as f64),
                neg_cy: -(proj_cy as f64),
                min_x,
                max_x,
                min_y,
                max_y,
            });
            sc.order.push(idx);
        }

        // Sort descending by `max_dot` (closest to sun/body first).
        let parts_ref = &sc.parts;
        sc.order
            .sort_unstable_by(|&a, &b| parts_ref[b].max_dot.total_cmp(&parts_ref[a].max_dot));

        let first_idx = sc.order[0];
        let first = sc.parts[first_idx];
        out_mults[first_idx] = 1.0;
        sc.occluders.push(Occluder {
            ext_x: first.ext_x,
            ext_y: first.ext_y,
            neg_cx: first.neg_cx,
            neg_cy: first.neg_cy,
        });

        for k in 1..count {
            let idx = sc.order[k];
            let p = sc.parts[idx];
            let p_area = (p.max_x - p.min_x) * (p.max_y - p.min_y);
            let mut mult = 1.0_f64;

            if p_area != 0.0 {
                let inv_area = 1.0 / p_area;
                for occ in &sc.occluders {
                    let rx = p.max_x + occ.neg_cx;
                    if rx < -occ.ext_x {
                        continue;
                    }
                    let lx = p.min_x + occ.neg_cx;
                    if lx > occ.ext_x {
                        continue;
                    }
                    let ry = p.max_y + occ.neg_cy;
                    if ry < -occ.ext_y {
                        continue;
                    }
                    let ly = p.min_y + occ.neg_cy;
                    if ly > occ.ext_y {
                        continue;
                    }

                    let ix = (occ.ext_x.min(rx) - (-occ.ext_x).max(lx)).max(0.0);
                    let iy = (occ.ext_y.min(ry) - (-occ.ext_y).max(ly)).max(0.0);
                    let frac = (ix * iy) * inv_area;
                    if !frac.is_nan() {
                        mult -= frac;
                    }
                    if mult <= 0.001 {
                        mult = 0.0;
                        break;
                    }
                }
            }

            out_mults[idx] = mult;
            if mult > 0.0 {
                sc.occluders.push(Occluder {
                    ext_x: p.ext_x,
                    ext_y: p.ext_y,
                    neg_cx: p.neg_cx,
                    neg_cy: p.neg_cy,
                });
            }
        }

        sc.occluders.len()
    })
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ConvectionOcclusionParams {
    pub dir_x: f32,
    pub dir_y: f32,
    pub dir_z: f32,
    pub qx: f32,
    pub qy: f32,
    pub qz: f32,
    pub qw: f32,
    pub mach: f64,
    pub detached_shock_heat_mult: f64,
    pub detached_shock_coeff_mult: f64,
    pub detached_behind_shock_heat_mult: f64,
    pub detached_behind_shock_coeff_mult: f64,
    pub detached_shock_mach_angle_mult: f64,
    pub detached_shock_start_angle: f64,
    pub detached_shock_end_angle: f64,
    pub oblique_shock_angle_mult: f64,
    pub oblique_shock_part_angle_mult: f64,
    pub oblique_shock_min_angle_mult: f64,
    pub oblique_shock_cone_heat_mult: f64,
    pub oblique_shock_cone_coeff_mult: f64,
    pub oblique_shock_cyl_heat_mult: f64,
    pub oblique_shock_cyl_coeff_mult: f64,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ConvPartBoxInput {
    pub m00: f32,
    pub m01: f32,
    pub m02: f32,
    pub m03: f32,
    pub m10: f32,
    pub m11: f32,
    pub m12: f32,
    pub m13: f32,
    pub m20: f32,
    pub m21: f32,
    pub m22: f32,
    pub m23: f32,
    pub wc_x: f32,
    pub wc_y: f32,
    pub wc_z: f32,
    pub ws_x: f32,
    pub ws_y: f32,
    pub ws_z: f32,
    pub projected_area: f32,
    pub inv_fineness: f32,
    pub max_width_depth: f32,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ConvPartOutput {
    pub area_mult: f64,
    pub temp_mult: f64,
    pub coeff_mult: f64,
}

#[derive(Debug, Clone, Copy, Default)]
struct ConvProjectedPart {
    max_dot: f64,
    centroid_dot: f64,
    proj_cx: f32,
    proj_cy: f32,
    proj_cz: f32,
    projected_radius: f64,
    inv_fineness: f64,
    min_x: f64,
    max_x: f64,
    min_y: f64,
    max_y: f64,
    ext_x: f64,
    ext_y: f64,
    neg_cx: f64,
    neg_cy: f64,
}

#[derive(Debug, Clone, Copy, Default)]
struct ShockCone {
    cx: f32,
    cy: f32,
    cz: f32,
    radius: f64,
    neg_cx: f64,
    neg_cy: f64,
    ext_x: f64,
    ext_y: f64,
    shock_nose_dot: f64,
    shock_angle: f64,
    occlude_temp_mult: f64,
    occlude_area_mult: f64,
    occlude_coeff_mult: f64,
    shock_temp_mult: f64,
    shock_coeff_mult: f64,
}

struct ConvScratch {
    parts: Vec<ConvProjectedPart>,
    order: Vec<usize>,
    cones: Vec<ShockCone>,
}

thread_local! {
    static CONV_SCRATCH: RefCell<ConvScratch> = const {
        RefCell::new(ConvScratch {
            parts: Vec::new(),
            order: Vec::new(),
            cones: Vec::new(),
        })
    };
}

#[inline]
fn util_lerp(a: f64, b: f64, t: f64) -> f64 {
    let clamped = t.clamp(0.0, 1.0);
    (1.0 - clamped) * a + clamped * b
}

#[inline]
fn setup_shock_cone(
    p: &ConvProjectedPart,
    temp_mult: &mut f64,
    coeff_mult: &mut f64,
    sqrt_mach: f64,
    mach_angle: f64,
    detach_angle: f64,
    params: &ConvectionOcclusionParams,
) -> ShockCone {
    let part_angle = p.inv_fineness.asin();
    let detached = p.inv_fineness >= 1.0 || part_angle > detach_angle;

    if detached {
        let shock_nose_dot = p.max_dot + p.projected_radius * p.inv_fineness;
        let shock_angle = util_lerp(
            params.detached_shock_end_angle,
            params.detached_shock_start_angle,
            sqrt_mach * params.detached_shock_mach_angle_mult,
        );
        let shock_temp_mult = params.detached_behind_shock_heat_mult;
        let shock_coeff_mult = params.detached_behind_shock_coeff_mult;

        if *temp_mult < params.detached_shock_heat_mult - 0.05
            || *coeff_mult < params.detached_shock_coeff_mult - 0.05
        {
            *temp_mult = shock_temp_mult;
            *coeff_mult = shock_coeff_mult;
        } else {
            *temp_mult = params.detached_shock_heat_mult;
            *coeff_mult = params.detached_shock_coeff_mult;
        }

        ShockCone {
            cx: p.proj_cx,
            cy: p.proj_cy,
            cz: p.proj_cz,
            radius: p.projected_radius,
            neg_cx: p.neg_cx,
            neg_cy: p.neg_cy,
            ext_x: p.ext_x,
            ext_y: p.ext_y,
            shock_nose_dot,
            shock_angle,
            occlude_temp_mult: 0.0,
            occlude_area_mult: 0.0,
            occlude_coeff_mult: 0.0,
            shock_temp_mult,
            shock_coeff_mult,
        }
    } else {
        let shock_nose_dot = p.max_dot;
        let shock_angle = (part_angle * params.oblique_shock_min_angle_mult).max(
            mach_angle * params.oblique_shock_angle_mult
                + part_angle * params.oblique_shock_part_angle_mult,
        );

        let (occ_t, shock_t, occ_c, shock_c) = if *temp_mult
            < params.detached_shock_heat_mult - 0.05
            || *coeff_mult < params.detached_shock_coeff_mult - 0.05
        {
            let t_base = (*temp_mult).max(params.detached_behind_shock_heat_mult);
            let c_base = (*coeff_mult).max(params.detached_behind_shock_coeff_mult);
            (
                t_base.min(params.oblique_shock_cyl_heat_mult),
                t_base.min(params.oblique_shock_cone_heat_mult),
                c_base.min(params.oblique_shock_cyl_coeff_mult),
                c_base.min(params.oblique_shock_cone_coeff_mult),
            )
        } else {
            (
                params.oblique_shock_cyl_heat_mult,
                params.oblique_shock_cone_heat_mult,
                params.oblique_shock_cyl_coeff_mult,
                params.oblique_shock_cone_coeff_mult,
            )
        };

        ShockCone {
            cx: p.proj_cx,
            cy: p.proj_cy,
            cz: p.proj_cz,
            radius: p.projected_radius,
            neg_cx: p.neg_cx,
            neg_cy: p.neg_cy,
            ext_x: p.ext_x,
            ext_y: p.ext_y,
            shock_nose_dot,
            shock_angle,
            occlude_temp_mult: occ_t,
            occlude_area_mult: 1.0,
            occlude_coeff_mult: occ_c,
            shock_temp_mult: shock_t,
            shock_coeff_mult: shock_c,
        }
    }
}

#[inline]
fn area_of_intersection(r0: f64, r1: f64, d_sq: f64) -> f64 {
    let sum_r = r0 + r1;
    if r0 <= 0.0 || d_sq < 0.0 || d_sq >= sum_r * sum_r {
        return 0.0;
    }
    if r1 <= 0.0 {
        return 1.0;
    }
    let d = d_sq.sqrt();
    if r0 >= d + r1 {
        return 1.0;
    }
    let r1_sq = r1 * r1;
    if r1 >= d + r0 {
        let ratio = (r0 * r0) / r1_sq;
        return ratio.clamp(0.0, 1.0);
    }

    let (a, b) = if r1 < r0 { (r1, r0) } else { (r0, r1) };
    let a_sq = a * a;
    let b_sq = b * b;
    let p1 = a_sq * ((d_sq + a_sq - b_sq) / (2.0 * d * a)).clamp(-1.0, 1.0).acos();
    let p2 = b_sq * ((d_sq + b_sq - a_sq) / (2.0 * d * b)).clamp(-1.0, 1.0).acos();
    let rad = ((-d + sum_r) * (d + a - b) * (d - a + b) * (d + sum_r)).max(0.0);
    let p3 = 0.5 * rad.sqrt();
    if p1.is_nan() || p2.is_nan() || p3.is_nan() {
        return 0.0;
    }
    (p1 + p2 - p3) / (std::f64::consts::PI * r1_sq)
}

#[inline]
fn get_shock_stats(
    p: &ConvProjectedPart,
    cone: &ShockCone,
    temp_mult: &mut f64,
    coeff_mult: &mut f64,
) -> f64 {
    let p_area = (p.max_x - p.min_x) * (p.max_y - p.min_y);
    let mut rect_rect = if p_area == 0.0 {
        1.0
    } else {
        let rx = p.max_x + cone.neg_cx;
        let lx = p.min_x + cone.neg_cx;
        let ry = p.max_y + cone.neg_cy;
        let ly = p.min_y + cone.neg_cy;
        if rx < -cone.ext_x || lx > cone.ext_x || ry < -cone.ext_y || ly > cone.ext_y {
            0.0
        } else {
            let ix = (cone.ext_x.min(rx) - (-cone.ext_x).max(lx)).max(0.0);
            let iy = (cone.ext_y.min(ry) - (-cone.ext_y).max(ly)).max(0.0);
            (ix * iy) / p_area
        }
    };
    if rect_rect.is_nan() {
        rect_rect = 0.0;
    }

    let mut cyl_frac = rect_rect;
    let shock_frac = if cyl_frac < 0.99 {
        let shock_r = cone.radius + (cone.shock_nose_dot - p.centroid_dot) * cone.shock_angle.tan();
        let dx = p.proj_cx - cone.cx;
        let dy = p.proj_cy - cone.cy;
        let dz = p.proj_cz - cone.cz;
        let d_sq = (dx * dx + dy * dy + dz * dz) as f64;
        area_of_intersection(shock_r, p.projected_radius, d_sq)
    } else {
        cyl_frac = 1.0;
        1.0
    };

    let free_frac = 1.0 - shock_frac;
    let cone_frac = shock_frac - cyl_frac;
    *temp_mult = free_frac * *temp_mult
        + cone_frac * cone.shock_temp_mult
        + cyl_frac * cone.occlude_temp_mult;
    *coeff_mult = free_frac * *coeff_mult
        + cone_frac * cone.shock_coeff_mult
        + cyl_frac * cone.occlude_coeff_mult;

    (1.0 - cyl_frac) + cyl_frac * cone.occlude_area_mult
}

/// Computes supersonic/hypersonic convection shock-cone occlusion (`FlightIntegrator.UpdateOcclusionConvection`).
///
/// Returns the number of active shock cones (`occludersConvectionCount`).
pub fn compute_convection_occlusion(
    params: &ConvectionOcclusionParams,
    parts: &[ConvPartBoxInput],
    outputs: &mut [ConvPartOutput],
    out_first_shock_angle: &mut f64,
) -> usize {
    let count = parts.len().min(outputs.len());
    if count == 0 {
        *out_first_shock_angle = 0.0;
        return 0;
    }

    let qx = params.qx;
    let qy = params.qy;
    let qz = params.qz;
    let qw = params.qw;
    let n = qx * 2.0;
    let n2 = qy * 2.0;
    let n3 = qz * 2.0;
    let n4 = qx * n;
    let n5 = qy * n2;
    let n6 = qz * n3;
    let n7 = qx * n2;
    let n8 = qx * n3;
    let n9 = qy * n3;
    let n10 = qw * n;
    let n11 = qw * n2;
    let n12 = qw * n3;

    let rx = [1.0 - (n5 + n6), n7 - n12, n8 + n11];
    let rz = [n8 - n11, n9 + n10, 1.0 - (n4 + n5)];

    let dx = params.dir_x as f64;
    let dy = params.dir_y as f64;
    let dz = params.dir_z as f64;

    CONV_SCRATCH.with(|cell| {
        let sc = &mut *cell.borrow_mut();
        sc.parts.clear();
        sc.order.clear();
        sc.cones.clear();

        if sc.parts.capacity() < count {
            sc.parts.reserve(count - sc.parts.capacity());
        }
        if sc.order.capacity() < count {
            sc.order.reserve(count - sc.order.capacity());
        }
        if sc.cones.capacity() < count {
            sc.cones.reserve(count - sc.cones.capacity());
        }

        for (idx, p) in parts[..count].iter().enumerate() {
            let cx = p.m00 * p.wc_x + p.m01 * p.wc_y + p.m02 * p.wc_z + p.m03;
            let cy = p.m10 * p.wc_x + p.m11 * p.wc_y + p.m12 * p.wc_z + p.m13;
            let cz = p.m20 * p.wc_x + p.m21 * p.wc_y + p.m22 * p.wc_z + p.m23;

            let centroid_dot = cx as f64 * dx + cy as f64 * dy + cz as f64 * dz;
            let proj_cx_w = (cx as f64 - centroid_dot * dx) as f32;
            let proj_cy_w = (cy as f64 - centroid_dot * dy) as f32;
            let proj_cz_w = (cz as f64 - centroid_dot * dz) as f32;

            let hx = 0.5 * p.ws_x;
            let hy = 0.5 * p.ws_y;
            let hz = 0.5 * p.ws_z;

            let e0x = p.m00 * hx;
            let e0y = p.m10 * hx;
            let e0z = p.m20 * hx;

            let e1x = p.m01 * hy;
            let e1y = p.m11 * hy;
            let e1z = p.m21 * hy;

            let e2x = p.m02 * hz;
            let e2y = p.m12 * hz;
            let e2z = p.m22 * hz;

            let max_dot = centroid_dot
                + (e0x as f64 * dx + e0y as f64 * dy + e0z as f64 * dz).abs()
                + (e1x as f64 * dx + e1y as f64 * dy + e1z as f64 * dz).abs()
                + (e2x as f64 * dx + e2y as f64 * dy + e2z as f64 * dz).abs();

            let proj_cx = rx[0] * cx + rx[1] * cy + rx[2] * cz;
            let ext_x = (rx[0] * e0x + rx[1] * e0y + rx[2] * e0z).abs()
                + (rx[0] * e1x + rx[1] * e1y + rx[2] * e1z).abs()
                + (rx[0] * e2x + rx[1] * e2y + rx[2] * e2z).abs();

            let proj_cy = rz[0] * cx + rz[1] * cy + rz[2] * cz;
            let ext_y = (rz[0] * e0x + rz[1] * e0y + rz[2] * e0z).abs()
                + (rz[0] * e1x + rz[1] * e1y + rz[2] * e1z).abs()
                + (rz[0] * e2x + rz[1] * e2y + rz[2] * e2z).abs();

            let min_x = (proj_cx - ext_x) as f64;
            let max_x = (proj_cx + ext_x) as f64;
            let min_y = (proj_cy - ext_y) as f64;
            let max_y = (proj_cy + ext_y) as f64;

            let projected_radius = (p.projected_area.max(0.0) as f64 / std::f64::consts::PI).sqrt();

            sc.parts.push(ConvProjectedPart {
                max_dot,
                centroid_dot,
                proj_cx: proj_cx_w,
                proj_cy: proj_cy_w,
                proj_cz: proj_cz_w,
                projected_radius,
                inv_fineness: p.inv_fineness as f64,
                min_x,
                max_x,
                min_y,
                max_y,
                ext_x: ext_x as f64,
                ext_y: ext_y as f64,
                neg_cx: -(proj_cx as f64),
                neg_cy: -(proj_cy as f64),
            });
            sc.order.push(idx);
        }

        let parts_ref = &sc.parts;
        sc.order
            .sort_unstable_by(|&a, &b| parts_ref[b].max_dot.total_cmp(&parts_ref[a].max_dot));

        let safe_mach = params.mach.max(1.0);
        let sqrt_mach = safe_mach.sqrt();
        let mach_angle = (1.0 / sqrt_mach).clamp(-1.0, 1.0).asin();
        let detach_angle = 0.7957 * (1.0 - 1.0 / (safe_mach * sqrt_mach));

        let first_idx = sc.order[0];
        let first_part = sc.parts[first_idx];
        let mut first_temp = 1.0_f64;
        let mut first_coeff = 1.0_f64;
        let first_cone = setup_shock_cone(
            &first_part,
            &mut first_temp,
            &mut first_coeff,
            sqrt_mach,
            mach_angle,
            detach_angle,
            params,
        );
        *out_first_shock_angle = first_cone.shock_angle;
        outputs[first_idx] = ConvPartOutput {
            area_mult: 1.0,
            temp_mult: first_temp,
            coeff_mult: first_coeff,
        };
        sc.cones.push(first_cone);

        // `while (idx-- > 0)` after `idx = count - 1` processes `sc.order[1..]`.
        for &idx in &sc.order[1..] {
            let p = sc.parts[idx];
            let mut area_mult = 1.0_f64;
            let mut temp_mult = 1.0_f64;
            let mut coeff_mult = 1.0_f64;

            for cone in &sc.cones {
                area_mult *= get_shock_stats(&p, cone, &mut temp_mult, &mut coeff_mult);
                if area_mult <= 0.001 {
                    area_mult = 0.0;
                    break;
                }
            }

            if area_mult > 0.0 {
                let new_cone = setup_shock_cone(
                    &p,
                    &mut temp_mult,
                    &mut coeff_mult,
                    sqrt_mach,
                    mach_angle,
                    detach_angle,
                    params,
                );
                sc.cones.push(new_cone);
            }

            outputs[idx] = ConvPartOutput {
                area_mult,
                temp_mult,
                coeff_mult,
            };
        }

        sc.cones.len()
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn identity_part(x: f32, y: f32, z: f32, sx: f32, sy: f32, sz: f32) -> PartBoxInput {
        PartBoxInput {
            m00: 1.0,
            m01: 0.0,
            m02: 0.0,
            m03: x,
            m10: 0.0,
            m11: 1.0,
            m12: 0.0,
            m13: y,
            m20: 0.0,
            m21: 0.0,
            m22: 1.0,
            m23: z,
            wc_x: 0.0,
            wc_y: 0.0,
            wc_z: 0.0,
            ws_x: sx,
            ws_y: sy,
            ws_z: sz,
        }
    }

    fn up_params() -> OcclusionParams {
        OcclusionParams {
            dir_x: 0.0,
            dir_y: 1.0,
            dir_z: 0.0,
            qx: 0.0,
            qy: 0.0,
            qz: 0.0,
            qw: 1.0,
        }
    }

    #[test]
    fn single_and_zero_size_parts() {
        let p = up_params();
        let parts = [identity_part(0.0, 0.0, 0.0, 0.0, 0.0, 0.0)];
        let mut out = [0.0];
        let occ = compute_cylinder_occlusion(&p, &parts, &mut out);
        assert_eq!(occ, 1);
        assert_eq!(out[0], 1.0);
    }

    #[test]
    fn coaxial_full_occlusion_and_side_by_side_no_occlusion() {
        let p = up_params();
        let stacked = [
            identity_part(0.0, 0.0, 0.0, 1.0, 1.0, 1.0),
            identity_part(0.0, 5.0, 0.0, 1.0, 1.0, 1.0),
        ];
        let mut out = [0.0; 2];
        let occ = compute_cylinder_occlusion(&p, &stacked, &mut out);
        assert_eq!(occ, 1);
        assert_eq!(out[1], 1.0);
        assert_eq!(out[0], 0.0);

        let beside = [
            identity_part(-2.0, 0.0, 0.0, 1.0, 1.0, 1.0),
            identity_part(2.0, 5.0, 0.0, 1.0, 1.0, 1.0),
        ];
        let occ2 = compute_cylinder_occlusion(&p, &beside, &mut out);
        assert_eq!(occ2, 2);
        assert_eq!(out[0], 1.0);
        assert_eq!(out[1], 1.0);
    }

    #[test]
    fn half_overlap_and_rotated_obb_match_8_corners() {
        let p = up_params();
        let half = [
            identity_part(0.5, 0.0, 0.0, 1.0, 1.0, 1.0),
            identity_part(0.0, 3.0, 0.0, 1.0, 1.0, 1.0),
        ];
        let mut out = [0.0; 2];
        let occ = compute_cylinder_occlusion(&p, &half, &mut out);
        assert_eq!(occ, 2);
        assert!((out[1] - 1.0).abs() < 1e-9);
        assert!((out[0] - 0.5).abs() < 1e-9);

        // 45 deg rotation around Y: bounding box in X/Z grows by sqrt(2)
        let c = std::f32::consts::FRAC_1_SQRT_2;
        let rot = PartBoxInput {
            m00: c,
            m01: 0.0,
            m02: c,
            m03: 0.0,
            m10: 0.0,
            m11: 1.0,
            m12: 0.0,
            m13: 2.0,
            m20: -c,
            m21: 0.0,
            m22: c,
            m23: 0.0,
            wc_x: 0.0,
            wc_y: 0.0,
            wc_z: 0.0,
            ws_x: 1.0,
            ws_y: 1.0,
            ws_z: 1.0,
        };
        let mut out_rot = [0.0; 2];
        let _ = compute_cylinder_occlusion(
            &p,
            &[identity_part(0.0, 0.0, 0.0, 2.0, 1.0, 2.0), rot],
            &mut out_rot,
        );
        // Rotated box has projected area (sqrt(2))^2 = 2.0, fully covers 2x2? No, 1x1 rotated covers 2.0 of 4.0 = 0.5!
        assert!((out_rot[1] - 1.0).abs() < 1e-6);
        assert!((out_rot[0] - 0.5).abs() < 1e-5);
    }

    fn default_conv_params(mach: f64) -> ConvectionOcclusionParams {
        ConvectionOcclusionParams {
            dir_x: 0.0,
            dir_y: 1.0,
            dir_z: 0.0,
            qx: 0.0,
            qy: 0.0,
            qz: 0.0,
            qw: 1.0,
            mach,
            detached_shock_heat_mult: 0.5,
            detached_shock_coeff_mult: 1.0,
            detached_behind_shock_heat_mult: 0.4,
            detached_behind_shock_coeff_mult: 1.0,
            detached_shock_mach_angle_mult: 0.05,
            detached_shock_start_angle: 1.539_380_400_259,
            detached_shock_end_angle: 1.130_973_355_292_33,
            oblique_shock_angle_mult: 0.8,
            oblique_shock_part_angle_mult: 0.25,
            oblique_shock_min_angle_mult: 1.05,
            oblique_shock_cone_heat_mult: 0.75,
            oblique_shock_cone_coeff_mult: 1.0,
            oblique_shock_cyl_heat_mult: 0.55,
            oblique_shock_cyl_coeff_mult: 1.0,
        }
    }

    fn conv_part(x: f32, y: f32, z: f32, size: f32, inv_fineness: f32) -> ConvPartBoxInput {
        ConvPartBoxInput {
            m00: 1.0,
            m03: x,
            m11: 1.0,
            m13: y,
            m22: 1.0,
            m23: z,
            ws_x: size,
            ws_y: size,
            ws_z: size,
            projected_area: size * size,
            inv_fineness,
            max_width_depth: size,
            ..Default::default()
        }
    }

    #[test]
    fn convection_occlusion_detached_and_oblique() {
        let p = default_conv_params(5.0);
        let parts = [
            conv_part(0.0, 0.0, 0.0, 1.0, 0.9),
            conv_part(0.0, 4.0, 0.0, 1.0, 0.9),
        ];
        let mut out = [ConvPartOutput::default(); 2];
        let mut angle = 0.0;
        let cones = compute_convection_occlusion(&p, &parts, &mut out, &mut angle);
        assert_eq!(cones, 1);
        assert!(angle > 1.0);
        assert_eq!(out[1].area_mult, 1.0);
        assert_eq!(out[0].area_mult, 0.0);

        let p_oblique = default_conv_params(8.0);
        let oblique_parts = [
            conv_part(-5.0, 0.0, 0.0, 1.0, 0.2),
            conv_part(0.0, 4.0, 0.0, 1.0, 0.2),
        ];
        let mut out2 = [ConvPartOutput::default(); 2];
        let cones2 =
            compute_convection_occlusion(&p_oblique, &oblique_parts, &mut out2, &mut angle);
        assert_eq!(cones2, 2);
        assert!(out2[0].area_mult > 0.99);
    }
}
