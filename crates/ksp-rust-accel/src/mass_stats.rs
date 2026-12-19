//! Batched `FlightIntegrator.UpdateMassStats` kernel.

pub const FLAG_HAS_RB: u8 = 1 << 0;
pub const FLAG_PACKED: u8 = 1 << 1;
pub const FLAG_HAS_SERVO_RB: u8 = 1 << 2;
pub const FLAG_FORCE_SYNC: u8 = 1 << 3;

pub const DIRTY_RB_MASS: u8 = 1 << 0;
pub const DIRTY_COM: u8 = 1 << 1;
pub const DIRTY_SERVO_MASS: u8 = 1 << 2;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MassStatsParams {
    pub cache_standard_specific_heat_capacity: f64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MassPartInput {
    pub thermal_mass_modifier: f64,
    pub skin_mass_per_area: f64,
    pub skin_thermal_mass_modifier: f64,
    pub radiative_area: f64,
    pub mass: f32,
    pub min_mass: f32,
    pub min_rb_mass: f32,
    pub prev_rb_mass: f32,
    pub com_x: f32,
    pub com_y: f32,
    pub com_z: f32,
    pub prev_com_x: f32,
    pub prev_com_y: f32,
    pub prev_com_z: f32,
    pub res_start: u32,
    pub res_count: u32,
    pub pl_child_start: u32,
    pub pl_child_count: u32,
    pub flags: u8,
    pub _pad0: u8,
    pub _pad1: u8,
    pub _pad2: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MassPartOutput {
    pub resource_thermal_mass: f64,
    pub skin_thermal_mass: f64,
    pub skin_thermal_mass_recip: f64,
    pub thermal_mass: f64,
    pub thermal_mass_reciprocal: f64,
    pub physics_mass: f64,
    pub resource_mass: f32,
    pub rb_mass: f32,
    pub dirty_flags: u8,
    pub _pad0: u8,
    pub _pad1: u8,
    pub _pad2: u8,
    pub _pad3: u32,
}

#[inline(always)]
fn math_min_f64(a: f64, b: f64) -> f64 {
    if a.is_nan() || b.is_nan() {
        f64::NAN
    } else if a < b {
        a
    } else {
        b
    }
}

#[inline(always)]
fn math_max_f64(a: f64, b: f64) -> f64 {
    if a.is_nan() || b.is_nan() {
        f64::NAN
    } else if a > b {
        a
    } else {
        b
    }
}

#[inline(always)]
fn mathf_clamp(mut v: f32, min: f32, max: f32) -> f32 {
    if v < min {
        v = min;
    } else if v > max {
        v = max;
    }
    v
}

#[inline(always)]
fn mathf_max(a: f32, b: f32) -> f32 {
    if a > b {
        a
    } else {
        b
    }
}

fn sum_physicsless_children(
    part_idx: usize,
    parts: &[MassPartInput],
    outputs: &[MassPartOutput],
    pl_children: &[u32],
    depth: usize,
    max_depth: usize,
) -> f32 {
    let eff_max_depth = max_depth.min(64);
    if depth >= eff_max_depth {
        return 0.0;
    }
    let p = &parts[part_idx];
    let start = p.pl_child_start as usize;
    let count = p.pl_child_count as usize;
    let end = start.saturating_add(count).min(pl_children.len());
    if start >= end {
        return 0.0;
    }

    let mut total: f32 = 0.0;
    for &child_u32 in &pl_children[start..end] {
        let c = child_u32 as usize;
        if c >= parts.len() {
            continue;
        }
        let sub = sum_physicsless_children(c, parts, outputs, pl_children, depth + 1, max_depth);
        total += (parts[c].mass + outputs[c].resource_mass) + sub;
    }
    total
}

pub struct ResourceArrays<'a> {
    pub amounts: &'a [f64],
    pub densities: &'a [f32],
    pub shcs: &'a [f32],
}

/// Evaluates `FlightIntegrator.UpdateMassStats` for `parts.len()` parts and returns the number
/// of dirty indices written to `out_dirty_indices`.
pub fn solve_mass_stats(
    params: &MassStatsParams,
    parts: &[MassPartInput],
    resources: ResourceArrays<'_>,
    pl_children: &[u32],
    outputs: &mut [MassPartOutput],
    out_dirty_indices: &mut [u32],
) -> usize {
    let n = parts.len().min(outputs.len());
    if n == 0 {
        return 0;
    }

    let cshc = params.cache_standard_specific_heat_capacity;
    let res_amounts = resources.amounts;
    let res_densities = resources.densities;
    let res_shcs = resources.shcs;
    let res_len = res_amounts
        .len()
        .min(res_densities.len())
        .min(res_shcs.len());

    // Pass 1: resource mass, resource thermal mass, skin & core thermal mass.
    for (p, out) in parts[..n].iter().zip(outputs[..n].iter_mut()) {
        let mut res_mass: f32 = 0.0;
        let mut res_thermal: f64 = 0.0;

        let r_start = p.res_start as usize;
        let r_count = p.res_count as usize;
        let r_end = r_start.saturating_add(r_count).min(res_len);
        if r_start < r_end {
            for r in (r_start..r_end).rev() {
                let m = (res_amounts[r] as f32) * res_densities[r];
                res_mass += m;
                res_thermal += (m * res_shcs[r]) as f64;
            }
        }

        let c = cshc * p.thermal_mass_modifier;
        let dry_tm = (p.mass as f64) * cshc * p.thermal_mass_modifier;
        let total_tm = dry_tm + res_thermal;

        let skin_a =
            0.001 * p.skin_mass_per_area * p.skin_thermal_mass_modifier * p.radiative_area * c;
        let skin_b = (p.mass as f64) * c * 0.5;
        let skin_tm = math_max_f64(0.1, math_min_f64(skin_a, skin_b));
        let skin_tm_recip = 1.0 / skin_tm;

        let core_tm = math_max_f64(total_tm - skin_tm, 0.1);
        let core_tm_recip = 1.0 / core_tm;

        out.resource_mass = res_mass;
        out.resource_thermal_mass = res_thermal;
        out.skin_thermal_mass = skin_tm;
        out.skin_thermal_mass_recip = skin_tm_recip;
        out.thermal_mass = core_tm;
        out.thermal_mass_reciprocal = core_tm_recip;
    }

    // Pass 2: physics mass, physicsless child accumulation, and PhysX dirty tracking.
    let mut dirty_count = 0usize;
    let max_dirty = out_dirty_indices.len();

    for i in 0..n {
        let p = &parts[i];
        if (p.flags & FLAG_HAS_RB) == 0 {
            outputs[i].physics_mass = 0.0;
            outputs[i].rb_mass = 0.0;
            outputs[i].dirty_flags = 0;
            continue;
        }

        let pl_mass = if p.pl_child_count == 0 {
            0.0
        } else {
            sum_physicsless_children(i, &parts[..n], &outputs[..n], pl_children, 0, n)
        };

        let raw_mass = p.mass + outputs[i].resource_mass + pl_mass;
        let clamped = mathf_clamp(raw_mass, p.min_mass, raw_mass.abs());
        let rb_m = mathf_max(p.min_rb_mass, clamped);

        outputs[i].physics_mass = clamped as f64;
        outputs[i].rb_mass = rb_m;

        let mut d: u8 = 0;
        if (p.flags & FLAG_PACKED) == 0 {
            if (p.flags & FLAG_HAS_SERVO_RB) != 0 {
                d = DIRTY_SERVO_MASS | DIRTY_COM;
            } else {
                let force = (p.flags & FLAG_FORCE_SYNC) != 0;
                if force || rb_m.to_bits() != p.prev_rb_mass.to_bits() {
                    d |= DIRTY_RB_MASS;
                }
                if force
                    || p.com_x.to_bits() != p.prev_com_x.to_bits()
                    || p.com_y.to_bits() != p.prev_com_y.to_bits()
                    || p.com_z.to_bits() != p.prev_com_z.to_bits()
                {
                    d |= DIRTY_COM;
                }
            }
        }

        outputs[i].dirty_flags = d;
        if d != 0 && dirty_count < max_dirty {
            out_dirty_indices[dirty_count] = i as u32;
            dirty_count += 1;
        }
    }

    dirty_count
}

#[cfg(test)]
mod tests {
    use super::*;

    fn default_part() -> MassPartInput {
        MassPartInput {
            thermal_mass_modifier: 1.0,
            skin_mass_per_area: 1.0,
            skin_thermal_mass_modifier: 1.0,
            radiative_area: 10.0,
            mass: 2.0,
            min_mass: 0.001,
            min_rb_mass: 0.001,
            prev_rb_mass: 0.0,
            com_x: 0.0,
            com_y: 0.0,
            com_z: 0.0,
            prev_com_x: 0.0,
            prev_com_y: 0.0,
            prev_com_z: 0.0,
            res_start: 0,
            res_count: 0,
            pl_child_start: 0,
            pl_child_count: 0,
            flags: FLAG_HAS_RB | FLAG_FORCE_SYNC,
            _pad0: 0,
            _pad1: 0,
            _pad2: 0,
        }
    }

    #[test]
    fn single_part_with_resources_reverse_order() {
        let params = MassStatsParams {
            cache_standard_specific_heat_capacity: 800.0,
        };
        let mut p = default_part();
        p.res_start = 0;
        p.res_count = 3;

        let res_amounts = [400.0, 1e-6, 500.0];
        let res_densities = [0.005f32, 0.001f32, 0.005f32];
        let res_shcs = [2000.0f32, 1000.0f32, 2000.0f32];

        let mut out = [MassPartOutput::default(); 1];
        let mut dirty = [0u32; 1];
        let dc = solve_mass_stats(
            &params,
            &[p],
            ResourceArrays {
                amounts: &res_amounts,
                densities: &res_densities,
                shcs: &res_shcs,
            },
            &[],
            &mut out,
            &mut dirty,
        );

        assert_eq!(dc, 1);
        assert_eq!(dirty[0], 0);
        assert_eq!(out[0].dirty_flags, DIRTY_RB_MASS | DIRTY_COM);

        // Reference reverse loop
        let mut exp_rm = 0.0f32;
        let mut exp_rtm = 0.0f64;
        for r in (0..3).rev() {
            let m = (res_amounts[r] as f32) * res_densities[r];
            exp_rm += m;
            exp_rtm += (m * res_shcs[r]) as f64;
        }
        assert_eq!(out[0].resource_mass.to_bits(), exp_rm.to_bits());
        assert_eq!(out[0].resource_thermal_mass.to_bits(), exp_rtm.to_bits());
    }

    #[test]
    fn clamp_when_min_mass_exceeds_abs_mass_does_not_panic() {
        let params = MassStatsParams {
            cache_standard_specific_heat_capacity: 800.0,
        };
        let mut p = default_part();
        p.mass = 0.0005;
        p.min_mass = 0.01; // min_mass > abs(mass)
        p.min_rb_mass = 0.002;

        let mut out = [MassPartOutput::default(); 1];
        let mut dirty = [0u32; 1];
        let dc = solve_mass_stats(
            &params,
            &[p],
            ResourceArrays {
                amounts: &[],
                densities: &[],
                shcs: &[],
            },
            &[],
            &mut out,
            &mut dirty,
        );

        assert_eq!(dc, 1);
        assert_eq!(out[0].physics_mass, 0.01f32 as f64);
        assert_eq!(out[0].rb_mass, 0.01f32);
    }

    #[test]
    fn physicsless_child_chain_three_levels() {
        let params = MassStatsParams {
            cache_standard_specific_heat_capacity: 800.0,
        };
        let mut p0 = default_part();
        p0.mass = 1.0;
        p0.pl_child_start = 0;
        p0.pl_child_count = 1;

        let mut p1 = default_part();
        p1.flags = 0; // physicsless
        p1.mass = 0.25;
        p1.pl_child_start = 1;
        p1.pl_child_count = 1;

        let mut p2 = default_part();
        p2.flags = 0; // physicsless
        p2.mass = 0.125;

        let pl_children = [1u32, 2u32];
        let mut out = [MassPartOutput::default(); 3];
        let mut dirty = [0u32; 3];
        let dc = solve_mass_stats(
            &params,
            &[p0, p1, p2],
            ResourceArrays {
                amounts: &[],
                densities: &[],
                shcs: &[],
            },
            &pl_children,
            &mut out,
            &mut dirty,
        );

        assert_eq!(dc, 1);
        assert_eq!(dirty[0], 0);
        assert!((out[0].physics_mass - 1.375).abs() < 1e-12);
        assert_eq!(out[1].physics_mass, 0.0);
        assert_eq!(out[2].physics_mass, 0.0);
    }

    #[test]
    fn packed_servo_and_unchanged_dirty_tracking() {
        let params = MassStatsParams {
            cache_standard_specific_heat_capacity: 800.0,
        };
        let mut unchanged = default_part();
        unchanged.flags = FLAG_HAS_RB;
        unchanged.mass = 2.0;
        unchanged.prev_rb_mass = 2.0;

        let mut packed = default_part();
        packed.flags = FLAG_HAS_RB | FLAG_PACKED | FLAG_FORCE_SYNC;

        let mut servo = default_part();
        servo.flags = FLAG_HAS_RB | FLAG_HAS_SERVO_RB;
        servo.mass = 2.0;
        servo.prev_rb_mass = 2.0;

        let mut com_changed = default_part();
        com_changed.flags = FLAG_HAS_RB;
        com_changed.mass = 2.0;
        com_changed.prev_rb_mass = 2.0;
        com_changed.com_y = 0.5;

        let mut out = [MassPartOutput::default(); 4];
        let mut dirty = [0u32; 4];
        let dc = solve_mass_stats(
            &params,
            &[unchanged, packed, servo, com_changed],
            ResourceArrays {
                amounts: &[],
                densities: &[],
                shcs: &[],
            },
            &[],
            &mut out,
            &mut dirty,
        );

        assert_eq!(dc, 2);
        assert_eq!(&dirty[..2], &[2, 3]);
        assert_eq!(out[0].dirty_flags, 0);
        assert_eq!(out[1].dirty_flags, 0);
        assert_eq!(out[2].dirty_flags, DIRTY_SERVO_MASS | DIRTY_COM);
        assert_eq!(out[3].dirty_flags, DIRTY_COM);
    }

    #[test]
    fn nan_safety_in_skin_thermal_mass() {
        let params = MassStatsParams {
            cache_standard_specific_heat_capacity: 800.0,
        };
        let mut p = default_part();
        p.radiative_area = f64::NAN;
        let mut out = [MassPartOutput::default(); 1];
        let mut dirty = [0u32; 1];
        let _ = solve_mass_stats(
            &params,
            &[p],
            ResourceArrays {
                amounts: &[],
                densities: &[],
                shcs: &[],
            },
            &[],
            &mut out,
            &mut dirty,
        );
        assert!(out[0].skin_thermal_mass.is_nan());
    }
}
