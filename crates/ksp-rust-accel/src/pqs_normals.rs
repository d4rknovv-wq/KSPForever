//! Fast Rust implementation of `PQS.BuildNormals(PQ)`.

use core::slice;

#[inline(always)]
fn normalize3(x: f32, y: f32, z: f32) -> [f32; 3] {
    let mag_sq = x * x + y * y + z * z;
    if mag_sq > 1.0e-10 {
        let inv = 1.0 / mag_sq.sqrt();
        [x * inv, y * inv, z * inv]
    } else {
        [0.0, 0.0, 0.0]
    }
}

/// Computes per-triangle normals and accumulated normalized per-vertex normals
/// matching Unity's `PQS.BuildNormals(PQ)` (double-precision vertex differences
/// cast to f32 before cross product, Unity `Vector3.normalized` tolerance).
///
/// # Safety
/// `verts3_f64` must point to `vert_count * 3` f64s,
/// `indices` must point to `tri_count * 3` i32s (all `< vert_count`),
/// `out_tri_normals3_f32` must point to `tri_count * 3` f32s (or null if unused),
/// `out_vert_normals3_f32` must point to `vert_count * 3` f32s.
#[no_mangle]
pub unsafe extern "C" fn ksp_pqs_build_normals_v1(
    verts3_f64: *const f64,
    vert_count: u32,
    indices: *const i32,
    tri_count: u32,
    out_tri_normals3_f32: *mut f32,
    out_vert_normals3_f32: *mut f32,
) -> i32 {
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        let vc = vert_count as usize;
        let tc = tri_count as usize;
        if vc == 0 || tc == 0 {
            return 0;
        }
        if verts3_f64.is_null() || indices.is_null() || out_vert_normals3_f32.is_null() {
            return -1;
        }

        const MAX_F64_ELEMS: usize = (isize::MAX as usize) / core::mem::size_of::<f64>();
        let Some(v_len) = vc.checked_mul(3) else {
            return -1;
        };
        let Some(t_len) = tc.checked_mul(3) else {
            return -1;
        };
        if v_len > MAX_F64_ELEMS || t_len > MAX_F64_ELEMS {
            return -1;
        }

        let verts = slice::from_raw_parts(verts3_f64, v_len);
        let idx = slice::from_raw_parts(indices, t_len);
        let vnorms = slice::from_raw_parts_mut(out_vert_normals3_f32, v_len);
        vnorms.fill(0.0);

        let has_tri_out = !out_tri_normals3_f32.is_null();
        let tnorms = if has_tri_out {
            slice::from_raw_parts_mut(out_tri_normals3_f32, t_len)
        } else {
            &mut []
        };

        for t in 0..tc {
            let base = t * 3;
            let i0 = idx[base] as usize;
            let i1 = idx[base + 1] as usize;
            let i2 = idx[base + 2] as usize;
            if i0 >= vc || i1 >= vc || i2 >= vc {
                return -2;
            }

            let p0 = i0 * 3;
            let p1 = i1 * 3;
            let p2 = i2 * 3;

            let ax = (verts[p1] - verts[p0]) as f32;
            let ay = (verts[p1 + 1] - verts[p0 + 1]) as f32;
            let az = (verts[p1 + 2] - verts[p0 + 2]) as f32;

            let bx = (verts[p2] - verts[p0]) as f32;
            let by = (verts[p2 + 1] - verts[p0 + 1]) as f32;
            let bz = (verts[p2 + 2] - verts[p0 + 2]) as f32;

            let cx = ay * bz - az * by;
            let cy = az * bx - ax * bz;
            let cz = ax * by - ay * bx;
            let n = normalize3(cx, cy, cz);

            if has_tri_out {
                tnorms[base] = n[0];
                tnorms[base + 1] = n[1];
                tnorms[base + 2] = n[2];
            }

            vnorms[p0] += n[0];
            vnorms[p0 + 1] += n[1];
            vnorms[p0 + 2] += n[2];

            vnorms[p1] += n[0];
            vnorms[p1 + 1] += n[1];
            vnorms[p1 + 2] += n[2];

            vnorms[p2] += n[0];
            vnorms[p2 + 1] += n[1];
            vnorms[p2 + 2] += n[2];
        }

        for v in 0..vc {
            let p = v * 3;
            let n = normalize3(vnorms[p], vnorms[p + 1], vnorms[p + 2]);
            vnorms[p] = n[0];
            vnorms[p + 1] = n[1];
            vnorms[p + 2] = n[2];
        }

        0
    }))
    .unwrap_or(-2)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn computes_quad_normals_accurately() {
        // Two triangles forming a flat XY quad at z = 10.0
        let verts = [
            0.0, 0.0, 10.0, // 0
            1.0, 0.0, 10.0, // 1
            1.0, 1.0, 10.0, // 2
            0.0, 1.0, 10.0, // 3
        ];
        let indices = [0, 1, 2, 0, 2, 3];
        let mut tri_out = [0.0f32; 6];
        let mut vert_out = [0.0f32; 12];

        let rc = unsafe {
            ksp_pqs_build_normals_v1(
                verts.as_ptr(),
                4,
                indices.as_ptr(),
                2,
                tri_out.as_mut_ptr(),
                vert_out.as_mut_ptr(),
            )
        };
        assert_eq!(rc, 0);
        for v in 0..4 {
            assert!((vert_out[v * 3] - 0.0).abs() < 1e-6);
            assert!((vert_out[v * 3 + 1] - 0.0).abs() < 1e-6);
            assert!((vert_out[v * 3 + 2] - 1.0).abs() < 1e-6);
        }
    }

    #[test]
    fn rejects_out_of_range_index() {
        let verts = [0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0, 0.0];
        let indices = [0, 1, 99];
        let mut vert_out = [0.0f32; 9];
        let rc = unsafe {
            ksp_pqs_build_normals_v1(
                verts.as_ptr(),
                3,
                indices.as_ptr(),
                1,
                core::ptr::null_mut(),
                vert_out.as_mut_ptr(),
            )
        };
        assert_eq!(rc, -2);
    }
}
