//! C ABI FFI boundary for `ksp_rust_accel.dll`.

use std::panic::{catch_unwind, AssertUnwindSafe};
use std::slice;

use crate::aero_stats::{
    compute_aero_stats_batch, integrate_aero_batch, register_pressure_curve, AeroIntegrateParams,
    AeroIntegratePartInput, AeroIntegratePartOutput, AeroStatsParams, PartPosInput,
};
use crate::conduction::{
    solve_conduction, solve_thermal_full_step, solve_thermal_integration_pass, ConductionParams,
    ThermalEdge, ThermalFullParams, ThermalFullPartInput, ThermalFullPartOutput, ThermalPartInput,
    ThermalPartOutput, ThermalPassParams, ThermalPassPartInput, ThermalPassPartOutput,
};
use crate::confignode;
use crate::dragcube::{
    eval_surface_drag_cached, register_curve_set, DragCurveSet, DragInput, DragOutput,
    HermiteCurve, Keyframe,
};
use crate::mass_stats::{
    solve_mass_stats, MassPartInput, MassPartOutput, MassStatsParams, ResourceArrays,
};
use crate::occlusion::{
    compute_convection_occlusion, compute_cylinder_occlusion, ConvPartBoxInput, ConvPartOutput,
    ConvectionOcclusionParams, OcclusionParams, PartBoxInput,
};
use crate::orbit::{
    solve_orbit_update_from_ut, update_from_fixed_vectors, OrbitFixedVecInput, OrbitFixedVecOutput,
    OrbitInput, OrbitOutput,
};
use crate::vessel_stats::{
    compute_vessel_physics_stats, VesselPhysOutput, VesselPhysParams, VesselPhysPartInput,
};

pub const ABI_VERSION: u32 = 9;

pub const STATUS_OK: i32 = 0;
pub const STATUS_EMPTY: i32 = 1;
pub const STATUS_INVALID_ARG: i32 = -1;
pub const STATUS_IO_ERROR: i32 = -2;
pub const STATUS_UTF8_ERROR: i32 = -3;
pub const STATUS_PANIC: i32 = -4;

#[repr(C)]
pub struct KspBuffer {
    pub ptr: *mut u8,
    pub len: usize,
    pub cap: usize,
    pub status: i32,
}

#[repr(C)]
pub struct CurveSlice {
    pub ptr: *const Keyframe,
    pub len: usize,
}

impl KspBuffer {
    const fn empty(status: i32) -> Self {
        Self {
            ptr: std::ptr::null_mut(),
            len: 0,
            cap: 0,
            status,
        }
    }

    fn from_vec(mut vec: Vec<u8>) -> Self {
        let ptr = vec.as_mut_ptr();
        let len = vec.len();
        let cap = vec.capacity();
        std::mem::forget(vec);
        Self {
            ptr,
            len,
            cap,
            status: STATUS_OK,
        }
    }
}

#[no_mangle]
pub extern "C" fn ksp_accel_version() -> u32 {
    ABI_VERSION
}

/// Parses a `.cfg` / `.sfs` file directly from disk into the binary wire format.
///
/// # Safety
/// `path_utf8` must be a valid pointer to `path_len` readable bytes of UTF-8.
#[no_mangle]
pub unsafe extern "C" fn ksp_parse_confignode_file(
    path_utf8: *const u8,
    path_len: usize,
) -> KspBuffer {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if path_utf8.is_null() || path_len == 0 {
            return KspBuffer::empty(STATUS_INVALID_ARG);
        }
        // SAFETY: Caller guarantees `path_utf8` is valid for `path_len` bytes.
        let path_bytes = unsafe { slice::from_raw_parts(path_utf8, path_len) };
        let Ok(path_str) = std::str::from_utf8(path_bytes) else {
            return KspBuffer::empty(STATUS_UTF8_ERROR);
        };
        let Ok(file_bytes) = std::fs::read(path_str) else {
            return KspBuffer::empty(STATUS_IO_ERROR);
        };
        match confignode::parse_confignode_bytes(&file_bytes) {
            Some(wire) => KspBuffer::from_vec(wire),
            None => KspBuffer::empty(STATUS_EMPTY),
        }
    }));

    res.unwrap_or_else(|_| KspBuffer::empty(STATUS_PANIC))
}

/// Parses an in-memory UTF-8 config buffer into the binary wire format.
///
/// # Safety
/// If `data_len > 0`, `data` must be a valid pointer to `data_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ksp_parse_confignode_bytes(data: *const u8, data_len: usize) -> KspBuffer {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if data_len == 0 {
            return KspBuffer::empty(STATUS_EMPTY);
        }
        if data.is_null() {
            return KspBuffer::empty(STATUS_INVALID_ARG);
        }
        // SAFETY: Caller guarantees `data` is valid for `data_len` bytes.
        let bytes = unsafe { slice::from_raw_parts(data, data_len) };
        match confignode::parse_confignode_bytes(bytes) {
            Some(wire) => KspBuffer::from_vec(wire),
            None => KspBuffer::empty(STATUS_EMPTY),
        }
    }));

    res.unwrap_or_else(|_| KspBuffer::empty(STATUS_PANIC))
}

/// Frees a `KspBuffer` previously returned by `ksp_parse_confignode_*`.
///
/// # Safety
/// `buf` must have been returned by this library and must not be freed more than once.
#[no_mangle]
pub unsafe extern "C" fn ksp_free_buffer(buf: KspBuffer) {
    if !buf.ptr.is_null() && buf.cap > 0 {
        // SAFETY: `buf.ptr`, `buf.len`, and `buf.cap` originated from `Vec::into_raw_parts` in `KspBuffer::from_vec`.
        let _ = unsafe { Vec::from_raw_parts(buf.ptr, buf.len, buf.cap) };
    }
}

/// Registers an 8-curve set for `DragCubeList.AddSurfaceDragDirection` and returns a 1-based handle.
///
/// # Safety
/// `curves8` must point to 8 valid `CurveSlice` entries, each pointing to `len` valid `Keyframe`s.
#[no_mangle]
pub unsafe extern "C" fn ksp_drag_register_curves(curves8: *const CurveSlice) -> u32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if curves8.is_null() {
            return 0;
        }
        // SAFETY: Caller guarantees `curves8` points to 8 valid `CurveSlice` values.
        let slices = unsafe { slice::from_raw_parts(curves8, 8) };
        let mut parsed = Vec::with_capacity(8);
        for cs in slices {
            let keys = if cs.len == 0 {
                &[][..]
            } else if cs.ptr.is_null() {
                return 0;
            } else {
                // SAFETY: Caller guarantees `cs.ptr` is valid for `cs.len` `Keyframe` values.
                unsafe { slice::from_raw_parts(cs.ptr, cs.len) }
            };
            parsed.push(HermiteCurve::from_keyframes(keys));
        }
        let [tail, surf, tip, surf_mult, cd, cd_power, mult, lift]: [HermiteCurve; 8] =
            match parsed.try_into() {
                Ok(arr) => arr,
                Err(_) => return 0,
            };

        register_curve_set(DragCurveSet {
            drag_curve_tail: tail,
            drag_curve_surface: surf,
            drag_curve_tip: tip,
            drag_curve_surface_mult: surf_mult,
            drag_curve_cd: cd,
            drag_curve_cd_power: cd_power,
            drag_curve_mult: mult,
            body_lift_curve: lift,
        })
        .unwrap_or(0)
    }));

    res.unwrap_or(0)
}

/// Evaluates `DragCubeList.AddSurfaceDragDirection` for a registered curve set.
///
/// # Safety
/// `input` and `output` must be valid, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ksp_drag_eval_surface(
    curve_set_id: u32,
    input: *const DragInput,
    output: *mut DragOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if curve_set_id == 0 || input.is_null() || output.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees `input` is valid and readable.
        let inp = unsafe { &*input };
        let Some(out) = eval_surface_drag_cached(curve_set_id, inp) else {
            return STATUS_INVALID_ARG;
        };
        // SAFETY: Caller guarantees `output` is valid and writable.
        unsafe { *output = out };
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes batched cylinder occlusion (`UpdateOcclusionSolar` / `UpdateOcclusionBody`).
///
/// Returns `>= 0` (number of occluders) on success, or negative status on error.
///
/// # Safety
/// `params` must be non-null; if `count > 0`, `parts` and `out_mults` must be valid for `count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_occlusion_cylinders(
    params: *const OcclusionParams,
    parts: *const PartBoxInput,
    count: usize,
    out_mults: *mut f64,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return 0;
        }
        if params.is_null() || parts.is_null() || out_mults.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for `count` elements.
        let p = unsafe { &*params };
        // SAFETY: Caller guarantees `parts` is valid for `count` elements.
        let part_slice = unsafe { slice::from_raw_parts(parts, count) };
        // SAFETY: Caller guarantees `out_mults` is valid for `count` writable elements.
        let out_slice = unsafe { slice::from_raw_parts_mut(out_mults, count) };
        compute_cylinder_occlusion(p, part_slice, out_slice) as i32
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes batched thermal conduction (`FlightIntegrator.UpdateConduction`).
///
/// # Safety
/// `params` must be non-null; if `part_count > 0`, `parts` and `outputs` must be valid for `part_count`
/// elements; if `edge_count > 0`, `edges` must be valid for `edge_count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_thermal_conduction(
    params: *const ConductionParams,
    parts: *const ThermalPartInput,
    part_count: usize,
    edges: *const ThermalEdge,
    edge_count: usize,
    outputs: *mut ThermalPartOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if part_count == 0 {
            return STATUS_OK;
        }
        if params.is_null() || parts.is_null() || outputs.is_null() {
            return STATUS_INVALID_ARG;
        }
        if edge_count > 0 && edges.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for the specified counts.
        let p = unsafe { &*params };
        // SAFETY: Caller guarantees `parts` is valid for `part_count` elements.
        let part_slice = unsafe { slice::from_raw_parts(parts, part_count) };
        // SAFETY: Caller guarantees `edges` is valid for `edge_count` elements when `edge_count > 0`.
        let edge_slice = if edge_count == 0 {
            &[][..]
        } else {
            unsafe { slice::from_raw_parts(edges, edge_count) }
        };
        // SAFETY: Caller guarantees `outputs` is valid for `part_count` writable elements.
        let out_slice = unsafe { slice::from_raw_parts_mut(outputs, part_count) };
        solve_conduction(p, part_slice, edge_slice, out_slice);
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes batched mass, thermal mass, physicsless child mass, and PhysX dirty flags
/// (`FlightIntegrator.UpdateMassStats`).
///
/// # Safety
/// `params` and `out_dirty_count` must be non-null; if `part_count > 0`, `parts`, `outputs`, and
/// `out_dirty_indices` must be valid for `part_count` elements; if `res_count > 0`, `res_amounts`,
/// `res_densities`, and `res_shcs` must be valid for `res_count` elements; if `pl_child_count > 0`,
/// `pl_children` must be valid for `pl_child_count` elements.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ksp_mass_stats_update(
    params: *const MassStatsParams,
    parts: *const MassPartInput,
    part_count: usize,
    res_amounts: *const f64,
    res_densities: *const f32,
    res_shcs: *const f32,
    res_count: usize,
    pl_children: *const u32,
    pl_child_count: usize,
    outputs: *mut MassPartOutput,
    out_dirty_indices: *mut u32,
    out_dirty_count: *mut usize,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if out_dirty_count.is_null() {
            return STATUS_INVALID_ARG;
        }
        if part_count == 0 {
            // SAFETY: Caller guarantees `out_dirty_count` is valid and writable.
            unsafe { *out_dirty_count = 0 };
            return STATUS_OK;
        }
        if params.is_null() || parts.is_null() || outputs.is_null() || out_dirty_indices.is_null() {
            return STATUS_INVALID_ARG;
        }
        if res_count > 0 && (res_amounts.is_null() || res_densities.is_null() || res_shcs.is_null())
        {
            return STATUS_INVALID_ARG;
        }
        if pl_child_count > 0 && pl_children.is_null() {
            return STATUS_INVALID_ARG;
        }

        // SAFETY: Caller guarantees pointers are valid for the specified counts.
        let p = unsafe { &*params };
        // SAFETY: Caller guarantees `parts` is valid for `part_count` elements.
        let part_slice = unsafe { slice::from_raw_parts(parts, part_count) };
        let res_amt_slice = if res_count == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `res_amounts` is valid for `res_count` elements.
            unsafe { slice::from_raw_parts(res_amounts, res_count) }
        };
        let res_den_slice = if res_count == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `res_densities` is valid for `res_count` elements.
            unsafe { slice::from_raw_parts(res_densities, res_count) }
        };
        let res_shc_slice = if res_count == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `res_shcs` is valid for `res_count` elements.
            unsafe { slice::from_raw_parts(res_shcs, res_count) }
        };
        let pl_slice = if pl_child_count == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `pl_children` is valid for `pl_child_count` elements.
            unsafe { slice::from_raw_parts(pl_children, pl_child_count) }
        };
        // SAFETY: Caller guarantees `outputs` is valid for `part_count` writable elements.
        let out_slice = unsafe { slice::from_raw_parts_mut(outputs, part_count) };
        // SAFETY: Caller guarantees `out_dirty_indices` is valid for `part_count` writable elements.
        let dirty_slice = unsafe { slice::from_raw_parts_mut(out_dirty_indices, part_count) };

        let dc = solve_mass_stats(
            p,
            part_slice,
            ResourceArrays {
                amounts: res_amt_slice,
                densities: res_den_slice,
                shcs: res_shc_slice,
            },
            pl_slice,
            out_slice,
            dirty_slice,
        );
        // SAFETY: Caller guarantees `out_dirty_count` is valid and writable.
        unsafe { *out_dirty_count = dc };
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes batched convection shock-cone occlusion (`FlightIntegrator.UpdateOcclusionConvection`).
///
/// Returns `>= 0` (number of shock-cone occluders) on success, or negative status on error.
///
/// # Safety
/// `params` and `out_first_shock_angle` must be non-null; if `count > 0`, `parts` and `outputs`
/// must be valid for `count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_occlusion_convection(
    params: *const ConvectionOcclusionParams,
    parts: *const ConvPartBoxInput,
    count: usize,
    outputs: *mut ConvPartOutput,
    out_first_shock_angle: *mut f64,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if out_first_shock_angle.is_null() {
            return STATUS_INVALID_ARG;
        }
        if count == 0 {
            // SAFETY: Caller guarantees `out_first_shock_angle` is valid and writable.
            unsafe { *out_first_shock_angle = 0.0 };
            return 0;
        }
        if params.is_null() || parts.is_null() || outputs.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for `count` elements.
        let p = unsafe { &*params };
        // SAFETY: Caller guarantees `parts` is valid for `count` elements.
        let part_slice = unsafe { slice::from_raw_parts(parts, count) };
        // SAFETY: Caller guarantees `outputs` is valid for `count` writable elements.
        let out_slice = unsafe { slice::from_raw_parts_mut(outputs, count) };
        let mut first_angle = 0.0;
        let cones = compute_convection_occlusion(p, part_slice, out_slice, &mut first_angle);
        // SAFETY: Caller guarantees `out_first_shock_angle` is valid and writable.
        unsafe { *out_first_shock_angle = first_angle };
        cones as i32
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Evaluates `Orbit.UpdateFromUT(UT)`.
///
/// # Safety
/// `input` and `output` must be non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ksp_orbit_update_from_ut(
    input: *const OrbitInput,
    output: *mut OrbitOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || output.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees `input` is valid and readable.
        let inp = unsafe { &*input };
        let out = solve_orbit_update_from_ut(inp);
        // SAFETY: Caller guarantees `output` is valid and writable.
        unsafe { *output = out };
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes fused `FlightIntegrator.ThermalIntegrationPass(bool averageWithPrevious)`.
///
/// # Safety
/// `params` must be non-null; if `part_count > 0`, `parts` and `outputs` must be valid for
/// `part_count` elements; if `edge_count > 0`, `edges` must be valid for `edge_count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_thermal_integration_pass(
    params: *const ThermalPassParams,
    parts: *const ThermalPassPartInput,
    part_count: usize,
    edges: *const ThermalEdge,
    edge_count: usize,
    outputs: *mut ThermalPassPartOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if part_count == 0 {
            return STATUS_OK;
        }
        if params.is_null() || parts.is_null() || outputs.is_null() {
            return STATUS_INVALID_ARG;
        }
        if edge_count > 0 && edges.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for the specified counts.
        let p = unsafe { &*params };
        // SAFETY: Caller guarantees `parts` is valid for `part_count` elements.
        let part_slice = unsafe { slice::from_raw_parts(parts, part_count) };
        let edge_slice = if edge_count == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `edges` is valid for `edge_count` elements.
            unsafe { slice::from_raw_parts(edges, edge_count) }
        };
        // SAFETY: Caller guarantees `outputs` is valid for `part_count` writable elements.
        let out_slice = unsafe { slice::from_raw_parts_mut(outputs, part_count) };
        solve_thermal_integration_pass(p, part_slice, edge_slice, out_slice);
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Registers an atmospheric pressure `FloatCurve` and returns a 1-based handle (`0` on error).
///
/// # Safety
/// If `len > 0`, `keys` must point to `len` valid `Keyframe` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_pressure_register_curve(keys: *const Keyframe, len: usize) -> u32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        let slice_keys = if len == 0 {
            &[][..]
        } else if keys.is_null() {
            return 0;
        } else {
            // SAFETY: Caller guarantees `keys` is valid for `len` `Keyframe` values.
            unsafe { slice::from_raw_parts(keys, len) }
        };
        register_pressure_curve(slice_keys).unwrap_or(0)
    }));

    res.unwrap_or(0)
}

/// Computes `part.staticPressureAtm` for a vessel's parts (`DragCubeSetupAndPartAeroStats`).
///
/// # Safety
/// `params` must be non-null; if `count > 0`, `positions` and `out_static_pressure_atm` must be
/// valid for `count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_aero_stats_batch(
    params: *const AeroStatsParams,
    positions: *const PartPosInput,
    count: usize,
    out_static_pressure_atm: *mut f64,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return STATUS_OK;
        }
        if params.is_null() || positions.is_null() || out_static_pressure_atm.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for `count` elements.
        let p = unsafe { &*params };
        let pos_slice = unsafe { slice::from_raw_parts(positions, count) };
        let out_slice = unsafe { slice::from_raw_parts_mut(out_static_pressure_atm, count) };
        compute_aero_stats_batch(p, pos_slice, out_slice);
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes full `FlightIntegrator.UpdateThermodynamics` (SetSkinProperties + Precalc* + RK2).
///
/// # Safety
/// `params` must be non-null; if `part_count > 0`, `parts` and `outputs` must be valid for
/// `part_count` elements; if `edge_count > 0`, `edges` must be valid for `edge_count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_thermal_full_step(
    params: *const ThermalFullParams,
    parts: *const ThermalFullPartInput,
    part_count: usize,
    edges: *const ThermalEdge,
    edge_count: usize,
    outputs: *mut ThermalFullPartOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if part_count == 0 {
            return STATUS_OK;
        }
        if params.is_null() || parts.is_null() || outputs.is_null() {
            return STATUS_INVALID_ARG;
        }
        if edge_count > 0 && edges.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for the specified counts.
        let p = unsafe { &*params };
        let part_slice = unsafe { slice::from_raw_parts(parts, part_count) };
        let edge_slice = if edge_count == 0 {
            &[][..]
        } else {
            unsafe { slice::from_raw_parts(edges, edge_count) }
        };
        let out_slice = unsafe { slice::from_raw_parts_mut(outputs, part_count) };
        solve_thermal_full_step(p, part_slice, edge_slice, out_slice);
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes `VesselPrecalculate.CalculatePhysicsStats` in one FFI call.
///
/// # Safety
/// `params` and `out` must be non-null; if `count > 0`, `parts` must be valid for `count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_vessel_physics_stats(
    params: *const VesselPhysParams,
    parts: *const VesselPhysPartInput,
    count: usize,
    out: *mut VesselPhysOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if params.is_null() || out.is_null() {
            return STATUS_INVALID_ARG;
        }
        if count > 0 && parts.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for the specified counts.
        let p = unsafe { &*params };
        let part_slice = if count == 0 {
            &[][..]
        } else {
            unsafe { slice::from_raw_parts(parts, count) }
        };
        let result = compute_vessel_physics_stats(p, part_slice);
        unsafe { *out = result };
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes `Orbit.UpdateFromFixedVectors`.
///
/// # Safety
/// `inp` and `out` must be non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ksp_orbit_update_from_fixed_vectors(
    inp: *const OrbitFixedVecInput,
    out: *mut OrbitFixedVecOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if inp.is_null() || out.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid.
        let i = unsafe { &*inp };
        let result = update_from_fixed_vectors(i);
        unsafe { *out = result };
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}

/// Computes batched `FlightIntegrator.UpdateAerodynamics` + `DragCubeList.SetDrag`.
///
/// # Safety
/// `params` must be non-null; if `count > 0`, `parts` and `out` must be valid for `count` elements.
#[no_mangle]
pub unsafe extern "C" fn ksp_aero_integrate_batch(
    params: *const AeroIntegrateParams,
    parts: *const AeroIntegratePartInput,
    count: usize,
    out: *mut AeroIntegratePartOutput,
) -> i32 {
    let res = catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return STATUS_OK;
        }
        if params.is_null() || parts.is_null() || out.is_null() {
            return STATUS_INVALID_ARG;
        }
        // SAFETY: Caller guarantees pointers are valid for `count` elements.
        let p = unsafe { &*params };
        let part_slice = unsafe { slice::from_raw_parts(parts, count) };
        let out_slice = unsafe { slice::from_raw_parts_mut(out, count) };
        integrate_aero_batch(p, part_slice, out_slice);
        STATUS_OK
    }));

    res.unwrap_or(STATUS_PANIC)
}
