//! Batched `VesselPrecalculate.CalculatePhysicsStats` solver matching KSP IL verbatim.

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct VesselPhysParams {
    pub ref_rot_x: f64,
    pub ref_rot_y: f64,
    pub ref_rot_z: f64,
    pub ref_rot_w: f64,
    pub frame_vel_x: f64,
    pub frame_vel_y: f64,
    pub frame_vel_z: f64,
    pub packed: u8,
    pub _pad: [u8; 7],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct VesselPhysPartInput {
    pub physics_mass: f64,
    pub rb_mass: f32,
    pub wcom_x: f32,
    pub wcom_y: f32,
    pub wcom_z: f32,
    pub vel_x: f32,
    pub vel_y: f32,
    pub vel_z: f32,
    pub ang_vel_x: f32,
    pub ang_vel_y: f32,
    pub ang_vel_z: f32,
    pub rb_pos_x: f32,
    pub rb_pos_y: f32,
    pub rb_pos_z: f32,
    pub part_rot_x: f32,
    pub part_rot_y: f32,
    pub part_rot_z: f32,
    pub part_rot_w: f32,
    pub inertia_x: f32,
    pub inertia_y: f32,
    pub inertia_z: f32,
    pub inertia_rot_x: f32,
    pub inertia_rot_y: f32,
    pub inertia_rot_z: f32,
    pub inertia_rot_w: f32,
    pub _pad: f32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct VesselPhysOutput {
    pub total_mass: f64,
    pub com_d_x: f64,
    pub com_d_y: f64,
    pub com_d_z: f64,
    pub rb_vel_d_x: f64,
    pub rb_vel_d_y: f64,
    pub rb_vel_d_z: f64,
    pub vel_d_x: f64,
    pub vel_d_y: f64,
    pub vel_d_z: f64,
    pub ang_vel_d_x: f64,
    pub ang_vel_d_y: f64,
    pub ang_vel_d_z: f64,
    pub moi_x: f32,
    pub moi_y: f32,
    pub moi_z: f32,
    pub ang_mom_x: f32,
    pub ang_mom_y: f32,
    pub ang_mom_z: f32,
    pub has_mass: u8,
    pub has_moi: u8,
    pub _pad: [u8; 6],
}

#[inline(always)]
fn quat_d_inverse(q: [f64; 4]) -> [f64; 4] {
    let norm_sq = q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3];
    if norm_sq <= 0.0 || !norm_sq.is_finite() {
        return [0.0, 0.0, 0.0, 1.0];
    }
    let inv = 1.0 / norm_sq.sqrt();
    [-q[0] * inv, -q[1] * inv, -q[2] * inv, q[3] * inv]
}

#[inline(always)]
fn quat_d_mul_vec(q: [f64; 4], v: [f64; 3]) -> [f64; 3] {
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
fn quat_f_mul(a: [f32; 4], b: [f32; 4]) -> [f32; 4] {
    [
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
        a[3] * b[1] + a[1] * b[3] + a[2] * b[0] - a[0] * b[2],
        a[3] * b[2] + a[2] * b[3] + a[0] * b[1] - a[1] * b[0],
        a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
    ]
}

#[inline(always)]
fn quat_f_mul_vec(q: [f32; 4], v: [f32; 3]) -> [f32; 3] {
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

/// Computes vessel mass, CoM, velocity, angular velocity, MOI, and angular momentum.
pub fn compute_vessel_physics_stats(
    params: &VesselPhysParams,
    parts: &[VesselPhysPartInput],
) -> VesselPhysOutput {
    let mut out = VesselPhysOutput::default();
    if parts.is_empty() {
        return out;
    }

    let inv_ref_d = quat_d_inverse([
        params.ref_rot_x,
        params.ref_rot_y,
        params.ref_rot_z,
        params.ref_rot_w,
    ]);

    let mut total_mass = 0.0_f64;
    let mut com_sum = [0.0_f64; 3];
    let mut vel_sum = [0.0_f64; 3];
    let mut ang_sum = [0.0_f64; 3];

    // Stock iterates backwards (n-1 down to 0).
    for p in parts.iter().rev() {
        let m = p.physics_mass;
        total_mass += m;
        com_sum[0] += (p.wcom_x as f64) * m;
        com_sum[1] += (p.wcom_y as f64) * m;
        com_sum[2] += (p.wcom_z as f64) * m;

        vel_sum[0] += (p.vel_x as f64) * m;
        vel_sum[1] += (p.vel_y as f64) * m;
        vel_sum[2] += (p.vel_z as f64) * m;

        let local_ang = quat_d_mul_vec(
            inv_ref_d,
            [p.ang_vel_x as f64, p.ang_vel_y as f64, p.ang_vel_z as f64],
        );
        ang_sum[0] += local_ang[0] * m;
        ang_sum[1] += local_ang[1] * m;
        ang_sum[2] += local_ang[2] * m;
    }

    if !(total_mass > 0.0) || !total_mass.is_finite() {
        return out;
    }

    let inv_m = 1.0 / total_mass;
    let com_d = [com_sum[0] * inv_m, com_sum[1] * inv_m, com_sum[2] * inv_m];
    let rb_vel_d = [vel_sum[0] * inv_m, vel_sum[1] * inv_m, vel_sum[2] * inv_m];
    let vel_d = [
        rb_vel_d[0] + params.frame_vel_x,
        rb_vel_d[1] + params.frame_vel_y,
        rb_vel_d[2] + params.frame_vel_z,
    ];
    let ang_vel_d = [ang_sum[0] * inv_m, ang_sum[1] * inv_m, ang_sum[2] * inv_m];

    out.has_mass = 1;
    out.total_mass = total_mass;
    out.com_d_x = com_d[0];
    out.com_d_y = com_d[1];
    out.com_d_z = com_d[2];
    out.rb_vel_d_x = rb_vel_d[0];
    out.rb_vel_d_y = rb_vel_d[1];
    out.rb_vel_d_z = rb_vel_d[2];
    out.vel_d_x = vel_d[0];
    out.vel_d_y = vel_d[1];
    out.vel_d_z = vel_d[2];
    out.ang_vel_d_x = ang_vel_d[0];
    out.ang_vel_d_y = ang_vel_d[1];
    out.ang_vel_d_z = ang_vel_d[2];

    if ang_vel_d[0] != 0.0 || ang_vel_d[1] != 0.0 || ang_vel_d[2] != 0.0 || params.packed == 0 {
        let inv_ref_f = [
            inv_ref_d[0] as f32,
            inv_ref_d[1] as f32,
            inv_ref_d[2] as f32,
            inv_ref_d[3] as f32,
        ];
        let mut moi_x = 0.0_f32;
        let mut moi_y = 0.0_f32;
        let mut moi_z = 0.0_f32;

        for p in parts {
            let mut q = quat_f_mul(
                quat_f_mul(
                    inv_ref_f,
                    [p.part_rot_x, p.part_rot_y, p.part_rot_z, p.part_rot_w],
                ),
                [
                    p.inertia_rot_x,
                    p.inertia_rot_y,
                    p.inertia_rot_z,
                    p.inertia_rot_w,
                ],
            );
            let len_sq = q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3];
            if len_sq > 0.0 && (len_sq - 1.0).abs() > 1e-6 {
                let inv_len = 1.0 / len_sq.sqrt();
                q = [
                    q[0] * inv_len,
                    q[1] * inv_len,
                    q[2] * inv_len,
                    q[3] * inv_len,
                ];
            }

            let xx = q[0] * q[0];
            let yy = q[1] * q[1];
            let zz = q[2] * q[2];
            let xy = q[0] * q[1];
            let xz = q[0] * q[2];
            let yz = q[1] * q[2];
            let xw = q[0] * q[3];
            let yw = q[1] * q[3];
            let zw = q[2] * q[3];

            let r00 = 1.0 - 2.0 * (yy + zz);
            let r01 = 2.0 * (xy - zw);
            let r02 = 2.0 * (xz + yw);
            let r10 = 2.0 * (xy + zw);
            let r11 = 1.0 - 2.0 * (xx + zz);
            let r12 = 2.0 * (yz - xw);
            let r20 = 2.0 * (xz - yw);
            let r21 = 2.0 * (yz + xw);
            let r22 = 1.0 - 2.0 * (xx + yy);

            moi_x += r00 * r00 * p.inertia_x + r01 * r01 * p.inertia_y + r02 * r02 * p.inertia_z;
            moi_y += r10 * r10 * p.inertia_x + r11 * r11 * p.inertia_y + r12 * r12 * p.inertia_z;
            moi_z += r20 * r20 * p.inertia_x + r21 * r21 * p.inertia_y + r22 * r22 * p.inertia_z;

            let offset = quat_f_mul_vec(
                inv_ref_f,
                [
                    (p.rb_pos_x as f64 - com_d[0]) as f32,
                    (p.rb_pos_y as f64 - com_d[1]) as f32,
                    (p.rb_pos_z as f64 - com_d[2]) as f32,
                ],
            );
            let d_sq = offset[0] * offset[0] + offset[1] * offset[1] + offset[2] * offset[2];
            moi_x += p.rb_mass * (d_sq - offset[0] * offset[0]);
            moi_y += p.rb_mass * (d_sq - offset[1] * offset[1]);
            moi_z += p.rb_mass * (d_sq - offset[2] * offset[2]);
        }

        out.has_moi = 1;
        out.moi_x = moi_x;
        out.moi_y = moi_y;
        out.moi_z = moi_z;
        out.ang_mom_x = ((moi_x as f64) * ang_vel_d[0]) as f32;
        out.ang_mom_y = ((moi_y as f64) * ang_vel_d[1]) as f32;
        out.ang_mom_z = ((moi_z as f64) * ang_vel_d[2]) as f32;
    }

    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn single_part_rotated_tensor_and_two_part_parallel_axis() {
        // 90 deg rotation around Z swaps X and Y inertia components.
        let s = std::f32::consts::FRAC_1_SQRT_2;
        let params = VesselPhysParams {
            ref_rot_x: 0.0,
            ref_rot_y: 0.0,
            ref_rot_z: 0.0,
            ref_rot_w: 1.0,
            frame_vel_x: 10.0,
            frame_vel_y: 0.0,
            frame_vel_z: 0.0,
            packed: 0,
            _pad: [0; 7],
        };
        let p1 = VesselPhysPartInput {
            physics_mass: 2.0,
            rb_mass: 2.0,
            wcom_x: 0.0,
            wcom_y: 0.0,
            wcom_z: 0.0,
            vel_x: 1.0,
            vel_y: 2.0,
            vel_z: 3.0,
            ang_vel_x: 0.5,
            ang_vel_y: 0.0,
            ang_vel_z: 0.0,
            rb_pos_x: 0.0,
            rb_pos_y: 0.0,
            rb_pos_z: 0.0,
            part_rot_x: 0.0,
            part_rot_y: 0.0,
            part_rot_z: s,
            part_rot_w: s,
            inertia_x: 1.0,
            inertia_y: 4.0,
            inertia_z: 9.0,
            inertia_rot_x: 0.0,
            inertia_rot_y: 0.0,
            inertia_rot_z: 0.0,
            inertia_rot_w: 1.0,
            _pad: 0.0,
        };
        let out = compute_vessel_physics_stats(&params, &[p1]);
        assert_eq!(out.has_mass, 1);
        assert_eq!(out.has_moi, 1);
        assert!((out.moi_x - 4.0).abs() < 1e-4);
        assert!((out.moi_y - 1.0).abs() < 1e-4);
        assert!((out.moi_z - 9.0).abs() < 1e-4);
        assert!((out.vel_d_x - 11.0).abs() < 1e-12);
        assert!((out.ang_mom_x - 2.0).abs() < 1e-4);

        // Two equal masses at x = -1 and x = +1 -> parallel-axis adds m * 1^2 * 2 = 4 to Y & Z.
        let mut p_left = p1;
        p_left.part_rot_z = 0.0;
        p_left.part_rot_w = 1.0;
        p_left.wcom_x = -1.0;
        p_left.rb_pos_x = -1.0;
        let mut p_right = p_left;
        p_right.wcom_x = 1.0;
        p_right.rb_pos_x = 1.0;
        let out2 = compute_vessel_physics_stats(&params, &[p_left, p_right]);
        assert!((out2.com_d_x).abs() < 1e-12);
        assert!((out2.moi_x - 2.0).abs() < 1e-4);
        assert!((out2.moi_y - 12.0).abs() < 1e-4);
        assert!((out2.moi_z - 22.0).abs() < 1e-4);
    }

    #[test]
    fn packed_zero_angular_velocity_skips_moi() {
        let params = VesselPhysParams {
            ref_rot_w: 1.0,
            packed: 1,
            ..Default::default()
        };
        let p = VesselPhysPartInput {
            physics_mass: 3.0,
            rb_mass: 3.0,
            inertia_x: 5.0,
            inertia_y: 5.0,
            inertia_z: 5.0,
            part_rot_w: 1.0,
            inertia_rot_w: 1.0,
            ..Default::default()
        };
        let out = compute_vessel_physics_stats(&params, &[p]);
        assert_eq!(out.has_mass, 1);
        assert_eq!(out.has_moi, 0);
        assert_eq!(out.moi_x, 0.0);
    }
}
