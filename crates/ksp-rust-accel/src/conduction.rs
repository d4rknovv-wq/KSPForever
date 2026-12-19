//! Batched thermal conduction solver matching `FlightIntegrator.UpdateConduction` IL verbatim.

use std::cell::RefCell;

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ConductionParams {
    pub shielded_conduction_factor: f64,
    pub skin_internal_conduction_factor: f64,
    pub cache_skin_skin_conduction_factor: f64,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalEdge {
    pub target: u32,
    pub _pad: u32,
    pub contact_area: f64,
    pub contact_area_sqrt: f64,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalPartInput {
    pub temperature: f64,
    pub skin_temperature: f64,
    pub skin_unexposed_temperature: f64,
    pub thermal_mass: f64,
    pub thermal_mass_recip: f64,
    pub skin_thermal_mass: f64,
    pub skin_thermal_mass_recip: f64,
    pub radiative_area: f64,
    pub heat_conductivity: f64,
    pub skin_exposed_area_frac: f64,
    pub skin_exposed_mass_mult: f64,
    pub skin_unexposed_mass_mult: f64,
    pub skin_internal_conduction_mult: f64,
    pub skin_skin_conduction_mult: f64,
    pub conduction_mult: f64,
    pub skin_skin_transfer: f64,
    pub edge_start: u32,
    pub edge_count: u32,
    pub exposed: u8,
    pub shielded: u8,
    pub _pad: [u8; 6],
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalPartOutput {
    pub unified_temp: f64,
    pub int_conduction_flux: f64,
    pub skin_conduction_flux: f64,
    pub skin_skin_conduction_flux: f64,
    pub skin_internal_conduction_flux: f64,
    pub unexp_skin_internal_conduction_flux: f64,
}

struct Scratch {
    order_int: Vec<usize>,
    order_skin: Vec<usize>,
    local_int: Vec<f64>,
    local_skin: Vec<f64>,
    pass_cond_in: Vec<ThermalPartInput>,
    pass_cond_out: Vec<ThermalPartOutput>,
    full_pass_in: Vec<ThermalPassPartInput>,
    full_pass_out: Vec<ThermalPassPartOutput>,
}

thread_local! {
    static SCRATCH: RefCell<Scratch> = const {
        RefCell::new(Scratch {
            order_int: Vec::new(),
            order_skin: Vec::new(),
            local_int: Vec::new(),
            local_skin: Vec::new(),
            pass_cond_in: Vec::new(),
            pass_cond_out: Vec::new(),
            full_pass_in: Vec::new(),
            full_pass_out: Vec::new(),
        })
    };
}

#[inline]
fn clamp_factor(delta_t: f64, temp_delta: f64, overshoot: f64) -> f64 {
    if overshoot > temp_delta {
        0.0
    } else if overshoot > 0.0 && temp_delta > 0.0 {
        (temp_delta - overshoot) / temp_delta
    } else {
        let _ = delta_t;
        1.0
    }
}

#[inline]
fn skin_internal_clamp(delta_t: f64, delta_a: f64, over_a: f64, delta_b: f64, over_b: f64) -> f64 {
    let mut f_a = 1.0_f64;
    let mut f_b = 1.0_f64;
    if delta_t > 0.0 {
        if over_a < 0.0 {
            f_a = (delta_a - over_a) / delta_a;
        }
        if over_b > 0.0 {
            f_b = (delta_b - over_b) / delta_b;
        }
    } else {
        if over_a > 0.0 {
            f_a = (delta_a - over_a) / delta_a;
        }
        if over_b < 0.0 {
            f_b = (delta_b - over_b) / delta_b;
        }
    }
    f_a.min(f_b).max(0.0)
}

/// Solves internal, skin-skin, skin-internal, and part-to-part skin conduction for a vessel.
pub fn solve_conduction(
    params: &ConductionParams,
    parts: &[ThermalPartInput],
    edges: &[ThermalEdge],
    outputs: &mut [ThermalPartOutput],
) {
    let n = parts.len().min(outputs.len());
    if n == 0 {
        return;
    }

    SCRATCH.with(|cell| {
        let sc = &mut *cell.borrow_mut();
        sc.order_int.clear();
        sc.order_skin.clear();
        sc.local_int.clear();
        sc.local_skin.clear();

        sc.order_int
            .reserve(n.saturating_sub(sc.order_int.capacity()));
        sc.order_skin
            .reserve(n.saturating_sub(sc.order_skin.capacity()));
        sc.local_int.resize(n, 0.0);
        sc.local_skin.resize(n, 0.0);

        for i in 0..n {
            let p = &parts[i];
            let unified_temp = if p.exposed != 0 {
                p.skin_exposed_area_frac * p.skin_temperature
                    + (1.0 - p.skin_exposed_area_frac) * p.skin_unexposed_temperature
            } else {
                p.skin_temperature
            };
            outputs[i] = ThermalPartOutput {
                unified_temp,
                int_conduction_flux: 0.0,
                skin_conduction_flux: 0.0,
                skin_skin_conduction_flux: 0.0,
                skin_internal_conduction_flux: 0.0,
                unexp_skin_internal_conduction_flux: 0.0,
            };
            sc.order_int.push(i);
            sc.order_skin.push(i);
        }

        // Step 1: Internal-to-Internal conduction
        sc.order_int
            .sort_by(|&a, &b| parts[a].temperature.total_cmp(&parts[b].temperature));

        if n >= 2 {
            for v9 in (0..=(n - 2)).rev() {
                let pi = sc.order_int[v9];
                let p = &parts[pi];
                let mut v10 = p.thermal_mass * p.temperature;
                let mut v11 = p.thermal_mass;

                let e_start = (p.edge_start as usize).min(edges.len());
                let e_end = e_start.saturating_add(p.edge_count as usize).min(edges.len());

                for edge in edges[e_start..e_end].iter().rev() {
                    let ri = edge.target as usize;
                    if ri >= n {
                        continue;
                    }
                    let rem = &parts[ri];
                    let delta = rem.temperature - p.temperature;
                    if delta > 0.0 {
                        v10 += rem.thermal_mass * rem.temperature;
                        v11 += rem.thermal_mass;
                        let mut v17 = p.conduction_mult * rem.heat_conductivity;
                        if p.shielded != rem.shielded {
                            v17 *= params.shielded_conduction_factor;
                        }
                        let v18 = edge.contact_area * v17 * delta;
                        sc.local_int[ri] -= v18;
                        sc.local_int[pi] += v18;
                    }
                }

                if sc.local_int[pi] != 0.0 && v11 > 0.0 {
                    let v12 = v10 / v11;
                    let v14 = sc.local_int[pi] * p.thermal_mass_recip;
                    let v15 = p.temperature + v14 - v12;
                    let v13 = clamp_factor(p.temperature, v14, v15);
                    if v15 <= v14 && v15 > 0.0 && v14 > 0.0 {
                        sc.local_int[pi] *= v13;
                    }

                    for edge in edges[e_start..e_end].iter().rev() {
                        let ri = edge.target as usize;
                        if ri >= n {
                            continue;
                        }
                        let rem = &parts[ri];
                        sc.local_int[ri] *= v13;
                        if sc.local_int[ri] < 0.0 {
                            let r_v14 = sc.local_int[ri] * rem.thermal_mass_recip;
                            let r_v15 = rem.temperature + r_v14 - v12;
                            if r_v15 < 0.0 && r_v14 < 0.0 {
                                let v20 = r_v15 * rem.thermal_mass;
                                if sc.local_int[ri] < v20 {
                                    sc.local_int[pi] += v20;
                                    sc.local_int[ri] -= v20;
                                } else {
                                    sc.local_int[pi] += sc.local_int[ri];
                                    sc.local_int[ri] = 0.0;
                                }
                            }
                        }
                        outputs[ri].int_conduction_flux += sc.local_int[ri];
                        sc.local_int[ri] = 0.0;
                    }

                    if sc.local_int[pi] > 0.0 {
                        outputs[pi].int_conduction_flux += sc.local_int[pi];
                    }
                    sc.local_int[pi] = 0.0;
                }
            }
        }

        // Step 2: Skin-Skin, Unexp-Internal, Skin-Internal, and Part-to-Part Skin conduction
        sc.order_skin
            .sort_by(|&a, &b| outputs[a].unified_temp.total_cmp(&outputs[b].unified_temp));

        for v21 in (0..n).rev() {
            let pi = sc.order_skin[v21];
            let p = &parts[pi];
            if p.radiative_area <= 0.0 || p.radiative_area.is_nan() {
                continue;
            }

            let v22 = p.conduction_mult * 0.5;
            let v32 = p.temperature * p.thermal_mass;
            let u_p = outputs[pi].unified_temp;

            if p.exposed != 0 && p.skin_exposed_area_frac < 1.0 {
                // Sub-block A: Skin-to-Skin (exposed <-> unexposed)
                let v23 = p.skin_temperature - p.skin_unexposed_temperature;
                if v23 > 0.001 || v23 < -0.001 {
                    let v25 = v22 * p.skin_skin_transfer;
                    let v35 = -v23 * v25 * p.skin_thermal_mass_recip * p.skin_exposed_mass_mult;
                    let v36 = v23 * v25 * p.skin_thermal_mass_recip * p.skin_unexposed_mass_mult;
                    let v37 = p.skin_temperature + v35 - u_p;
                    let v38 = p.skin_unexposed_temperature + v36 - u_p;
                    let v24 = skin_internal_clamp(v23, v35, v37, v36, v38);
                    outputs[pi].skin_skin_conduction_flux = v25 * v24 * v23;
                }

                // Sub-block B: Unexposed Skin-to-Internal
                let v23 = p.skin_unexposed_temperature - p.temperature;
                if v23 > 0.001 || v23 < -0.001 {
                    let v25 = p.radiative_area
                        * (1.0 - p.skin_exposed_area_frac)
                        * v22
                        * params.skin_internal_conduction_factor
                        * p.skin_internal_conduction_mult;
                    let v39 = p.skin_thermal_mass * (1.0 - p.skin_exposed_area_frac);
                    let denom_b = p.thermal_mass + v39;
                    if denom_b > 0.0 {
                        let v40 = (v32 + p.skin_unexposed_temperature * v39) / denom_b;
                        let v26 = -v23 * v25 * p.skin_thermal_mass_recip * p.skin_unexposed_mass_mult;
                        let v27 = v23 * v25 * p.thermal_mass_recip;
                        let v28 = p.skin_unexposed_temperature + v26 - v40;
                        let v29 = p.temperature + v27 - v40;
                        let v24 = skin_internal_clamp(v23, v26, v28, v27, v29);
                        outputs[pi].unexp_skin_internal_conduction_flux = v25 * v24 * v23;
                    }
                }
            }

            // Sub-block C: Exposed Skin-to-Internal
            {
                let v23 = p.skin_temperature - p.temperature;
                if v23 > 0.001 || v23 < -0.001 {
                    let v25 = p.skin_exposed_area_frac
                        * p.radiative_area
                        * v22
                        * params.skin_internal_conduction_factor
                        * p.skin_internal_conduction_mult;
                    let v41 = p.skin_thermal_mass * p.skin_exposed_area_frac;
                    let denom_c = p.thermal_mass + v41;
                    if denom_c > 0.0 {
                        let v42 = (v32 + p.skin_temperature * v41) / denom_c;
                        let v26 = -v23 * v25 * p.skin_thermal_mass_recip * p.skin_exposed_mass_mult;
                        let v27 = v23 * v25 * p.thermal_mass_recip;
                        let v28 = p.skin_temperature + v26 - v42;
                        let v29 = p.temperature + v27 - v42;
                        let v24 = skin_internal_clamp(v23, v26, v28, v27, v29);
                        outputs[pi].skin_internal_conduction_flux = v25 * v24 * v23;
                    }
                }
            }

            // Sub-block D: Part-to-Part Skin conduction
            if v21 + 1 < n {
                let mut v43 = p.skin_thermal_mass * u_p;
                let mut v44 = p.skin_thermal_mass;

                let e_start = p.edge_start as usize;
                let e_end = (e_start + p.edge_count as usize).min(edges.len());

                for edge in edges[e_start..e_end].iter().rev() {
                    let ri = edge.target as usize;
                    if ri >= n {
                        continue;
                    }
                    let rem = &parts[ri];
                    if p.shielded != rem.shielded {
                        continue;
                    }
                    let u_rem = outputs[ri].unified_temp;
                    let v46 = u_rem - u_p;
                    if v46 <= 0.0 {
                        continue;
                    }
                    if p.skin_temperature
                        >= rem.skin_temperature.max(rem.skin_unexposed_temperature)
                    {
                        continue;
                    }
                    v43 += rem.skin_thermal_mass * u_rem;
                    v44 += rem.skin_thermal_mass;
                    let v47 = v22
                        * rem.heat_conductivity
                        * p.skin_skin_conduction_mult
                        * rem.skin_skin_conduction_mult
                        * params.cache_skin_skin_conduction_factor
                        * edge.contact_area_sqrt
                        * 200.0
                        * v46;
                    sc.local_skin[ri] -= v47;
                    sc.local_skin[pi] += v47;
                }

                if sc.local_skin[pi] != 0.0 && v44 > 0.0 {
                    let v48 = v43 / v44;
                    let v49 = sc.local_skin[pi] * p.skin_thermal_mass_recip;
                    let v50 = u_p + v49 - v48;
                    let v24 = clamp_factor(u_p, v49, v50);
                    if v50 <= v49 && v50 > 0.0 && v49 > 0.0 {
                        sc.local_skin[pi] *= v24;
                    }

                    for edge in edges[e_start..e_end].iter().rev() {
                        let ri = edge.target as usize;
                        if ri >= n {
                            continue;
                        }
                        let rem = &parts[ri];
                        sc.local_skin[ri] *= v24;
                        if sc.local_skin[ri] < 0.0 {
                            let r_v49 = sc.local_skin[ri] * rem.skin_thermal_mass_recip;
                            let r_v50 = outputs[ri].unified_temp + r_v49 - v48;
                            if r_v50 < 0.0 && r_v49 < 0.0 {
                                let v52 = r_v50 * rem.skin_thermal_mass;
                                if sc.local_skin[ri] < v52 {
                                    sc.local_skin[pi] += v52;
                                    sc.local_skin[ri] -= v52;
                                } else {
                                    sc.local_skin[pi] += sc.local_skin[ri];
                                    sc.local_skin[ri] = 0.0;
                                }
                            }
                        }
                        outputs[ri].skin_conduction_flux += sc.local_skin[ri];
                        sc.local_skin[ri] = 0.0;
                    }

                    if sc.local_skin[pi] > 0.0 {
                        outputs[pi].skin_conduction_flux += sc.local_skin[pi];
                    }
                    sc.local_skin[pi] = 0.0;
                }
            }
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn base_part(temp: f64, skin_temp: f64, edge_start: u32, edge_count: u32) -> ThermalPartInput {
        ThermalPartInput {
            temperature: temp,
            skin_temperature: skin_temp,
            skin_unexposed_temperature: skin_temp - 10.0,
            thermal_mass: 100.0,
            thermal_mass_recip: 0.01,
            skin_thermal_mass: 10.0,
            skin_thermal_mass_recip: 0.1,
            radiative_area: 2.0,
            heat_conductivity: 1.0,
            skin_exposed_area_frac: 0.5,
            skin_exposed_mass_mult: 2.0,
            skin_unexposed_mass_mult: 2.0,
            skin_internal_conduction_mult: 1.0,
            skin_skin_conduction_mult: 1.0,
            conduction_mult: 0.02,
            skin_skin_transfer: 0.5,
            edge_start,
            edge_count,
            exposed: 1,
            shielded: 0,
            _pad: [0; 6],
        }
    }

    fn default_params() -> ConductionParams {
        ConductionParams {
            shielded_conduction_factor: 0.01,
            skin_internal_conduction_factor: 0.25,
            cache_skin_skin_conduction_factor: 0.001,
        }
    }

    #[test]
    fn single_part_skin_fluxes_and_zero_radiative_area() {
        let params = default_params();
        let parts = [base_part(300.0, 500.0, 0, 0)];
        let mut out = [ThermalPartOutput::default()];
        solve_conduction(&params, &parts, &[], &mut out);

        assert!((out[0].unified_temp - 495.0).abs() < 1e-12);
        assert_eq!(out[0].int_conduction_flux, 0.0);
        assert!(out[0].skin_skin_conduction_flux > 0.0);
        assert!(out[0].skin_internal_conduction_flux > 0.0);
        assert!(out[0].unexp_skin_internal_conduction_flux > 0.0);

        let mut zero_rad = base_part(300.0, 500.0, 0, 0);
        zero_rad.radiative_area = 0.0;
        solve_conduction(&params, &[zero_rad], &[], &mut out);
        assert_eq!(out[0].skin_skin_conduction_flux, 0.0);
        assert_eq!(out[0].skin_internal_conduction_flux, 0.0);
    }

    #[test]
    fn two_connected_parts_conserve_energy() {
        let params = default_params();
        let parts = [base_part(300.0, 320.0, 0, 1), base_part(600.0, 620.0, 1, 1)];
        let edges = [
            ThermalEdge {
                target: 1,
                _pad: 0,
                contact_area: 1.5,
                contact_area_sqrt: 1.5_f64.sqrt(),
            },
            ThermalEdge {
                target: 0,
                _pad: 0,
                contact_area: 1.5,
                contact_area_sqrt: 1.5_f64.sqrt(),
            },
        ];
        let mut out = [ThermalPartOutput::default(); 2];
        solve_conduction(&params, &parts, &edges, &mut out);

        assert!(out[0].int_conduction_flux > 0.0);
        assert!((out[0].int_conduction_flux + out[1].int_conduction_flux).abs() < 1e-10);
        assert!(out[0].skin_conduction_flux > 0.0);
        assert!((out[0].skin_conduction_flux + out[1].skin_conduction_flux).abs() < 1e-10);
    }

    #[test]
    fn fused_thermal_pass_rk2_and_space_temp_clamp() {
        let params = ThermalPassParams {
            shielded_conduction_factor: 0.01,
            skin_internal_conduction_factor: 0.25,
            cache_skin_skin_conduction_factor: 0.001,
            thermal_convergence_factor: 1.0,
            time_factor: 0.02,
            cache_stefan_boltzman_constant: 5.670_373e-8,
            cache_space_temperature: 4.0,
            conduction_enabled: 1,
            convection_enabled: 1,
            radiation_enabled: 1,
            average_with_previous: 0,
            _pad: [0; 4],
        };

        let mut p0 = ThermalPassPartInput {
            cond: base_part(300.0, 500.0, 0, 1),
            convection_area: 2.0,
            post_shock_ext_temp: 1200.0,
            final_coeff: 500.0,
            brt_exposed: 4.0,
            brt_unexposed: 4.0,
            emiss_scalar: 0.9,
            ..Default::default()
        };
        let p1 = ThermalPassPartInput {
            cond: base_part(310.0, 320.0, 1, 1),
            convection_area: 0.0,
            brt_exposed: 4.0,
            brt_unexposed: 4.0,
            emiss_scalar: 0.9,
            ..Default::default()
        };
        let edges = [
            ThermalEdge {
                target: 1,
                _pad: 0,
                contact_area: 1.0,
                contact_area_sqrt: 1.0,
            },
            ThermalEdge {
                target: 0,
                _pad: 0,
                contact_area: 1.0,
                contact_area_sqrt: 1.0,
            },
        ];

        let mut out = [ThermalPassPartOutput::default(); 2];
        solve_thermal_integration_pass(&params, &[p0, p1], &edges, &mut out);
        assert!(out[0].convection_flux > 0.0);
        assert!(out[0].part_thermal_radiation_flux < 0.0);
        assert!(out[0].skin_temperature > 500.0);

        // Space temperature floor clamp
        p0.cond.temperature = 1.0;
        p0.cond.skin_temperature = 1.0;
        p0.cond.skin_unexposed_temperature = 1.0;
        p0.cond.shielded = 1;
        p0.convection_area = 0.0;
        let mut p_clamp = params;
        p_clamp.conduction_enabled = 0;
        solve_thermal_integration_pass(&p_clamp, &[p0], &[], &mut out[..1]);
        assert_eq!(out[0].temperature, 4.0);
        assert_eq!(out[0].skin_temperature, 4.0);
        assert_eq!(out[0].skin_unexposed_temperature, 4.0);
    }
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalPassParams {
    pub shielded_conduction_factor: f64,
    pub skin_internal_conduction_factor: f64,
    pub cache_skin_skin_conduction_factor: f64,
    pub thermal_convergence_factor: f64,
    pub time_factor: f64,
    pub cache_stefan_boltzman_constant: f64,
    pub cache_space_temperature: f64,
    pub conduction_enabled: u8,
    pub convection_enabled: u8,
    pub radiation_enabled: u8,
    pub average_with_previous: u8,
    pub _pad: [u8; 4],
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalPassPartInput {
    pub cond: ThermalPartInput,
    pub prev_temperature: f64,
    pub prev_skin_temperature: f64,
    pub prev_skin_unexposed_temperature: f64,
    pub thermal_internal_flux_previous: f64,
    pub thermal_skin_flux_previous: f64,
    pub thermal_exposed_flux_previous: f64,
    pub convection_area: f64,
    pub post_shock_ext_temp: f64,
    pub final_coeff: f64,
    pub brt_exposed: f64,
    pub brt_unexposed: f64,
    pub emiss_scalar: f64,
    pub exp_flux: f64,
    pub unexp_flux: f64,
    pub int_conduction_flux: f64,
    pub skin_conduction_flux: f64,
    pub skin_skin_conduction_flux: f64,
    pub skin_internal_conduction_flux: f64,
    pub unexp_skin_internal_conduction_flux: f64,
    pub unified_temp: f64,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalPassPartOutput {
    pub temperature: f64,
    pub skin_temperature: f64,
    pub skin_unexposed_temperature: f64,
    pub prev_temperature: f64,
    pub prev_skin_temperature: f64,
    pub prev_skin_unexposed_temperature: f64,
    pub unified_temp: f64,
    pub int_conduction_flux: f64,
    pub skin_conduction_flux: f64,
    pub skin_skin_conduction_flux: f64,
    pub skin_internal_conduction_flux: f64,
    pub unexp_skin_internal_conduction_flux: f64,
    pub convection_flux: f64,
    pub radiation_flux: f64,
    pub unexp_radiation_flux: f64,
    pub exp_flux: f64,
    pub unexp_flux: f64,
    pub part_skin_to_internal_flux: f64,
    pub part_thermal_conduction_flux: f64,
    pub part_thermal_convection_flux: f64,
    pub part_thermal_radiation_flux: f64,
}

/// Fused `FlightIntegrator.ThermalIntegrationPass(bool averageWithPrevious)` matching IL verbatim.
pub fn solve_thermal_integration_pass(
    params: &ThermalPassParams,
    parts: &[ThermalPassPartInput],
    edges: &[ThermalEdge],
    outputs: &mut [ThermalPassPartOutput],
) {
    let n = parts.len().min(outputs.len());
    if n == 0 {
        return;
    }

    if params.conduction_enabled != 0 {
        let cond_params = ConductionParams {
            shielded_conduction_factor: params.shielded_conduction_factor,
            skin_internal_conduction_factor: params.skin_internal_conduction_factor,
            cache_skin_skin_conduction_factor: params.cache_skin_skin_conduction_factor,
        };
        let (cond_in, cond_out) = SCRATCH.with(|cell| {
            let sc = &mut *cell.borrow_mut();
            sc.pass_cond_in.clear();
            sc.pass_cond_in.extend(parts[..n].iter().map(|p| p.cond));
            sc.pass_cond_out.resize(n, ThermalPartOutput::default());
            (
                std::mem::take(&mut sc.pass_cond_in),
                std::mem::take(&mut sc.pass_cond_out),
            )
        });
        let mut cond_out = cond_out;
        solve_conduction(&cond_params, &cond_in, edges, &mut cond_out);

        for i in 0..n {
            let c = cond_out[i];
            outputs[i].unified_temp = c.unified_temp;
            outputs[i].int_conduction_flux = c.int_conduction_flux;
            outputs[i].skin_conduction_flux = c.skin_conduction_flux;
            outputs[i].skin_skin_conduction_flux = c.skin_skin_conduction_flux;
            outputs[i].skin_internal_conduction_flux = c.skin_internal_conduction_flux;
            outputs[i].unexp_skin_internal_conduction_flux = c.unexp_skin_internal_conduction_flux;
        }

        SCRATCH.with(|cell| {
            let sc = &mut *cell.borrow_mut();
            sc.pass_cond_in = cond_in;
            sc.pass_cond_out = cond_out;
        });
    } else {
        for i in 0..n {
            let p = &parts[i];
            outputs[i].unified_temp = p.unified_temp;
            outputs[i].int_conduction_flux = p.int_conduction_flux;
            outputs[i].skin_conduction_flux = p.skin_conduction_flux;
            outputs[i].skin_skin_conduction_flux = p.skin_skin_conduction_flux;
            outputs[i].skin_internal_conduction_flux = p.skin_internal_conduction_flux;
            outputs[i].unexp_skin_internal_conduction_flux = p.unexp_skin_internal_conduction_flux;
        }
    }

    let tcf = params.thermal_convergence_factor;
    let tf = params.time_factor;
    let sb = params.cache_stefan_boltzman_constant;
    let space_temp = params.cache_space_temperature;
    let conv_enabled = params.convection_enabled != 0;
    let rad_enabled = params.radiation_enabled != 0;
    let avg_prev = params.average_with_previous != 0;

    for i in (0..n).rev() {
        let p = &parts[i];
        let o = &mut outputs[i];

        let mut temp = p.cond.temperature;
        let mut skin_temp = p.cond.skin_temperature;
        let mut skin_unexp_temp = p.cond.skin_unexposed_temperature;

        let (prev_temp, prev_skin_temp, prev_skin_unexp_temp) = if !avg_prev {
            (temp, skin_temp, skin_unexp_temp)
        } else {
            (
                p.prev_temperature,
                p.prev_skin_temperature,
                p.prev_skin_unexposed_temperature,
            )
        };

        let mut conv_flux = 0.0_f64;
        let mut rad_flux = 0.0_f64;
        let mut unexp_rad_flux = 0.0_f64;
        let mut exp_flux = p.exp_flux;
        let mut unexp_flux = p.unexp_flux;

        if conv_enabled && p.convection_area > 0.0 {
            conv_flux = (p.post_shock_ext_temp - skin_temp) * p.final_coeff;
        }

        if rad_enabled && p.cond.shielded == 0 {
            let exp_area = p.cond.radiative_area * p.cond.skin_exposed_area_frac;
            let unexp_area = p.cond.radiative_area * (1.0 - p.cond.skin_exposed_area_frac);

            if skin_unexp_temp > 0.0 && unexp_area > 0.0 {
                let mut b = p.brt_unexposed;
                b *= b;
                b *= b;
                let mut s = skin_unexp_temp;
                s *= s;
                s *= s;
                unexp_flux -= (s - b) * sb * p.emiss_scalar * unexp_area;
            }
            if skin_temp > 0.0 && exp_area > 0.0 {
                let mut b = p.brt_exposed;
                b *= b;
                b *= b;
                let mut s = skin_temp;
                s *= s;
                s *= s;
                exp_flux -= (s - b) * sb * p.emiss_scalar * exp_area;
            }
            rad_flux += exp_flux;
            unexp_rad_flux += unexp_flux;
        }

        let exp_mass_factor = p.cond.skin_thermal_mass_recip * p.cond.skin_exposed_mass_mult * tf;
        let unexp_mass_factor = if p.cond.skin_exposed_area_frac < 1.0 {
            p.cond.skin_thermal_mass_recip * p.cond.skin_unexposed_mass_mult * tf
        } else {
            0.0
        };
        let part_mass_factor = p.cond.thermal_mass_recip * tf;

        temp += p.thermal_internal_flux_previous * part_mass_factor;

        let skin_delta = p.thermal_skin_flux_previous * p.cond.skin_thermal_mass_recip * tf;
        if p.cond.skin_exposed_area_frac > 0.0 {
            skin_temp += skin_delta;
        }
        if p.cond.skin_exposed_area_frac < 1.0 {
            skin_unexp_temp += skin_delta;
        }

        if p.cond.skin_exposed_area_frac > 0.0 {
            skin_temp += p.thermal_exposed_flux_previous * exp_mass_factor;
        } else {
            skin_unexp_temp += p.thermal_exposed_flux_previous * unexp_mass_factor;
        }

        let skin_to_internal =
            (o.skin_internal_conduction_flux + o.unexp_skin_internal_conduction_flux) * tcf;
        let thermal_cond_flux = o.int_conduction_flux * tcf;

        temp += (thermal_cond_flux + skin_to_internal) * part_mass_factor;
        skin_temp += (o.skin_conduction_flux * p.cond.skin_exposed_area_frac
            - o.skin_skin_conduction_flux
            - o.skin_internal_conduction_flux)
            * exp_mass_factor
            * tcf;
        skin_unexp_temp += (o.skin_conduction_flux * (1.0 - p.cond.skin_exposed_area_frac)
            + o.skin_skin_conduction_flux
            - o.unexp_skin_internal_conduction_flux)
            * unexp_mass_factor
            * tcf;

        let thermal_conv_flux = conv_flux * tcf;
        skin_temp += thermal_conv_flux * exp_mass_factor;
        skin_temp += rad_flux * exp_mass_factor;
        skin_unexp_temp += unexp_rad_flux * unexp_mass_factor;
        let thermal_rad_flux = rad_flux + unexp_rad_flux;

        if temp.is_nan() {
            temp = prev_temp;
        }
        if skin_temp.is_nan() {
            skin_temp = prev_skin_temp;
        }
        if skin_unexp_temp.is_nan() {
            skin_unexp_temp = prev_skin_unexp_temp;
        }

        if avg_prev {
            temp = (prev_temp + temp) * 0.5;
            skin_temp = (skin_temp + prev_skin_temp) * 0.5;
            skin_unexp_temp = (skin_unexp_temp + prev_skin_unexp_temp) * 0.5;
        }

        if temp < space_temp {
            temp = space_temp;
        }
        if skin_temp < space_temp {
            skin_temp = space_temp;
        }
        if skin_unexp_temp < space_temp {
            skin_unexp_temp = space_temp;
        }

        o.temperature = temp;
        o.skin_temperature = skin_temp;
        o.skin_unexposed_temperature = skin_unexp_temp;
        o.prev_temperature = prev_temp;
        o.prev_skin_temperature = prev_skin_temp;
        o.prev_skin_unexposed_temperature = prev_skin_unexp_temp;
        o.convection_flux = conv_flux;
        o.radiation_flux = rad_flux;
        o.unexp_radiation_flux = unexp_rad_flux;
        o.exp_flux = exp_flux;
        o.unexp_flux = unexp_flux;
        o.part_skin_to_internal_flux = skin_to_internal;
        o.part_thermal_conduction_flux = thermal_cond_flux;
        o.part_thermal_convection_flux = thermal_conv_flux;
        o.part_thermal_radiation_flux = thermal_rad_flux;
    }
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalFullParams {
    pub shielded_conduction_factor: f64,
    pub skin_internal_conduction_factor: f64,
    pub cache_skin_skin_conduction_factor: f64,
    pub thermal_convergence_factor: f64,
    pub cache_stefan_boltzman_constant: f64,
    pub cache_space_temperature: f64,
    pub f_time_since_thermo: f64,
    pub f_time_since_thermo_recip: f64,
    pub cache_conduction_factor: f64,
    pub cache_radiation_factor: f64,
    pub cache_full_convection_area_min: f64,
    pub cache_full_to_cross_section_lerp_start: f64,
    pub cache_full_to_cross_section_lerp_end: f64,
    pub mach: f64,
    pub atmospheric_temperature: f64,
    pub external_temperature: f64,
    pub convective_coefficient: f64,
    pub pseudo_reynolds: f64,
    pub cache_turbulent_convection_start: f64,
    pub cache_turbulent_convection_end: f64,
    pub cache_turbulent_convection_mult: f64,
    pub pseudo_re_lerp_time_mult: f64,
    pub body_emissive_flux: f64,
    pub body_albedo_flux: f64,
    pub background_radiation_temp: f64,
    pub background_radiation_temp_exposed: f64,
    pub solar_flux: f64,
    pub density_thermal_lerp: f64,
    pub time_factor: f64,
    pub sun_x: f32,
    pub sun_y: f32,
    pub sun_z: f32,
    pub neg_up_x: f32,
    pub neg_up_y: f32,
    pub neg_up_z: f32,
    pub nvel_x: f32,
    pub nvel_y: f32,
    pub nvel_z: f32,
    pub passes: u32,
    pub conduction_enabled: u8,
    pub convection_enabled: u8,
    pub radiation_enabled: u8,
    pub direct_sunlight: u8,
    pub do_rk2: u8,
    pub _pad0: u8,
    pub _pad1: u8,
    pub _pad2: u8,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalFullPartInput {
    pub temperature: f64,
    pub skin_temperature: f64,
    pub skin_unexposed_temperature: f64,
    pub thermal_mass: f64,
    pub thermal_mass_recip: f64,
    pub skin_thermal_mass: f64,
    pub skin_thermal_mass_recip: f64,
    pub radiative_area: f64,
    pub exposed_area: f64,
    pub atm_density: f64,
    pub heat_conductivity: f64,
    pub heat_convective_constant: f64,
    pub emissive_constant: f64,
    pub absorptive_constant: f64,
    pub skin_exposed_area_frac: f64,
    pub skin_exposed_area: f64,
    pub skin_exposed_mass_mult: f64,
    pub skin_unexposed_mass_mult: f64,
    pub skin_internal_conduction_mult: f64,
    pub skin_skin_conduction_mult: f64,
    pub convection_area_multiplier: f64,
    pub convection_temp_multiplier: f64,
    pub convection_coeff_multiplier: f64,
    pub sun_area_multiplier: f64,
    pub body_area_multiplier: f64,
    pub thermal_internal_flux: f64,
    pub thermal_skin_flux: f64,
    pub thermal_exposed_flux: f64,
    pub drag_coeff: f32,
    pub qx: f32,
    pub qy: f32,
    pub qz: f32,
    pub qw: f32,
    pub area_occluded: [f32; 6],
    pub edge_start: u32,
    pub edge_count: u32,
    pub exposed: u8,
    pub shielded: u8,
    pub drag_none: u8,
    pub _pad: [u8; 5],
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct ThermalFullPartOutput {
    pub temperature: f64,
    pub skin_temperature: f64,
    pub skin_unexposed_temperature: f64,
    pub prev_temperature: f64,
    pub prev_skin_temperature: f64,
    pub prev_skin_unexposed_temperature: f64,
    pub skin_exposed_area_frac: f64,
    pub skin_exposed_area: f64,
    pub skin_exposed_mass_mult: f64,
    pub skin_unexposed_mass_mult: f64,
    pub rad_area_recip: f64,
    pub convection_area: f64,
    pub conduction_mult: f64,
    pub skin_skin_transfer: f64,
    pub post_shock_ext_temp: f64,
    pub final_coeff: f64,
    pub part_pseudo_re: f64,
    pub emiss_scalar: f64,
    pub absorb_scalar: f64,
    pub sun_flux: f64,
    pub body_flux: f64,
    pub brt_unexposed: f64,
    pub brt_exposed: f64,
    pub exp_flux: f64,
    pub unexp_flux: f64,
    pub unified_temp: f64,
    pub int_conduction_flux: f64,
    pub skin_conduction_flux: f64,
    pub skin_skin_conduction_flux: f64,
    pub skin_internal_conduction_flux: f64,
    pub unexp_skin_internal_conduction_flux: f64,
    pub convection_flux: f64,
    pub radiation_flux: f64,
    pub unexp_radiation_flux: f64,
    pub thermal_internal_flux_previous: f64,
    pub thermal_skin_flux_previous: f64,
    pub thermal_exposed_flux_previous: f64,
    pub part_skin_to_internal_flux: f64,
    pub part_thermal_conduction_flux: f64,
    pub part_thermal_convection_flux: f64,
    pub part_thermal_radiation_flux: f64,
    pub exposed: u8,
    pub _pad: [u8; 7],
}

#[inline(always)]
fn util_lerp(a: f64, b: f64, t: f64) -> f64 {
    let c = t.clamp(0.0, 1.0);
    (1.0 - c) * a + c * b
}

#[inline(always)]
fn util_lerp_unclamped(a: f64, b: f64, t: f64) -> f64 {
    (1.0 - t) * a + t * b
}

#[inline(always)]
fn quat_inv_mul_vec(qx: f32, qy: f32, qz: f32, qw: f32, vx: f32, vy: f32, vz: f32) -> [f32; 3] {
    // Inverse of unit quaternion is (-qx, -qy, -qz, qw).
    let ix = -qx;
    let iy = -qy;
    let iz = -qz;
    let x = ix * 2.0;
    let y = iy * 2.0;
    let z = iz * 2.0;
    let xx = ix * x;
    let yy = iy * y;
    let zz = iz * z;
    let xy = ix * y;
    let xz = ix * z;
    let yz = iy * z;
    let wx = qw * x;
    let wy = qw * y;
    let wz = qw * z;
    [
        (1.0 - (yy + zz)) * vx + (xy - wz) * vy + (xz + wy) * vz,
        (xy + wz) * vx + (1.0 - (xx + zz)) * vy + (yz - wx) * vz,
        (xz - wy) * vx + (yz + wx) * vy + (1.0 - (xx + yy)) * vz,
    ]
}

#[inline(always)]
fn cube_area_dir(local: [f32; 3], a: &[f32; 6]) -> f32 {
    let mut sum = 0.0_f32;
    if local[0] > 0.0 {
        sum += a[0] * local[0];
    } else if local[0] < 0.0 {
        sum += a[1] * -local[0];
    }
    if local[1] > 0.0 {
        sum += a[2] * local[1];
    } else if local[1] < 0.0 {
        sum += a[3] * -local[1];
    }
    if local[2] > 0.0 {
        sum += a[4] * local[2];
    } else if local[2] < 0.0 {
        sum += a[5] * -local[2];
    }
    sum
}

/// Fuses `FlightIntegrator.UpdateThermodynamics` (SetSkinProperties + Precalc* + flux rollover + all RK2 passes).
pub fn solve_thermal_full_step(
    params: &ThermalFullParams,
    parts: &[ThermalFullPartInput],
    edges: &[ThermalEdge],
    outputs: &mut [ThermalFullPartOutput],
) {
    let n = parts.len().min(outputs.len());
    if n == 0 {
        return;
    }

    let (mut pass_in, mut pass_out) = SCRATCH.with(|cell| {
        let sc = &mut *cell.borrow_mut();
        sc.full_pass_in.resize(n, ThermalPassPartInput::default());
        sc.full_pass_out.resize(n, ThermalPassPartOutput::default());
        (
            std::mem::take(&mut sc.full_pass_in),
            std::mem::take(&mut sc.full_pass_out),
        )
    });

    let rad_factor_scaled = params.cache_radiation_factor * 0.001;
    let body_flux_raw = params.body_emissive_flux + params.body_albedo_flux;
    let sun_dot_nvel = (params.sun_x * params.nvel_x
        + params.sun_y * params.nvel_y
        + params.sun_z * params.nvel_z) as f64;
    let neg_up_dot_nvel = params.neg_up_x * params.nvel_x
        + params.neg_up_y * params.nvel_y
        + params.neg_up_z * params.nvel_z;
    let lerp_den =
        params.cache_full_to_cross_section_lerp_end - params.cache_full_to_cross_section_lerp_start;
    let mach_lerp_t = -params.cache_full_convection_area_min
        + (params.mach - params.cache_full_to_cross_section_lerp_start) / lerp_den;

    // Phase 1: Precalc loop (reverse order matching UpdateThermodynamics IL).
    for i in (0..n).rev() {
        let p = &parts[i];
        let o = &mut outputs[i];

        let temp = p.temperature;
        let mut skin_temp = p.skin_temperature;
        let mut skin_unexp_temp = p.skin_unexposed_temperature;
        let mut exposed = p.exposed != 0;
        let mut skin_exposed_area_frac = p.skin_exposed_area_frac;
        let skin_exposed_area;
        let skin_exposed_mass_mult;
        let skin_unexposed_mass_mult;

        // --- SetSkinProperties ---
        if skin_unexp_temp < params.cache_space_temperature {
            skin_unexp_temp = skin_temp;
        }
        let rad_area_clamped = p.radiative_area.max(0.001);
        let mut rad_area_recip = 1.0 / rad_area_clamped;
        if rad_area_clamped == 0.0 {
            rad_area_recip = 1.0;
        }

        let mut is_conv_exposed = false;
        let mut new_frac = 1.0_f64;
        let mut conv_area = 0.0_f64;

        if p.shielded == 0 && p.atm_density > 0.0 {
            conv_area = util_lerp(rad_area_clamped, p.exposed_area, mach_lerp_t)
                * p.convection_area_multiplier;
            let ratio = conv_area * rad_area_recip;
            if ratio >= 0.999 || ratio.is_nan() {
                new_frac = 1.0;
                is_conv_exposed = true;
            } else if ratio > 0.001 {
                new_frac = ratio;
                is_conv_exposed = true;
            } else {
                new_frac = 0.0;
            }
        }

        if is_conv_exposed {
            if !exposed || new_frac == 1.0 {
                skin_unexp_temp = skin_temp;
                exposed = true;
            }
            skin_exposed_mass_mult = 1.0 / new_frac;
            skin_unexposed_mass_mult = if new_frac < 1.0 {
                1.0 / (1.0 - new_frac)
            } else {
                0.0
            };

            if skin_exposed_area_frac != new_frac
                && skin_unexp_temp != skin_temp
                && skin_exposed_area_frac > 0.0
                && skin_exposed_area_frac < 1.0
                && new_frac < 1.0
            {
                let old_unexp = 1.0 - skin_exposed_area_frac;
                let e_exp = skin_temp * skin_exposed_area_frac * p.skin_thermal_mass;
                let e_unexp = skin_unexp_temp * old_unexp * p.skin_thermal_mass;
                let d_frac = new_frac - skin_exposed_area_frac;
                let transfer = if d_frac > 0.0 {
                    (d_frac / old_unexp) * e_unexp
                } else {
                    (d_frac / skin_exposed_area_frac) * e_exp
                };
                skin_temp = (e_exp + transfer) * skin_exposed_mass_mult * p.skin_thermal_mass_recip;
                skin_unexp_temp =
                    (e_unexp - transfer) * skin_unexposed_mass_mult * p.skin_thermal_mass_recip;
            }
            skin_exposed_area_frac = new_frac;
            skin_exposed_area = new_frac * rad_area_clamped;
        } else {
            if exposed {
                skin_temp = skin_exposed_area_frac * skin_temp
                    + (1.0 - skin_exposed_area_frac) * skin_unexp_temp;
                skin_unexp_temp = 0.0;
            }
            exposed = false;
            skin_unexposed_mass_mult = 0.0;
            skin_exposed_area = 0.0;
            conv_area = 0.0;
            skin_exposed_mass_mult = 1.0;
            skin_exposed_area_frac = 1.0;
        }

        // --- PrecalcConduction ---
        let conduction_mult = params.cache_conduction_factor * 10.0 * p.heat_conductivity;
        let skin_skin_transfer = p.skin_skin_conduction_mult
            * params.cache_skin_skin_conduction_factor
            * skin_exposed_area_frac.min(1.0 - skin_exposed_area_frac)
            * 2.0
            * p.radiative_area.max(0.0).sqrt();

        // --- PrecalcConvection ---
        let mut post_shock_ext_temp = 0.0_f64;
        let mut final_coeff = 0.0_f64;
        let mut part_pseudo_re = 0.0_f64;
        if conv_area > 0.0 {
            post_shock_ext_temp = util_lerp_unclamped(
                params.atmospheric_temperature,
                params.external_temperature,
                p.convection_temp_multiplier,
            );
            final_coeff = params.convective_coefficient
                * conv_area
                * 0.001
                * p.heat_convective_constant
                * p.convection_coeff_multiplier;
            part_pseudo_re = params.pseudo_reynolds * p.drag_coeff as f64;
            if part_pseudo_re > params.cache_turbulent_convection_start {
                if part_pseudo_re > params.cache_turbulent_convection_end {
                    final_coeff *= params.cache_turbulent_convection_mult;
                } else {
                    final_coeff *= util_lerp_unclamped(
                        1.0,
                        params.cache_turbulent_convection_mult,
                        (part_pseudo_re - params.cache_turbulent_convection_start)
                            * params.pseudo_re_lerp_time_mult,
                    );
                }
            }
            final_coeff = final_coeff.min(p.skin_thermal_mass * skin_exposed_area_frac);
        }

        // --- PrecalcRadiation ---
        let emiss_scalar = p.emissive_constant * rad_factor_scaled;
        let absorb_scalar = p.absorptive_constant * rad_factor_scaled;
        let mut sun_flux = 0.0_f64;
        let mut body_flux = body_flux_raw;
        let unexp_area = p.radiative_area * (1.0 - skin_exposed_area_frac);
        let mut exp_flux = 0.0_f64;
        let mut unexp_flux = 0.0_f64;
        let brt_unexposed = params.background_radiation_temp;
        let brt_exposed = util_lerp(
            params.background_radiation_temp,
            params.background_radiation_temp_exposed,
            p.convection_temp_multiplier,
        );

        if p.shielded == 0 {
            if params.direct_sunlight != 0 && p.drag_none == 0 {
                let local_sun = quat_inv_mul_vec(
                    p.qx,
                    p.qy,
                    p.qz,
                    p.qw,
                    params.sun_x,
                    params.sun_y,
                    params.sun_z,
                );
                let sun_area =
                    cube_area_dir(local_sun, &p.area_occluded) as f64 * p.sun_area_multiplier;
                if sun_area > 0.0 {
                    sun_flux = absorb_scalar * params.solar_flux;
                    if exposed {
                        let frac = (sun_dot_nvel + 1.0) * 0.5;
                        let ea = sun_area.min(skin_exposed_area * frac);
                        let ua = (sun_area - ea).min(unexp_area * (1.0 - frac));
                        exp_flux += sun_flux * ea;
                        unexp_flux += sun_flux * ua;
                    } else {
                        exp_flux += sun_flux * sun_area;
                    }
                }
            }
            if body_flux > 0.0 && p.drag_none == 0 {
                let local_body = quat_inv_mul_vec(
                    p.qx,
                    p.qy,
                    p.qz,
                    p.qw,
                    params.neg_up_x,
                    params.neg_up_y,
                    params.neg_up_z,
                );
                let body_area =
                    cube_area_dir(local_body, &p.area_occluded) as f64 * p.body_area_multiplier;
                if body_area > 0.0 {
                    body_flux =
                        util_lerp(0.0, body_flux, params.density_thermal_lerp) * absorb_scalar;
                    if exposed {
                        let frac = ((neg_up_dot_nvel + 1.0_f32) * 0.5_f32) as f64;
                        let ea = body_area.min(skin_exposed_area * frac);
                        let ua = (body_area - ea).min(unexp_area * (1.0 - frac));
                        exp_flux += body_flux * ea;
                        unexp_flux += body_flux * ua;
                    } else {
                        exp_flux += body_flux * body_area;
                    }
                }
            }
        }

        // Flux rollover
        let t_int_prev = p.thermal_internal_flux * params.f_time_since_thermo_recip;
        let t_skin_prev = p.thermal_skin_flux * params.f_time_since_thermo_recip;
        let t_exp_prev = p.thermal_exposed_flux * params.f_time_since_thermo_recip;

        o.skin_exposed_area_frac = skin_exposed_area_frac;
        o.skin_exposed_area = skin_exposed_area;
        o.skin_exposed_mass_mult = skin_exposed_mass_mult;
        o.skin_unexposed_mass_mult = skin_unexposed_mass_mult;
        o.rad_area_recip = rad_area_recip;
        o.convection_area = conv_area;
        o.conduction_mult = conduction_mult;
        o.skin_skin_transfer = skin_skin_transfer;
        o.post_shock_ext_temp = post_shock_ext_temp;
        o.final_coeff = final_coeff;
        o.part_pseudo_re = part_pseudo_re;
        o.emiss_scalar = emiss_scalar;
        o.absorb_scalar = absorb_scalar;
        o.sun_flux = sun_flux;
        o.body_flux = body_flux;
        o.brt_unexposed = brt_unexposed;
        o.brt_exposed = brt_exposed;
        o.thermal_internal_flux_previous = t_int_prev;
        o.thermal_skin_flux_previous = t_skin_prev;
        o.thermal_exposed_flux_previous = t_exp_prev;
        o.exposed = if exposed { 1 } else { 0 };

        pass_in[i] = ThermalPassPartInput {
            cond: ThermalPartInput {
                temperature: temp,
                skin_temperature: skin_temp,
                skin_unexposed_temperature: skin_unexp_temp,
                thermal_mass: p.thermal_mass,
                thermal_mass_recip: p.thermal_mass_recip,
                skin_thermal_mass: p.skin_thermal_mass,
                skin_thermal_mass_recip: p.skin_thermal_mass_recip,
                radiative_area: p.radiative_area,
                heat_conductivity: p.heat_conductivity,
                skin_exposed_area_frac,
                skin_exposed_mass_mult,
                skin_unexposed_mass_mult,
                skin_internal_conduction_mult: p.skin_internal_conduction_mult,
                skin_skin_conduction_mult: p.skin_skin_conduction_mult,
                conduction_mult,
                skin_skin_transfer,
                edge_start: p.edge_start,
                edge_count: p.edge_count,
                exposed: o.exposed,
                shielded: p.shielded,
                _pad: [0; 6],
            },
            prev_temperature: temp,
            prev_skin_temperature: skin_temp,
            prev_skin_unexposed_temperature: skin_unexp_temp,
            thermal_internal_flux_previous: t_int_prev,
            thermal_skin_flux_previous: t_skin_prev,
            thermal_exposed_flux_previous: t_exp_prev,
            convection_area: conv_area,
            post_shock_ext_temp,
            final_coeff,
            brt_exposed,
            brt_unexposed,
            emiss_scalar,
            exp_flux,
            unexp_flux,
            int_conduction_flux: 0.0,
            skin_conduction_flux: 0.0,
            skin_skin_conduction_flux: 0.0,
            skin_internal_conduction_flux: 0.0,
            unexp_skin_internal_conduction_flux: 0.0,
            unified_temp: 0.0,
        };
    }

    // Phase 2: RK2 integration passes inside Rust.
    let mut pass_params = ThermalPassParams {
        shielded_conduction_factor: params.shielded_conduction_factor,
        skin_internal_conduction_factor: params.skin_internal_conduction_factor,
        cache_skin_skin_conduction_factor: params.cache_skin_skin_conduction_factor,
        thermal_convergence_factor: params.thermal_convergence_factor,
        time_factor: params.time_factor,
        cache_stefan_boltzman_constant: params.cache_stefan_boltzman_constant,
        cache_space_temperature: params.cache_space_temperature,
        conduction_enabled: params.conduction_enabled,
        convection_enabled: params.convection_enabled,
        radiation_enabled: params.radiation_enabled,
        average_with_previous: 0,
        _pad: [0; 4],
    };

    let num_passes = if params.do_rk2 != 0 {
        params.passes.max(1)
    } else {
        1
    };

    for _ in 0..num_passes {
        pass_params.average_with_previous = 0;
        solve_thermal_integration_pass(&pass_params, &pass_in, edges, &mut pass_out);
        for i in 0..n {
            let po = &pass_out[i];
            let pi = &mut pass_in[i];
            pi.cond.temperature = po.temperature;
            pi.cond.skin_temperature = po.skin_temperature;
            pi.cond.skin_unexposed_temperature = po.skin_unexposed_temperature;
            pi.prev_temperature = po.prev_temperature;
            pi.prev_skin_temperature = po.prev_skin_temperature;
            pi.prev_skin_unexposed_temperature = po.prev_skin_unexposed_temperature;
            pi.exp_flux = po.exp_flux;
            pi.unexp_flux = po.unexp_flux;
        }

        if params.do_rk2 != 0 {
            pass_params.average_with_previous = 1;
            solve_thermal_integration_pass(&pass_params, &pass_in, edges, &mut pass_out);
            for i in 0..n {
                let po = &pass_out[i];
                let pi = &mut pass_in[i];
                pi.cond.temperature = po.temperature;
                pi.cond.skin_temperature = po.skin_temperature;
                pi.cond.skin_unexposed_temperature = po.skin_unexposed_temperature;
                pi.exp_flux = po.exp_flux;
                pi.unexp_flux = po.unexp_flux;
            }
        }
    }

    for i in 0..n {
        let po = &pass_out[i];
        let o = &mut outputs[i];
        o.temperature = po.temperature;
        o.skin_temperature = po.skin_temperature;
        o.skin_unexposed_temperature = po.skin_unexposed_temperature;
        o.prev_temperature = po.prev_temperature;
        o.prev_skin_temperature = po.prev_skin_temperature;
        o.prev_skin_unexposed_temperature = po.prev_skin_unexposed_temperature;
        o.exp_flux = po.exp_flux;
        o.unexp_flux = po.unexp_flux;
        o.unified_temp = po.unified_temp;
        o.int_conduction_flux = po.int_conduction_flux;
        o.skin_conduction_flux = po.skin_conduction_flux;
        o.skin_skin_conduction_flux = po.skin_skin_conduction_flux;
        o.skin_internal_conduction_flux = po.skin_internal_conduction_flux;
        o.unexp_skin_internal_conduction_flux = po.unexp_skin_internal_conduction_flux;
        o.convection_flux = po.convection_flux;
        o.radiation_flux = po.radiation_flux;
        o.unexp_radiation_flux = po.unexp_radiation_flux;
        o.part_skin_to_internal_flux = po.part_skin_to_internal_flux;
        o.part_thermal_conduction_flux = po.part_thermal_conduction_flux;
        o.part_thermal_convection_flux = po.part_thermal_convection_flux;
        o.part_thermal_radiation_flux = po.part_thermal_radiation_flux;
    }

    SCRATCH.with(|cell| {
        let sc = &mut *cell.borrow_mut();
        sc.full_pass_in = pass_in;
        sc.full_pass_out = pass_out;
    });
}
