//! Pre-compiled cubic Hermite spline evaluator and DragCube surface drag/lift kernel.

use std::cell::RefCell;
use std::sync::{Arc, Mutex};

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct Keyframe {
    pub time: f32,
    pub value: f32,
    pub in_tangent: f32,
    pub out_tangent: f32,
}

#[derive(Debug, Clone, Copy)]
struct HermiteSegment {
    t0: f32,
    t1: f32,
    inv_dt: f32,
    c3: f32,
    c2: f32,
    c1: f32,
    c0: f32,
    step: bool,
}

#[derive(Debug, Clone)]
pub struct HermiteCurve {
    first_t: f32,
    first_val: f32,
    last_t: f32,
    last_val: f32,
    key_count: usize,
    segments: Vec<HermiteSegment>,
}

impl HermiteCurve {
    pub fn from_keyframes(keys: &[Keyframe]) -> Self {
        if keys.is_empty() {
            return Self {
                first_t: 0.0,
                first_val: 0.0,
                last_t: 0.0,
                last_val: 0.0,
                key_count: 0,
                segments: Vec::new(),
            };
        }
        if keys.len() == 1 {
            return Self {
                first_t: keys[0].time,
                first_val: keys[0].value,
                last_t: keys[0].time,
                last_val: keys[0].value,
                key_count: 1,
                segments: Vec::new(),
            };
        }

        let mut segments = Vec::with_capacity(keys.len() - 1);
        for pair in keys.windows(2) {
            let k0 = pair[0];
            let k1 = pair[1];
            let dt = k1.time - k0.time;
            if dt <= 0.0 || k0.out_tangent.is_infinite() || k1.in_tangent.is_infinite() {
                segments.push(HermiteSegment {
                    t0: k0.time,
                    t1: k1.time,
                    inv_dt: 0.0,
                    c3: 0.0,
                    c2: 0.0,
                    c1: 0.0,
                    c0: k0.value,
                    step: true,
                });
            } else {
                let m0 = k0.out_tangent * dt;
                let m1 = k1.in_tangent * dt;
                let v0 = k0.value;
                let v1 = k1.value;
                segments.push(HermiteSegment {
                    t0: k0.time,
                    t1: k1.time,
                    inv_dt: 1.0 / dt,
                    c3: 2.0 * v0 + m0 - 2.0 * v1 + m1,
                    c2: -3.0 * v0 - 2.0 * m0 + 3.0 * v1 - m1,
                    c1: m0,
                    c0: v0,
                    step: false,
                });
            }
        }

        let last = keys[keys.len() - 1];
        Self {
            first_t: keys[0].time,
            first_val: keys[0].value,
            last_t: last.time,
            last_val: last.value,
            key_count: keys.len(),
            segments,
        }
    }

    #[inline]
    pub fn evaluate(&self, t: f32) -> f32 {
        if self.key_count == 0 {
            return 0.0;
        }
        if t.is_nan() {
            return f32::NAN;
        }
        if self.key_count == 1 || t <= self.first_t {
            return self.first_val;
        }
        if t >= self.last_t {
            return self.last_val;
        }

        let seg = if self.segments.len() <= 16 {
            let mut found = &self.segments[self.segments.len() - 1];
            for s in &self.segments {
                if t < s.t1 {
                    found = s;
                    break;
                }
            }
            found
        } else {
            let idx = self.segments.partition_point(|s| s.t1 <= t);
            let clamped = idx.min(self.segments.len() - 1);
            &self.segments[clamped]
        };

        if seg.step {
            return seg.c0;
        }

        let u = (t - seg.t0) * seg.inv_dt;
        ((seg.c3 * u + seg.c2) * u + seg.c1) * u + seg.c0
    }
}

#[derive(Debug, Clone)]
pub struct DragCurveSet {
    pub drag_curve_tail: HermiteCurve,
    pub drag_curve_surface: HermiteCurve,
    pub drag_curve_tip: HermiteCurve,
    pub drag_curve_surface_mult: HermiteCurve,
    pub drag_curve_cd: HermiteCurve,
    pub drag_curve_cd_power: HermiteCurve,
    pub drag_curve_mult: HermiteCurve,
    pub body_lift_curve: HermiteCurve,
}

#[derive(Debug, Clone, Copy)]
pub struct MachValues {
    pub mach_bits: u32,
    pub tail: f32,
    pub surf: f32,
    pub tip: f32,
    pub surf_mult: f32,
    pub cd_power: f32,
    pub drag_mult: f32,
}

impl MachValues {
    #[inline]
    pub fn compute(curves: &DragCurveSet, mach: f32) -> Self {
        Self {
            mach_bits: mach.to_bits(),
            tail: curves.drag_curve_tail.evaluate(mach),
            surf: curves.drag_curve_surface.evaluate(mach),
            tip: curves.drag_curve_tip.evaluate(mach),
            surf_mult: curves.drag_curve_surface_mult.evaluate(mach),
            cd_power: curves.drag_curve_cd_power.evaluate(mach),
            drag_mult: curves.drag_curve_mult.evaluate(mach),
        }
    }
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct DragInput {
    pub dir_x: f32,
    pub dir_y: f32,
    pub dir_z: f32,
    pub mach: f32,
    pub area_occluded: [f32; 6],
    pub weighted_drag: [f32; 6],
    pub weighted_depth: [f32; 6],
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct DragOutput {
    pub lift_x: f32,
    pub lift_y: f32,
    pub lift_z: f32,
    pub area: f32,
    pub area_drag: f32,
    pub depth: f32,
    pub cross_sectional_area: f32,
    pub exposed_area: f32,
    pub drag_coeff: f32,
    pub taper_dot: f32,
}

#[inline]
fn lerp_clamped(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * t.clamp(0.0, 1.0)
}

/// Evaluates `DragCubeList.AddSurfaceDragDirection` for all 6 cube faces.
#[inline]
pub fn eval_surface_drag(
    curves: &DragCurveSet,
    mach_vals: &MachValues,
    input: &DragInput,
) -> DragOutput {
    // Matches `DragCubeList.faceDirections`: [+X, -X, +Y, -Y, +Z, -Z]
    let dots = [
        input.dir_x,
        -input.dir_x,
        input.dir_y,
        -input.dir_y,
        input.dir_z,
        -input.dir_z,
    ];
    const NEG_FACES: [[f32; 3]; 6] = [
        [-1.0, 0.0, 0.0],
        [1.0, 0.0, 0.0],
        [0.0, -1.0, 0.0],
        [0.0, 1.0, 0.0],
        [0.0, 0.0, -1.0],
        [0.0, 0.0, 1.0],
    ];

    let mut dot_sum = 0.0_f32;
    let mut area = 0.0_f32;
    let mut area_drag = 0.0_f32;
    let mut cross_sectional_area = 0.0_f32;
    let mut exposed_area = 0.0_f32;
    let mut depth = 0.0_f32;
    let mut taper_dot = 0.0_f32;
    let mut lift_x = 0.0_f32;
    let mut lift_y = 0.0_f32;
    let mut lift_z = 0.0_f32;

    for i in 0..6 {
        let dot = dots[i];
        let dot_norm = (dot + 1.0) * 0.5;
        let drag_curve_val = if dot_norm <= 0.5 {
            lerp_clamped(mach_vals.tail, mach_vals.surf, dot_norm * 2.0) * mach_vals.surf_mult
        } else {
            lerp_clamped(mach_vals.surf, mach_vals.tip, (dot_norm - 0.5) * 2.0)
                * mach_vals.surf_mult
        };

        let occ = input.area_occluded[i];
        let face_area = occ * drag_curve_val;
        let w_drag = input.weighted_drag[i];

        area += face_area;

        let cd = if w_drag < 1.0 {
            curves
                .drag_curve_cd
                .evaluate(w_drag)
                .powf(mach_vals.cd_power)
        } else {
            w_drag
        };
        area_drag += face_area * cd;
        cross_sectional_area += occ * dot.clamp(0.0, 1.0);

        let taper = if w_drag < 1.0 && w_drag > 0.01 {
            1.0 / w_drag
        } else {
            1.0
        };
        let inv_drag_mult = if mach_vals.drag_mult != 0.0 {
            1.0 / mach_vals.drag_mult
        } else {
            0.0
        };
        exposed_area += (face_area * inv_drag_mult) * taper;

        if dot > 0.0 {
            dot_sum += dot;
            let lift_val = curves.body_lift_curve.evaluate(dot);
            if !lift_val.is_nan() {
                let s = dot * occ * w_drag * lift_val;
                let nf = NEG_FACES[i];
                lift_x += nf[0] * s;
                lift_y += nf[1] * s;
                lift_z += nf[2] * s;
            }
            depth += dot * input.weighted_depth[i];
            taper_dot += dot * taper;
        }
    }

    if dot_sum > 0.0 {
        let inv = 1.0 / dot_sum;
        depth *= inv;
        taper_dot *= inv;
    }

    let drag_coeff = if area > 0.0 {
        let coeff = area_drag / area;
        area_drag = area * coeff;
        coeff
    } else {
        area_drag = 0.0;
        0.0
    };

    DragOutput {
        lift_x,
        lift_y,
        lift_z,
        area,
        area_drag,
        depth,
        cross_sectional_area,
        exposed_area,
        drag_coeff,
        taper_dot,
    }
}

static CURVE_SETS: Mutex<Vec<Arc<DragCurveSet>>> = Mutex::new(Vec::new());

struct ThreadCache {
    id: u32,
    curves: Option<Arc<DragCurveSet>>,
    mach: Option<MachValues>,
}

thread_local! {
    static TLS_CACHE: RefCell<ThreadCache> = const {
        RefCell::new(ThreadCache {
            id: 0,
            curves: None,
            mach: None,
        })
    };
}

pub fn register_curve_set(set: DragCurveSet) -> Option<u32> {
    let mut guard = CURVE_SETS.lock().ok()?;
    guard.push(Arc::new(set));
    Some(guard.len() as u32)
}

pub fn eval_surface_drag_cached(curve_set_id: u32, input: &DragInput) -> Option<DragOutput> {
    if curve_set_id == 0 {
        return None;
    }

    TLS_CACHE.with(|cell| {
        let mut cache = cell.borrow_mut();
        if cache.id != curve_set_id {
            let guard = CURVE_SETS.lock().ok()?;
            let arc = guard.get((curve_set_id - 1) as usize)?.clone();
            cache.id = curve_set_id;
            cache.curves = Some(arc);
            cache.mach = None;
        }

        let mach_bits = input.mach.to_bits();
        let mach_vals = match cache.mach {
            Some(mv) if mv.mach_bits == mach_bits => mv,
            _ => {
                let mv = {
                    let curves = cache.curves.as_ref()?;
                    MachValues::compute(curves, input.mach)
                };
                cache.mach = Some(mv);
                mv
            }
        };

        let curves = cache.curves.as_ref()?;
        Some(eval_surface_drag(curves, &mach_vals, input))
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample_curves() -> DragCurveSet {
        DragCurveSet {
            drag_curve_tail: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 1.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 5.0,
                    value: 0.15,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            drag_curve_surface: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 0.02,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 5.0,
                    value: 0.0033,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            drag_curve_tip: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 1.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 5.0,
                    value: 4.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            drag_curve_surface_mult: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 0.5,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 1.1,
                    value: 1.3,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            drag_curve_cd: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.05,
                    value: 0.0025,
                    in_tangent: 0.15,
                    out_tangent: 0.15,
                },
                Keyframe {
                    time: 1.0,
                    value: 1.0,
                    in_tangent: 1.0,
                    out_tangent: 1.0,
                },
            ]),
            drag_curve_cd_power: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 1.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 5.0,
                    value: 3.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            drag_curve_mult: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 0.5,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 1.1,
                    value: 1.3,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
            ]),
            body_lift_curve: HermiteCurve::from_keyframes(&[
                Keyframe {
                    time: 0.0,
                    value: 0.0,
                    in_tangent: 0.0,
                    out_tangent: 1.975376,
                },
                Keyframe {
                    time: std::f32::consts::FRAC_1_SQRT_2,
                    value: 1.0,
                    in_tangent: 0.0,
                    out_tangent: 0.0,
                },
                Keyframe {
                    time: 1.0,
                    value: 0.0,
                    in_tangent: -11.06124,
                    out_tangent: 0.0,
                },
            ]),
        }
    }

    #[test]
    fn hermite_handles_clamping_midpoint_and_step() {
        let linear = HermiteCurve::from_keyframes(&[
            Keyframe {
                time: 0.0,
                value: 10.0,
                in_tangent: 2.0,
                out_tangent: 2.0,
            },
            Keyframe {
                time: 2.0,
                value: 14.0,
                in_tangent: 2.0,
                out_tangent: 2.0,
            },
        ]);
        assert!((linear.evaluate(-1.0) - 10.0).abs() < 1e-6);
        assert!((linear.evaluate(1.0) - 12.0).abs() < 1e-6);
        assert!((linear.evaluate(5.0) - 14.0).abs() < 1e-6);

        let step = HermiteCurve::from_keyframes(&[
            Keyframe {
                time: 0.0,
                value: 3.0,
                in_tangent: 0.0,
                out_tangent: f32::INFINITY,
            },
            Keyframe {
                time: 1.0,
                value: 7.0,
                in_tangent: 0.0,
                out_tangent: 0.0,
            },
        ]);
        assert!((step.evaluate(0.99) - 3.0).abs() < 1e-6);
        assert!((step.evaluate(1.0) - 7.0).abs() < 1e-6);
    }

    #[test]
    fn drag_eval_handles_zero_area_and_cache_parity() {
        let set = sample_curves();
        let id = register_curve_set(set.clone()).expect("register");

        let zero_in = DragInput {
            dir_x: 0.0,
            dir_y: 1.0,
            dir_z: 0.0,
            mach: 0.8,
            area_occluded: [0.0; 6],
            weighted_drag: [0.5; 6],
            weighted_depth: [1.0; 6],
        };
        let z = eval_surface_drag_cached(id, &zero_in).expect("eval");
        assert_eq!(z.area, 0.0);
        assert_eq!(z.area_drag, 0.0);
        assert_eq!(z.drag_coeff, 0.0);

        let active_in = DragInput {
            dir_x: 0.6,
            dir_y: 0.8,
            dir_z: 0.0,
            mach: 1.25,
            area_occluded: [1.2, 1.2, 0.8, 0.8, 1.0, 1.0],
            weighted_drag: [0.005, 0.01, 0.5, 1.0, 1.5, 0.25],
            weighted_depth: [0.5, 0.5, 1.0, 1.0, 0.8, 0.8],
        };
        let direct = eval_surface_drag(&set, &MachValues::compute(&set, 1.25), &active_in);
        let cached1 = eval_surface_drag_cached(id, &active_in).expect("eval1");
        let cached2 = eval_surface_drag_cached(id, &active_in).expect("eval2");
        assert_eq!(direct.area.to_bits(), cached1.area.to_bits());
        assert_eq!(cached1.area_drag.to_bits(), cached2.area_drag.to_bits());
        assert_eq!(cached1.lift_x.to_bits(), cached2.lift_x.to_bits());
        assert!(cached1.area > 0.0);
        assert!(cached1.drag_coeff > 0.0);
    }
}
