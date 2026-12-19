//! Batched altitude + atmospheric/ocean static pressure evaluation (`DragCubeSetupAndPartAeroStats`).

use std::sync::{Arc, Mutex};

use crate::dragcube::{eval_surface_drag_cached, DragInput, HermiteCurve, Keyframe};
use crate::pool::parallel_chunks;

#[derive(Clone, Copy)]
struct SyncMutPtr<T>(*mut T);

impl<T> SyncMutPtr<T> {
    /// # Safety
    /// Caller guarantees `[start, end)` is disjoint across concurrent tasks and within bounds.
    #[inline]
    unsafe fn slice_mut(self, start: usize, end: usize) -> &'static mut [T] {
        std::slice::from_raw_parts_mut(self.0.add(start), end - start)
    }
}

// SAFETY: Callers guarantee disjoint index ranges `[start, end)` per worker task.
unsafe impl<T> Send for SyncMutPtr<T> {}
// SAFETY: Callers guarantee disjoint index ranges `[start, end)` per worker task.
unsafe impl<T> Sync for SyncMutPtr<T> {}

static PRESSURE_CURVES: Mutex<Vec<Arc<HermiteCurve>>> = Mutex::new(Vec::new());

/// Registers a pressure `FloatCurve` and returns its 1-based handle (0 on failure).
pub fn register_pressure_curve(keys: &[Keyframe]) -> Option<u32> {
    let curve = Arc::new(HermiteCurve::from_keyframes(keys));
    let mut guard = PRESSURE_CURVES.lock().ok()?;
    guard.push(curve);
    Some(guard.len() as u32)
}

#[inline]
fn get_pressure_curve(curve_id: u32) -> Option<Arc<HermiteCurve>> {
    if curve_id == 0 {
        return None;
    }
    let guard = PRESSURE_CURVES.lock().ok()?;
    guard.get((curve_id - 1) as usize).cloned()
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct AeroStatsParams {
    pub body_pos_x: f64,
    pub body_pos_y: f64,
    pub body_pos_z: f64,
    pub body_radius: f64,
    pub atmosphere_depth: f64,
    pub pressure_sea_level: f64,
    pub temp_lapse_rate: f64,
    pub temp_sea_level: f64,
    pub gas_mass_lapse_rate: f64,
    pub ocean_density: f64,
    pub grav_mag: f64,
    pub curve_id: u32,
    pub atmosphere: u8,
    pub use_pressure_curve: u8,
    pub pressure_curve_normalized: u8,
    pub ocean: u8,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct PartPosInput {
    pub x: f32,
    pub y: f32,
    pub z: f32,
}

/// Computes `part.staticPressureAtm` for all `positions` in one batched pass.
pub fn compute_aero_stats_batch(
    params: &AeroStatsParams,
    positions: &[PartPosInput],
    out_static_pressure_atm: &mut [f64],
) {
    let count = positions.len().min(out_static_pressure_atm.len());
    if count == 0 {
        return;
    }

    let curve = if params.atmosphere != 0 && params.use_pressure_curve != 0 {
        get_pressure_curve(params.curve_id)
    } else {
        None
    };

    let has_atmo = params.atmosphere != 0;
    let use_curve = params.use_pressure_curve != 0;
    let norm_curve = params.pressure_curve_normalized != 0;
    let has_ocean = params.ocean != 0;
    let sea_level_f32 = params.pressure_sea_level as f32;
    const KPA_TO_ATM: f64 = 0.00986923266716013;

    let mut compute_range = |start: usize, end: usize| {
        for i in start..end {
            let p = positions[i];
            let dx = p.x as f64 - params.body_pos_x;
            let dy = p.y as f64 - params.body_pos_y;
            let dz = p.z as f64 - params.body_pos_z;
            let alt = (dx * dx + dy * dy + dz * dz).sqrt() - params.body_radius;

            let mut p_kpa = if !has_atmo || params.atmosphere_depth <= 0.0 || alt >= params.atmosphere_depth {
                0.0
            } else if use_curve {
                if let Some(ref c) = curve {
                    if norm_curve {
                        let t = c.evaluate((alt / params.atmosphere_depth) as f32);
                        (sea_level_f32 * t.clamp(0.0, 1.0)) as f64
                    } else {
                        c.evaluate(alt as f32) as f64
                    }
                } else {
                    0.0
                }
            } else if params.temp_sea_level > 0.0 {
                params.pressure_sea_level
                    * (1.0 - params.temp_lapse_rate * alt / params.temp_sea_level)
                        .max(0.0)
                        .powf(params.gas_mass_lapse_rate)
            } else {
                0.0
            };

            if has_ocean && alt < 0.0 {
                p_kpa += params.grav_mag * (-alt) * params.ocean_density;
            }

            out_static_pressure_atm[i] = p_kpa * KPA_TO_ATM;
        }
    };

    if count < 256 {
        compute_range(0, count);
    } else {
        let out_ptr = SyncMutPtr(out_static_pressure_atm.as_mut_ptr());
        parallel_chunks(count, 64, |start, end| {
            // SAFETY: `[start, end)` is disjoint across workers and `< count <= out.len()`.
            let dst = unsafe { out_ptr.slice_mut(start, end) };
            for (local_i, i) in (start..end).enumerate() {
                let p = positions[i];
                let dx = p.x as f64 - params.body_pos_x;
                let dy = p.y as f64 - params.body_pos_y;
                let dz = p.z as f64 - params.body_pos_z;
                let alt = (dx * dx + dy * dy + dz * dz).sqrt() - params.body_radius;

                let mut p_kpa = if !has_atmo || params.atmosphere_depth <= 0.0 || alt >= params.atmosphere_depth {
                    0.0
                } else if use_curve {
                    if let Some(ref c) = curve {
                        if norm_curve {
                            let t = c.evaluate((alt / params.atmosphere_depth) as f32);
                            (sea_level_f32 * t.clamp(0.0, 1.0)) as f64
                        } else {
                            c.evaluate(alt as f32) as f64
                        }
                    } else {
                        0.0
                    }
                } else if params.temp_sea_level > 0.0 {
                    params.pressure_sea_level
                        * (1.0 - params.temp_lapse_rate * alt / params.temp_sea_level)
                            .max(0.0)
                            .powf(params.gas_mass_lapse_rate)
                } else {
                    0.0
                };

                if has_ocean && alt < 0.0 {
                    p_kpa += params.grav_mag * (-alt) * params.ocean_density;
                }

                dst[local_i] = p_kpa * KPA_TO_ATM;
            }
        });
    }
}

pub const AERO_IN_CUBES_NONE: u32 = 1 << 0;
pub const AERO_IN_ROTATE_DRAG_VEC: u32 = 1 << 1;
pub const AERO_IN_SHIELDED: u32 = 1 << 2;
pub const AERO_IN_HAS_RB: u32 = 1 << 3;
pub const AERO_IN_ANG_DRAG_BY_FI: u32 = 1 << 4;
pub const AERO_IN_SAME_RB_AS_ACTIVE: u32 = 1 << 5;
pub const AERO_IN_HAS_LIFT_MODULE: u32 = 1 << 6;
pub const AERO_IN_SKIP_BODY_LIFT: u32 = 1 << 7;

pub const AERO_OUT_UPDATED_CUBE_DATA: u32 = 1 << 0;
pub const AERO_OUT_APPLY_DRAG: u32 = 1 << 1;
pub const AERO_OUT_APPLY_LIFT: u32 = 1 << 2;
pub const AERO_OUT_NEED_SET_DRAG_FALLBACK: u32 = 1 << 3;
pub const AERO_OUT_NEED_CALC_DRAG_FALLBACK: u32 = 1 << 4;
pub const AERO_OUT_WRITE_ANG_DRAG: u32 = 1 << 5;
pub const AERO_OUT_SUBMERGED: u32 = 1 << 6;
pub const AERO_OUT_WRITE_BODY_LIFT: u32 = 1 << 7;

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct AeroIntegrateParams {
    pub frame_vel_x: f64,
    pub frame_vel_y: f64,
    pub frame_vel_z: f64,
    pub buoyancy_water_ang_drag: f64,
    pub pseudo_re_drag_mult: f64,
    pub ocean_base_kpa: f64,
    pub mach: f32,
    pub drag_mult: f32,
    pub drag_cube_mult: f32,
    pub ang_drag_mult: f32,
    pub body_lift_mult: f32,
    pub body_lift_mach_val: f32,
    pub body_ocean: u8,
    pub use_spherical: u8,
    pub apply_drag: u8,
    pub apply_drag_non_phys: u8,
    pub _pad: [u8; 4],
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct AeroIntegratePartInput {
    pub atm_density: f64,
    pub static_pressure_atm: f64,
    pub submerged_portion: f64,
    pub submerged_lift_scalar: f64,
    pub rb_vel_x: f32,
    pub rb_vel_y: f32,
    pub rb_vel_z: f32,
    pub part_rot_x: f32,
    pub part_rot_y: f32,
    pub part_rot_z: f32,
    pub part_rot_w: f32,
    pub drag_rot_x: f32,
    pub drag_rot_y: f32,
    pub drag_rot_z: f32,
    pub drag_rot_w: f32,
    pub area_occluded: [f32; 6],
    pub weighted_drag: [f32; 6],
    pub weighted_depth: [f32; 6],
    pub prev_exposed_area: f32,
    pub max_drag: f32,
    pub angular_drag: f32,
    pub water_angular_drag_mult: f32,
    pub body_lift_mult: f32,
    pub curve_set_id: u32,
    pub drag_model: u32,
    pub flags: u32,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct AeroIntegratePartOutput {
    pub exposed_area: f64,
    pub aerodynamic_area: f64,
    pub dynamic_pressure_kpa: f64,
    pub submerged_dynamic_pressure_kpa: f64,
    pub drag_vec_x: f32,
    pub drag_vec_y: f32,
    pub drag_vec_z: f32,
    pub drag_vec_sqr_mag: f32,
    pub drag_vec_mag: f32,
    pub drag_vec_dir_x: f32,
    pub drag_vec_dir_y: f32,
    pub drag_vec_dir_z: f32,
    pub drag_vec_dir_local_x: f32,
    pub drag_vec_dir_local_y: f32,
    pub drag_vec_dir_local_z: f32,
    pub drag_scalar: f32,
    pub body_lift_scalar: f32,
    pub final_ang_drag: f32,
    pub cube_drag_vec_x: f32,
    pub cube_drag_vec_y: f32,
    pub cube_drag_vec_z: f32,
    pub cube_lift_x: f32,
    pub cube_lift_y: f32,
    pub cube_lift_z: f32,
    pub cube_area: f32,
    pub cube_area_drag: f32,
    pub cube_depth: f32,
    pub cube_cross_sectional_area: f32,
    pub cube_exposed_area: f32,
    pub cube_drag_coeff: f32,
    pub cube_taper_dot: f32,
    pub out_flags: u32,
}

#[inline(always)]
fn quat_mul_vec_f32(q: [f32; 4], v: [f32; 3]) -> [f32; 3] {
    let x = q[0] * 2.0;
    let y = q[1] * 2.0;
    let z = q[2] * 2.0;
    let xx = q[0] * x;
    let yy = q[1] * y;
    let zz = q[2] * z;
    let xy = q[0] * y;
    let xz = q[0] * z;
    let yz = q[1] * z;
    let wx = q[3] * x;
    let wy = q[3] * y;
    let wz = q[3] * z;
    [
        (1.0 - (yy + zz)) * v[0] + (xy - wz) * v[1] + (xz + wy) * v[2],
        (xy + wz) * v[0] + (1.0 - (xx + zz)) * v[1] + (yz - wx) * v[2],
        (xz - wy) * v[0] + (yz + wx) * v[1] + (1.0 - (xx + yy)) * v[2],
    ]
}

#[inline(always)]
fn quat_inv_mul_vec_f32(q: [f32; 4], v: [f32; 3]) -> [f32; 3] {
    quat_mul_vec_f32([-q[0], -q[1], -q[2], q[3]], v)
}

/// Computes `FlightIntegrator.UpdateAerodynamics` + `DragCubeList.SetDrag` + `AddSurfaceDragDirection`
/// for all active parts in one batched FFI call (multi-core for large vessels).
pub fn integrate_aero_batch(
    params: &AeroIntegrateParams,
    parts: &[AeroIntegratePartInput],
    out: &mut [AeroIntegratePartOutput],
) {
    let count = parts.len().min(out.len());
    if count == 0 {
        return;
    }

    if count < 128 {
        integrate_aero_slice(params, &parts[..count], &mut out[..count]);
        return;
    }

    let out_ptr = SyncMutPtr(out.as_mut_ptr());
    parallel_chunks(count, 32, |start, end| {
        // SAFETY: Each worker receives a disjoint range `[start, end)` within `[0, count)`.
        let dst = unsafe { out_ptr.slice_mut(start, end) };
        integrate_aero_slice(params, &parts[start..end], dst);
    });
}

fn integrate_aero_slice(
    params: &AeroIntegrateParams,
    parts: &[AeroIntegratePartInput],
    out: &mut [AeroIntegratePartOutput],
) {
    const KPA_TO_ATM: f64 = 0.00986923266716013;
    for i in 0..parts.len() {
        let p = &parts[i];
        let o = &mut out[i];
        *o = AeroIntegratePartOutput::default();

        let cubes_none = (p.flags & AERO_IN_CUBES_NONE) != 0;
        let write_ang_drag =
            (p.flags & AERO_IN_HAS_RB) != 0 && (p.flags & AERO_IN_ANG_DRAG_BY_FI) != 0;
        if write_ang_drag {
            o.out_flags |= AERO_OUT_WRITE_ANG_DRAG;
        }

        o.exposed_area = if !cubes_none {
            p.prev_exposed_area as f64
        } else {
            p.max_drag as f64
        };

        let dvx = (p.rb_vel_x as f64 + params.frame_vel_x) as f32;
        let dvy = (p.rb_vel_y as f64 + params.frame_vel_y) as f32;
        let dvz = (p.rb_vel_z as f64 + params.frame_vel_z) as f32;
        o.drag_vec_x = dvx;
        o.drag_vec_y = dvy;
        o.drag_vec_z = dvz;

        let sqr_mag = dvx * dvx + dvy * dvy + dvz * dvz;
        o.drag_vec_sqr_mag = sqr_mag;

        let has_vel = sqr_mag > 0.0 && sqr_mag.is_finite();
        if has_vel {
            let mag = (sqr_mag as f64).sqrt() as f32;
            o.drag_vec_mag = mag;
            let dir = [dvx / mag, dvy / mag, dvz / mag];
            o.drag_vec_dir_x = dir[0];
            o.drag_vec_dir_y = dir[1];
            o.drag_vec_dir_z = dir[2];
            let pos_local = quat_inv_mul_vec_f32(
                [p.part_rot_x, p.part_rot_y, p.part_rot_z, p.part_rot_w],
                dir,
            );
            o.drag_vec_dir_local_x = -pos_local[0];
            o.drag_vec_dir_local_y = -pos_local[1];
            o.drag_vec_dir_local_z = -pos_local[2];
        }

        if (p.flags & AERO_IN_SHIELDED) != 0 || (p.atm_density <= 0.0 && p.submerged_portion <= 0.0)
        {
            continue;
        }

        let mut area_drag = 0.0_f32;
        if !cubes_none {
            let mut set_dir = [
                -o.drag_vec_dir_local_x,
                -o.drag_vec_dir_local_y,
                -o.drag_vec_dir_local_z,
            ];
            if (p.flags & AERO_IN_ROTATE_DRAG_VEC) != 0 {
                set_dir = quat_mul_vec_f32(
                    [p.drag_rot_x, p.drag_rot_y, p.drag_rot_z, p.drag_rot_w],
                    set_dir,
                );
            }
            let drag_in = DragInput {
                dir_x: set_dir[0],
                dir_y: set_dir[1],
                dir_z: set_dir[2],
                mach: params.mach,
                area_occluded: p.area_occluded,
                weighted_drag: p.weighted_drag,
                weighted_depth: p.weighted_depth,
            };
            if let Some(cube) = eval_surface_drag_cached(p.curve_set_id, &drag_in) {
                o.cube_drag_vec_x = set_dir[0];
                o.cube_drag_vec_y = set_dir[1];
                o.cube_drag_vec_z = set_dir[2];
                o.cube_lift_x = cube.lift_x;
                o.cube_lift_y = cube.lift_y;
                o.cube_lift_z = cube.lift_z;
                o.cube_area = cube.area;
                o.cube_area_drag = cube.area_drag;
                o.cube_depth = cube.depth;
                o.cube_cross_sectional_area = cube.cross_sectional_area;
                o.cube_exposed_area = cube.exposed_area;
                o.cube_drag_coeff = cube.drag_coeff;
                o.cube_taper_dot = cube.taper_dot;
                o.aerodynamic_area = cube.area as f64;
                area_drag = cube.area_drag;
                o.out_flags |= AERO_OUT_UPDATED_CUBE_DATA;
            } else {
                o.out_flags |= AERO_OUT_NEED_SET_DRAG_FALLBACK;
            }
        } else {
            o.aerodynamic_area = p.max_drag as f64;
        }

        let same_rb = (p.flags & AERO_IN_SAME_RB_AS_ACTIVE) != 0;
        if !(params.apply_drag != 0 && has_vel) || (!same_rb && params.apply_drag_non_phys == 0) {
            continue;
        }

        let mut dry_frac = 1.0_f64;
        let mut submerged = false;
        let mut ang_q;
        if params.body_ocean != 0 && p.submerged_portion > 0.0 {
            submerged = true;
            o.out_flags |= AERO_OUT_SUBMERGED;
            let sub_base = params.ocean_base_kpa;
            if p.submerged_portion >= 1.0 {
                dry_frac = 0.0;
                o.submerged_dynamic_pressure_kpa = sub_base;
                ang_q =
                    sub_base * params.buoyancy_water_ang_drag * (p.water_angular_drag_mult as f64);
            } else {
                dry_frac = 1.0 - p.submerged_portion;
                o.dynamic_pressure_kpa = p.atm_density;
                o.submerged_dynamic_pressure_kpa = sub_base;
                ang_q = p.static_pressure_atm * dry_frac
                    + p.submerged_portion
                        * sub_base
                        * params.buoyancy_water_ang_drag
                        * (p.water_angular_drag_mult as f64);
            }
        } else {
            o.dynamic_pressure_kpa = p.atm_density;
            ang_q = p.static_pressure_atm;
        }

        let q_factor = 0.0005 * (sqr_mag as f64);
        o.dynamic_pressure_kpa *= q_factor;
        o.submerged_dynamic_pressure_kpa *= q_factor;

        if write_ang_drag {
            if submerged {
                ang_q += o.dynamic_pressure_kpa * KPA_TO_ATM * dry_frac;
                ang_q += o.submerged_dynamic_pressure_kpa
                    * KPA_TO_ATM
                    * params.buoyancy_water_ang_drag
                    * (p.water_angular_drag_mult as f64)
                    * p.submerged_portion;
            } else {
                ang_q += o.dynamic_pressure_kpa * KPA_TO_ATM;
            }
            if ang_q <= 0.0 {
                ang_q = 0.0;
            }
            o.final_ang_drag = p.angular_drag * (ang_q as f32) * params.ang_drag_mult;
        }

        let is_cube_drag =
            p.drag_model == 4 || (p.drag_model == 0 && params.use_spherical == 0 && !cubes_none);
        if is_cube_drag {
            if (o.out_flags & AERO_OUT_NEED_SET_DRAG_FALLBACK) != 0 {
                o.out_flags |= AERO_OUT_NEED_CALC_DRAG_FALLBACK;
            } else {
                let drag_val =
                    ((area_drag * params.drag_cube_mult) as f64) * params.pseudo_re_drag_mult;
                if !drag_val.is_nan() && drag_val != 0.0 {
                    o.drag_scalar =
                        ((o.dynamic_pressure_kpa * drag_val * dry_frac) as f32) * params.drag_mult;
                    o.out_flags |= AERO_OUT_APPLY_DRAG;
                }
            }
        } else {
            o.out_flags |= AERO_OUT_NEED_CALC_DRAG_FALLBACK;
        }

        if (p.flags & AERO_IN_HAS_LIFT_MODULE) == 0 && (p.flags & AERO_IN_SKIP_BODY_LIFT) == 0 {
            let lift_q = if submerged {
                o.dynamic_pressure_kpa * dry_frac
                    + o.submerged_dynamic_pressure_kpa
                        * p.submerged_lift_scalar
                        * p.submerged_portion
            } else {
                o.dynamic_pressure_kpa
            };
            o.body_lift_scalar = (lift_q as f32)
                * p.body_lift_mult
                * params.body_lift_mult
                * params.body_lift_mach_val;
            o.out_flags |= AERO_OUT_WRITE_BODY_LIFT;
            if o.body_lift_scalar != 0.0
                && !cubes_none
                && (o.cube_lift_x != 0.0 || o.cube_lift_y != 0.0 || o.cube_lift_z != 0.0)
                && o.cube_lift_x.is_finite()
                && o.cube_lift_y.is_finite()
                && o.cube_lift_z.is_finite()
            {
                o.out_flags |= AERO_OUT_APPLY_LIFT;
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn vacuum_curve_lapse_and_ocean_pressure() {
        let keys = [
            Keyframe {
                time: 0.0,
                value: 1.0,
                in_tangent: 0.0,
                out_tangent: -1.0,
            },
            Keyframe {
                time: 1.0,
                value: 0.0,
                in_tangent: -1.0,
                out_tangent: 0.0,
            },
        ];
        let cid = register_pressure_curve(&keys).unwrap();
        let params = AeroStatsParams {
            body_pos_x: 0.0,
            body_pos_y: -600_000.0,
            body_pos_z: 0.0,
            body_radius: 600_000.0,
            atmosphere_depth: 70_000.0,
            pressure_sea_level: 101.325,
            temp_lapse_rate: 0.0,
            temp_sea_level: 288.15,
            gas_mass_lapse_rate: 5.255,
            ocean_density: 1.0,
            grav_mag: 9.81,
            curve_id: cid,
            atmosphere: 1,
            use_pressure_curve: 1,
            pressure_curve_normalized: 1,
            ocean: 1,
        };

        let pos = [
            PartPosInput {
                x: 0.0,
                y: 0.0,
                z: 0.0,
            }, // alt = 0 -> 1 atm
            PartPosInput {
                x: 0.0,
                y: 80_000.0,
                z: 0.0,
            }, // vacuum -> 0 atm
            PartPosInput {
                x: 0.0,
                y: -10.0,
                z: 0.0,
            }, // underwater -> > 1 atm
        ];
        let mut out = [0.0; 3];
        compute_aero_stats_batch(&params, &pos, &mut out);
        assert!((out[0] - 1.0).abs() < 1e-4);
        assert_eq!(out[1], 0.0);
        assert!(out[2] > 1.9);
    }

    #[test]
    fn aero_integrate_batch_dry_vacuum_and_submerged() {
        use crate::dragcube::{register_curve_set, DragCurveSet};
        let flat_one = HermiteCurve::from_keyframes(&[Keyframe {
            time: 0.0,
            value: 1.0,
            in_tangent: 0.0,
            out_tangent: 0.0,
        }]);
        let set_id = register_curve_set(DragCurveSet {
            drag_curve_tail: flat_one.clone(),
            drag_curve_surface: flat_one.clone(),
            drag_curve_tip: flat_one.clone(),
            drag_curve_surface_mult: flat_one.clone(),
            drag_curve_cd: flat_one.clone(),
            drag_curve_cd_power: flat_one.clone(),
            drag_curve_mult: flat_one.clone(),
            body_lift_curve: flat_one,
        })
        .unwrap();

        let params = AeroIntegrateParams {
            mach: 0.5,
            drag_mult: 1.0,
            drag_cube_mult: 1.0,
            ang_drag_mult: 1.0,
            body_lift_mult: 1.0,
            body_lift_mach_val: 1.0,
            pseudo_re_drag_mult: 1.0,
            ocean_base_kpa: 1000.0,
            buoyancy_water_ang_drag: 1.0,
            body_ocean: 1,
            apply_drag: 1,
            apply_drag_non_phys: 1,
            ..Default::default()
        };

        let dry = AeroIntegratePartInput {
            atm_density: 1.225,
            static_pressure_atm: 1.0,
            rb_vel_z: 100.0,
            part_rot_w: 1.0,
            drag_rot_w: 1.0,
            area_occluded: [1.0; 6],
            weighted_drag: [0.5; 6],
            weighted_depth: [1.0; 6],
            prev_exposed_area: 2.0,
            angular_drag: 2.0,
            water_angular_drag_mult: 1.0,
            body_lift_mult: 1.0,
            curve_set_id: set_id,
            flags: AERO_IN_HAS_RB | AERO_IN_ANG_DRAG_BY_FI | AERO_IN_SAME_RB_AS_ACTIVE,
            ..Default::default()
        };
        let mut vac = dry;
        vac.atm_density = 0.0;
        let mut sub = dry;
        sub.submerged_portion = 0.5;

        let mut out = [AeroIntegratePartOutput::default(); 3];
        integrate_aero_batch(&params, &[dry, vac, sub], &mut out);

        assert_ne!(out[0].out_flags & AERO_OUT_UPDATED_CUBE_DATA, 0);
        assert_ne!(out[0].out_flags & AERO_OUT_APPLY_DRAG, 0);
        assert!((out[0].dynamic_pressure_kpa - 6.125).abs() < 1e-6);
        assert_eq!(out[1].out_flags & AERO_OUT_APPLY_DRAG, 0);
        assert_ne!(out[2].out_flags & AERO_OUT_SUBMERGED, 0);
    }
}
