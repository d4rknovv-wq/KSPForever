//! Batched / single-call `Orbit.UpdateFromUT` solver matching KSP IL verbatim.

use std::f64::consts::{PI, TAU};

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct OrbitInput {
    pub ut: f64,
    pub epoch: f64,
    pub obt_at_epoch: f64,
    pub period: f64,
    pub mean_motion: f64,
    pub eccentricity: f64,
    pub semi_major_axis: f64,
    pub grav_parameter: f64,
    pub body_radius: f64,
    pub initial_rotation: f64,
    pub rot_period_recip: f64,
    pub direct_rot_angle: f64,
    pub frame_xx: f64,
    pub frame_xy: f64,
    pub frame_xz: f64,
    pub frame_yx: f64,
    pub frame_yy: f64,
    pub frame_yz: f64,
    pub zup_xx: f64,
    pub zup_xy: f64,
    pub zup_xz: f64,
    pub zup_yx: f64,
    pub zup_yy: f64,
    pub zup_yz: f64,
    pub zup_zx: f64,
    pub zup_zy: f64,
    pub zup_zz: f64,
    pub inverse_rotation: u8,
    pub _pad: [u8; 7],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct OrbitOutput {
    pub obt: f64,
    pub mean_anomaly: f64,
    pub eccentric_anomaly: f64,
    pub true_anomaly: f64,
    pub pos_x: f64,
    pub pos_y: f64,
    pub pos_z: f64,
    pub vel_x: f64,
    pub vel_y: f64,
    pub vel_z: f64,
    pub radius: f64,
    pub orbital_speed: f64,
    pub orbital_energy: f64,
    pub altitude: f64,
    pub orbit_percent: f64,
    pub time_to_pe: f64,
    pub time_to_ap: f64,
}

#[inline(always)]
fn math_sign(v: f64) -> f64 {
    if v > 0.0 {
        1.0
    } else if v < 0.0 {
        -1.0
    } else {
        0.0
    }
}

#[inline]
fn get_obt_at_ut(inp: &OrbitInput) -> f64 {
    if inp.eccentricity < 1.0 && inp.period > 0.0 {
        let mut obt = (inp.ut - inp.epoch + inp.obt_at_epoch).rem_euclid(inp.period);
        if obt > inp.period * 0.5 {
            obt -= inp.period;
        }
        obt
    } else if inp.ut.is_infinite() {
        inp.ut
    } else {
        inp.obt_at_epoch + (inp.ut - inp.epoch)
    }
}

#[inline]
fn solve_eccentric_anomaly_std(m: f64, ecc: f64, max_err: f64) -> f64 {
    let mut delta = 1.0_f64;
    let mut e = m + ecc * m.sin() + 0.5 * ecc * ecc * (2.0 * m).sin();
    let mut iter = 0u32;
    while delta.abs() > max_err && iter < 256 {
        let fm = e - ecc * e.sin();
        delta = (m - fm) / (1.0 - ecc * e.cos());
        e += delta;
        iter += 1;
    }
    e
}

#[inline]
fn solve_eccentric_anomaly_extreme_ecc(m: f64, ecc: f64, max_iterations: i32) -> f64 {
    let mut e = m + 0.85 * ecc * math_sign(m.sin());
    for _ in 0..max_iterations {
        let es = ecc * e.sin();
        let ec = ecc * e.cos();
        let f = e - es - m;
        let fp = 1.0 - ec;
        let fpp = es;
        let disc = (16.0 * fp * fp - 20.0 * f * fpp).abs().sqrt();
        let denom = fp + math_sign(fp) * disc;
        if f.abs() <= 1e-15 || denom == 0.0 {
            break;
        }
        e += -5.0 * f / denom;
    }
    e
}

#[inline]
fn solve_eccentric_anomaly_hyp(m: f64, ecc: f64, max_err: f64) -> f64 {
    if m.is_infinite() {
        return m;
    }
    let mut delta = 1.0_f64;
    let y = 2.0 * m / ecc;
    let mut h = ((y * y + 1.0).sqrt() + y).ln();
    let mut iter = 0u32;
    while delta.abs() > max_err && iter < 256 {
        let denom = ecc * h.cosh() - 1.0;
        if denom.abs() < 1e-15 {
            break;
        }
        delta = (ecc * h.sinh() - h - m) / denom;
        h -= delta;
        iter += 1;
    }
    h
}

#[inline]
fn solve_eccentric_anomaly(m: f64, ecc: f64) -> f64 {
    if ecc >= 1.0 {
        solve_eccentric_anomaly_hyp(m, ecc, 1e-7)
    } else if ecc >= 0.8 {
        solve_eccentric_anomaly_extreme_ecc(m, ecc, 8)
    } else {
        solve_eccentric_anomaly_std(m, ecc, 1e-7)
    }
}

#[inline]
fn get_true_anomaly(e: f64, ecc: f64) -> f64 {
    if ecc < 1.0 {
        let half = e / 2.0;
        let c = half.cos();
        let s = half.sin();
        2.0 * ((1.0 + ecc).sqrt() * s).atan2((1.0 - ecc).sqrt() * c)
    } else if e == f64::INFINITY {
        (-1.0 / ecc).acos()
    } else if e == f64::NEG_INFINITY {
        -((-1.0 / ecc).acos())
    } else {
        let half = e / 2.0;
        let sh = half.sinh();
        let ch = half.cosh();
        2.0 * ((ecc + 1.0).sqrt() * sh).atan2((ecc - 1.0).sqrt() * ch)
    }
}

#[inline]
fn zup_at_t(inp: &OrbitInput) -> [[f64; 3]; 3] {
    if inp.inverse_rotation == 0 {
        return [
            [inp.zup_xx, inp.zup_xy, inp.zup_xz],
            [inp.zup_yx, inp.zup_yy, inp.zup_yz],
            [inp.zup_zx, inp.zup_zy, inp.zup_zz],
        ];
    }

    let angle = (inp.initial_rotation + 360.0 * inp.rot_period_recip * inp.ut) % 360.0;
    let rot_deg = (angle - inp.direct_rot_angle) % 360.0;

    let rot = (rot_deg + 90.0) * PI / 180.0;
    let cos_rot = rot.cos();
    let sin_rot = rot.sin();

    // Exact simplification for constant ra = -90°, dec = 0°
    let x = [sin_rot, -cos_rot, 0.0];
    let y = [cos_rot, sin_rot, 0.0];
    let z = [0.0, 0.0, 1.0];
    [x, y, z]
}

#[inline(always)]
fn dot3(a: [f64; 3], b: [f64; 3]) -> f64 {
    a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
}

/// Evaluates `Orbit.UpdateFromUT(UT)` matching KSP IL verbatim.
pub fn solve_orbit_update_from_ut(inp: &OrbitInput) -> OrbitOutput {
    let obt = get_obt_at_ut(inp);
    let mean_anomaly = obt * inp.mean_motion;
    let eccentric_anomaly = solve_eccentric_anomaly(mean_anomaly, inp.eccentricity);
    let true_anomaly = get_true_anomaly(eccentric_anomaly, inp.eccentricity);

    let c_ta = true_anomaly.cos();
    let s_ta = true_anomaly.sin();
    let p = inp.semi_major_axis * (1.0 - inp.eccentricity * inp.eccentricity);
    let v_scale = (inp.grav_parameter / p).sqrt();
    let vx_orb = -s_ta * v_scale;
    let vy_orb = (c_ta + inp.eccentricity) * v_scale;

    let radius = p / (1.0 + inp.eccentricity * c_ta);
    let px_orb = c_ta * radius;
    let py_orb = s_ta * radius;

    let fx = [inp.frame_xx, inp.frame_xy, inp.frame_xz];
    let fy = [inp.frame_yx, inp.frame_yy, inp.frame_yz];

    let world_pos = [
        fx[0] * px_orb + fy[0] * py_orb,
        fx[1] * px_orb + fy[1] * py_orb,
        fx[2] * px_orb + fy[2] * py_orb,
    ];
    let world_vel = [
        fx[0] * vx_orb + fy[0] * vy_orb,
        fx[1] * vx_orb + fy[1] * vy_orb,
        fx[2] * vx_orb + fy[2] * vy_orb,
    ];

    let zup = zup_at_t(inp);
    let pos_x = dot3(world_pos, zup[0]);
    let pos_y = dot3(world_pos, zup[1]);
    let pos_z = dot3(world_pos, zup[2]);
    let vel_x = dot3(world_vel, zup[0]);
    let vel_y = dot3(world_vel, zup[1]);
    let vel_z = dot3(world_vel, zup[2]);

    let orbital_speed = (vel_x * vel_x + vel_y * vel_y + vel_z * vel_z).sqrt();
    let orbital_energy = orbital_speed * orbital_speed / 2.0 - inp.grav_parameter / radius;
    let altitude = radius - inp.body_radius;

    let (orbit_percent, time_to_pe, time_to_ap) = if inp.eccentricity < 1.0 {
        let pct = ((mean_anomaly / TAU) + 1.0) % 1.0;
        let t_pe = (inp.period - obt) % inp.period;
        let mut t_ap = t_pe - inp.period / 2.0;
        if t_ap < 0.0 {
            t_ap += inp.period;
        }
        (pct, t_pe, t_ap)
    } else {
        (0.0, -obt, f64::INFINITY)
    };

    OrbitOutput {
        obt,
        mean_anomaly,
        eccentric_anomaly,
        true_anomaly,
        pos_x,
        pos_y,
        pos_z,
        vel_x,
        vel_y,
        vel_z,
        radius,
        orbital_speed,
        orbital_energy,
        altitude,
        orbit_percent,
        time_to_pe,
        time_to_ap,
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct OrbitFixedVecInput {
    pub pos_x: f64,
    pub pos_y: f64,
    pub pos_z: f64,
    pub vel_x: f64,
    pub vel_y: f64,
    pub vel_z: f64,
    pub grav_parameter: f64,
    pub body_radius: f64,
    pub ut: f64,
    pub zup_xx: f64,
    pub zup_xy: f64,
    pub zup_xz: f64,
    pub zup_yx: f64,
    pub zup_yy: f64,
    pub zup_yz: f64,
    pub zup_zx: f64,
    pub zup_zy: f64,
    pub zup_zz: f64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct OrbitFixedVecOutput {
    pub h_local_x: f64,
    pub h_local_y: f64,
    pub h_local_z: f64,
    pub an_x: f64,
    pub an_y: f64,
    pub an_z: f64,
    pub ecc_vec_x: f64,
    pub ecc_vec_y: f64,
    pub ecc_vec_z: f64,
    pub frame_xx: f64,
    pub frame_xy: f64,
    pub frame_xz: f64,
    pub frame_yx: f64,
    pub frame_yy: f64,
    pub frame_yz: f64,
    pub frame_zx: f64,
    pub frame_zy: f64,
    pub frame_zz: f64,
    pub pos_x: f64,
    pub pos_y: f64,
    pub pos_z: f64,
    pub vel_x: f64,
    pub vel_y: f64,
    pub vel_z: f64,
    pub inclination: f64,
    pub lan: f64,
    pub eccentricity: f64,
    pub orbital_energy: f64,
    pub semi_major_axis: f64,
    pub argument_of_periapsis: f64,
    pub mean_motion: f64,
    pub true_anomaly: f64,
    pub eccentric_anomaly: f64,
    pub mean_anomaly: f64,
    pub obt: f64,
    pub period: f64,
    pub orbit_percent: f64,
    pub time_to_pe: f64,
    pub time_to_ap: f64,
    pub radius: f64,
    pub altitude: f64,
}

#[inline(always)]
fn cross3(a: [f64; 3], b: [f64; 3]) -> [f64; 3] {
    [
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    ]
}

#[inline(always)]
fn norm3(v: [f64; 3]) -> f64 {
    (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).sqrt()
}

#[inline(always)]
fn normalize3(v: [f64; 3]) -> [f64; 3] {
    let m = norm3(v);
    if m > 0.0 {
        [v[0] / m, v[1] / m, v[2] / m]
    } else {
        [0.0, 0.0, 0.0]
    }
}

#[inline(always)]
fn angle_between3(v: [f64; 3], w: [f64; 3]) -> f64 {
    let wm = norm3(w);
    let vm = norm3(v);
    let vs = [v[0] * wm, v[1] * wm, v[2] * wm];
    let ws = [w[0] * vm, w[1] * vm, w[2] * vm];
    let diff = [vs[0] - ws[0], vs[1] - ws[1], vs[2] - ws[2]];
    let sum = [vs[0] + ws[0], vs[1] + ws[1], vs[2] + ws[2]];
    2.0 * norm3(diff).atan2(norm3(sum))
}

#[inline(always)]
fn clamp_radians_two_pi(v: f64) -> f64 {
    let mut r = v % TAU;
    if r < 0.0 {
        r += TAU;
    }
    r
}

/// Solves `Orbit.UpdateFromFixedVectors(pos, vel, refBody, UT)` matching KSP IL verbatim.
pub fn update_from_fixed_vectors(inp: &OrbitFixedVecInput) -> OrbitFixedVecOutput {
    const RAD_TO_DEG: f64 = 57.2957795130823;
    const FWD: [f64; 3] = [0.0, 0.0, 1.0];
    const RIGHT: [f64; 3] = [1.0, 0.0, 0.0];

    let pos = [inp.pos_x, inp.pos_y, inp.pos_z];
    let vel = [inp.vel_x, inp.vel_y, inp.vel_z];
    let mu = inp.grav_parameter;

    let h = cross3(pos, vel);
    let h_sqr = dot3(h, h);
    let pos_mag = norm3(pos);

    let mut frame_z = [0.0_f64; 3];
    let (inclination, mut an) = if h_sqr == 0.0 {
        let inc = if pos_mag > 0.0 {
            (pos[2] / pos_mag).clamp(-1.0, 1.0).acos() * RAD_TO_DEG
        } else {
            0.0
        };
        (inc, cross3(pos, FWD))
    } else {
        let an_v = cross3(FWD, h);
        let h_mag = h_sqr.sqrt();
        frame_z = [h[0] / h_mag, h[1] / h_mag, h[2] / h_mag];
        let inc = angle_between3(frame_z, FWD) * RAD_TO_DEG;
        (inc, an_v)
    };

    if dot3(an, an) == 0.0 {
        an = RIGHT;
    }

    let lan = (an[1].atan2(an[0]) * RAD_TO_DEG + 360.0) % 360.0;

    let vel_sqr = dot3(vel, vel);
    let r_dot_v = dot3(pos, vel);
    let k1 = vel_sqr / mu - 1.0 / pos_mag;
    let ecc_vec = [
        k1 * pos[0] - (r_dot_v * vel[0]) / mu,
        k1 * pos[1] - (r_dot_v * vel[1]) / mu,
        k1 * pos[2] - (r_dot_v * vel[2]) / mu,
    ];
    let eccentricity = norm3(ecc_vec);
    let orbital_energy = vel_sqr / 2.0 - mu / pos_mag;

    let semi_major_axis = if eccentricity < 1.0 {
        -mu / (2.0 * orbital_energy)
    } else {
        let semi_latus = h_sqr / mu;
        -semi_latus / (dot3(ecc_vec, ecc_vec) - 1.0)
    };

    let (frame_x, mut aop) = if eccentricity == 0.0 {
        (normalize3(an), 0.0)
    } else {
        let fx = normalize3(ecc_vec);
        let mut arg = angle_between3(an, fx);
        if dot3(cross3(an, fx), h) < 0.0 {
            arg = TAU - arg;
        }
        (fx, arg)
    };

    let frame_y = if h_sqr == 0.0 {
        let fy = normalize3(an);
        frame_z = cross3(frame_x, fy);
        fy
    } else {
        cross3(frame_z, frame_x)
    };

    aop *= RAD_TO_DEG;

    let abs_a = semi_major_axis.abs();
    let mean_motion = (mu / (abs_a * abs_a * abs_a)).sqrt();
    let true_anomaly = dot3(pos, frame_y).atan2(dot3(pos, frame_x));

    let half_ta = true_anomaly / 2.0;
    let cos_half = half_ta.cos();
    let sin_half = half_ta.sin();
    let eccentric_anomaly = if eccentricity < 1.0 {
        2.0 * ((1.0 - eccentricity).sqrt() * sin_half).atan2((1.0 + eccentricity).sqrt() * cos_half)
    } else {
        if cos_half.abs() < 1e-15 {
            if sin_half >= 0.0 {
                f64::INFINITY
            } else {
                f64::NEG_INFINITY
            }
        } else {
            let x = ((eccentricity - 1.0).max(0.0) / (eccentricity + 1.0)).sqrt() * sin_half / cos_half;
            if x >= 1.0 {
                f64::INFINITY
            } else if x <= -1.0 {
                f64::NEG_INFINITY
            } else {
                ((1.0 + x) / (1.0 - x)).ln()
            }
        }
    };

    let mean_anomaly = if eccentricity < 1.0 {
        clamp_radians_two_pi(eccentric_anomaly - eccentricity * eccentric_anomaly.sin())
    } else if eccentric_anomaly.is_infinite() {
        eccentric_anomaly
    } else {
        eccentricity * eccentric_anomaly.sinh() - eccentric_anomaly
    };

    let obt = mean_anomaly / mean_motion;
    let (period, orbit_percent, time_to_pe, time_to_ap) = if eccentricity < 1.0 {
        let p = TAU / mean_motion;
        let pct = (mean_anomaly / TAU + 1.0) % 1.0;
        let t_pe = (p - obt) % p;
        let mut t_ap = t_pe - p / 2.0;
        if t_ap < 0.0 {
            t_ap += p;
        }
        (p, pct, t_pe, t_ap)
    } else {
        (f64::INFINITY, 0.0, -obt, f64::INFINITY)
    };

    let radius = pos_mag;
    let altitude = radius - inp.body_radius;

    let zx = [inp.zup_xx, inp.zup_xy, inp.zup_xz];
    let zy = [inp.zup_yx, inp.zup_yy, inp.zup_yz];
    let zz = [inp.zup_zx, inp.zup_zy, inp.zup_zz];

    OrbitFixedVecOutput {
        h_local_x: dot3(h, zx),
        h_local_y: dot3(h, zy),
        h_local_z: dot3(h, zz),
        an_x: an[0],
        an_y: an[1],
        an_z: an[2],
        ecc_vec_x: ecc_vec[0],
        ecc_vec_y: ecc_vec[1],
        ecc_vec_z: ecc_vec[2],
        frame_xx: frame_x[0],
        frame_xy: frame_x[1],
        frame_xz: frame_x[2],
        frame_yx: frame_y[0],
        frame_yy: frame_y[1],
        frame_yz: frame_y[2],
        frame_zx: frame_z[0],
        frame_zy: frame_z[1],
        frame_zz: frame_z[2],
        pos_x: dot3(pos, zx),
        pos_y: dot3(pos, zy),
        pos_z: dot3(pos, zz),
        vel_x: dot3(vel, zx),
        vel_y: dot3(vel, zy),
        vel_z: dot3(vel, zz),
        inclination,
        lan,
        eccentricity,
        orbital_energy,
        semi_major_axis,
        argument_of_periapsis: aop,
        mean_motion,
        true_anomaly,
        eccentric_anomaly,
        mean_anomaly,
        obt,
        period,
        orbit_percent,
        time_to_pe,
        time_to_ap,
        radius,
        altitude,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn base_orbit(ecc: f64, sma: f64, inverse_rotation: u8) -> OrbitInput {
        let mu = 3.5316e12_f64;
        let n = (mu / sma.abs().powi(3)).sqrt();
        let period = if ecc < 1.0 { TAU / n } else { f64::INFINITY };
        OrbitInput {
            ut: 1234.5,
            epoch: 100.0,
            obt_at_epoch: 50.0,
            period,
            mean_motion: n,
            eccentricity: ecc,
            semi_major_axis: sma,
            grav_parameter: mu,
            body_radius: 600_000.0,
            initial_rotation: 90.0,
            rot_period_recip: 1.0 / 21_549.425,
            direct_rot_angle: 15.0,
            frame_xx: 1.0,
            frame_xy: 0.0,
            frame_xz: 0.0,
            frame_yx: 0.0,
            frame_yy: 1.0,
            frame_yz: 0.0,
            zup_xx: 1.0,
            zup_xy: 0.0,
            zup_xz: 0.0,
            zup_yx: 0.0,
            zup_yy: 1.0,
            zup_yz: 0.0,
            zup_zx: 0.0,
            zup_zy: 0.0,
            zup_zz: 1.0,
            inverse_rotation,
            _pad: [0; 7],
        }
    }

    #[test]
    fn circular_elliptical_extreme_and_hyperbolic_orbits() {
        for (ecc, sma, inv) in [
            (0.0, 700_000.0, 0u8),
            (0.3, 1_200_000.0, 1u8),
            (0.92, 5_000_000.0, 1u8),
            (1.5, -1_500_000.0, 0u8),
        ] {
            let inp = base_orbit(ecc, sma, inv);
            let out = solve_orbit_update_from_ut(&inp);
            assert!(out.radius.is_finite() && out.radius > 0.0);
            assert!(out.orbital_speed.is_finite() && out.orbital_speed > 0.0);
            let expected_energy = -inp.grav_parameter / (2.0 * inp.semi_major_axis);
            assert!((out.orbital_energy - expected_energy).abs() / expected_energy.abs() < 1e-10);
            if ecc < 1.0 {
                assert!(out.time_to_pe >= 0.0 && out.time_to_ap >= 0.0);
            } else {
                assert_eq!(out.orbit_percent, 0.0);
                assert!(out.time_to_ap.is_infinite());
            }
        }
    }

    #[test]
    fn fixed_vectors_elliptic_circular_rectilinear_and_hyperbolic() {
        let mu = 3.5316e12_f64;
        // Elliptic inclined orbit
        let inp = OrbitFixedVecInput {
            pos_x: 700_000.0,
            pos_y: 100_000.0,
            pos_z: 50_000.0,
            vel_x: -300.0,
            vel_y: 2400.0,
            vel_z: 900.0,
            grav_parameter: mu,
            body_radius: 600_000.0,
            ut: 42.0,
            zup_xx: 1.0,
            zup_yy: 1.0,
            zup_zz: 1.0,
            ..Default::default()
        };
        let out = update_from_fixed_vectors(&inp);
        assert!(out.eccentricity > 0.0 && out.eccentricity < 1.0);
        assert!(out.semi_major_axis > 0.0);
        assert!(out.period.is_finite());

        // Circular equatorial orbit (e == 0, an == 0 fallback)
        let r = 700_000.0_f64;
        let v = (mu / r).sqrt();
        let circ = OrbitFixedVecInput {
            pos_x: r,
            vel_y: v,
            grav_parameter: mu,
            body_radius: 600_000.0,
            zup_xx: 1.0,
            zup_yy: 1.0,
            zup_zz: 1.0,
            ..Default::default()
        };
        let out_c = update_from_fixed_vectors(&circ);
        assert!(out_c.eccentricity < 1e-12);
        assert!((out_c.semi_major_axis - r).abs() < 1e-3);

        // Rectilinear orbit (h == 0)
        let rect = OrbitFixedVecInput {
            pos_x: 700_000.0,
            vel_x: 1000.0,
            grav_parameter: mu,
            body_radius: 600_000.0,
            zup_xx: 1.0,
            zup_yy: 1.0,
            zup_zz: 1.0,
            ..Default::default()
        };
        let out_r = update_from_fixed_vectors(&rect);
        assert!(out_r.inclination.is_finite());

        // Hyperbolic orbit (e > 1)
        let hyp = OrbitFixedVecInput {
            pos_x: 700_000.0,
            vel_y: 4500.0,
            grav_parameter: mu,
            body_radius: 600_000.0,
            zup_xx: 1.0,
            zup_yy: 1.0,
            zup_zz: 1.0,
            ..Default::default()
        };
        let out_h = update_from_fixed_vectors(&hyp);
        assert!(out_h.eccentricity > 1.0);
        assert!(out_h.period.is_infinite());
        assert!(out_h.time_to_ap.is_infinite());
    }
}
