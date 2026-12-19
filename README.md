# KSP Forever

[![CI](https://github.com/d4rknovv-wq/KSPForever/actions/workflows/ci.yml/badge.svg)](https://github.com/d4rknovv-wq/KSPForever/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/d4rknovv-wq/KSPForever?label=Release)](https://github.com/d4rknovv-wq/KSPForever/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**Native Rust launcher, Rust CPU engine accelerator, and modern GPU upscaling & Frame Generation suite (DLSS 4 / 4.5, FSR 3.1 / 4, Frame Generation, Reflex) for Kerbal Space Program 1.12.5 x64.**

> **[Download Latest Release (v1.0.0)](https://github.com/d4rknovv-wq/KSPForever/releases/latest)** — includes `KSPForever-v1.0.0-win64.zip` and `SHA256SUMS.txt`.

---

## Features

### 1. Rust CPU Engine Acceleration (`KspRustAccel`)
14 hot stock KSP subsystems are accelerated in native Rust (`ksp_rust_accel.native`) with Harmony hooks preserving mod compatibility:
- **ConfigNode** — fast config parsing during startup.
- **DragCube / DragSetup** — accelerated aerodynamic cube evaluation.
- **Aero / Buoyancy** — multithreaded aerodynamics and buoyancy calculations.
- **Occlusion / OccConvection** — solar and shock convection occlusion (eliminating stock O(N²) bottlenecks).
- **Conduction / ThermalPass / ThermoFull** — batched thermal integration (RK2) in a single FFI call.
- **Orbit** — `f64` Keplerian orbit solver.
- **MassStats / VesselStats** — vessel mass, resource, and physics stats.
- **PQS** — terrain normal evaluation.
- **Boehm GC tuning** (`GcHeapPaddingMb`, `GcIncrementalSliceMs`) to reduce micro-stutters.

### 2. Modern Upscaling & Anti-Aliasing (`ksp_gfx_d3d11.dll`)
- **NVIDIA DLSS 4 / 4.5 Transformer** — selectable models `Auto / E / F / J / K / L / M` (default: **`M`**) with automatic negative `MipMap LOD Bias` and `AutoExposure`.
- **AMD FSR 3.1 / 4** — temporal upscaling powered by AMD FidelityFX SDK.
- **TAAU v2** — built-in temporal anti-aliasing (Karis + Catmull-Rom + RCAS).
- **FSR 1** — lightweight spatial upscaling and sharpening filter.
- Quality presets: **Native AA (100%)**, **Ultra Quality (77%)**, **Quality (67%)**, **Balanced (59%)**, **Performance (50%)**.
- Adjustable **RCAS Sharpness**.
- **NVIDIA Reflex** (`Off / On / On + Boost`).

### 3. DX11 → DX12 Frame Generation (`dxgi.dll` + `ksp_fg_dx12.dll`)
- **NVIDIA DLSS-G** (Streamline SDK) with direct **NVAPI DRS** preset selection **`A / B / C`** (default: **`B`** — cleaner HUD & temporal stability):
  - **A** — baseline frame generation model (balanced).
  - **B** — cleaner HUD and better stability (less ghosting & text shimmer).
  - **C** — fastest generation with lower latency (lighter optical flow).
- **FSR FG** — smooth frame generation with ghosting protection and sharp HUD preservation.
- **Multi-FG** — frame multipliers **`×2, ×3, ×4, ×5, ×6`**.

### 4. In-Game Overlay (`Alt+F11`)
- Built-in **EN / RU** language switch (default: **English**).
- Quick presets (**Max Clarity**, **Balanced**, **Max FPS**).
- Live controls for upscaler, DLSS model (`Auto / E / F / J / K / L / M`), DLSS-G preset (`A / B / C`), frame multiplier, sharpness, and NVIDIA Reflex.
- **CPU Acceleration** profiler tab with live timings and `ksp_rust_profile.csv` export.

### 5. Native Launcher (`KSPForever.exe`)
- Built in **Rust (`egui` / `eframe`)** — lightweight native Windows binary with no Electron or .NET runtime.
- Instant **`EN | RU`** language switcher (default: **English**), persisted in `KspRustAccel.cfg`.
- Unified management for graphics presets, mods & profiles (`GameData_Disabled`), save ZIP backups & restore, ModuleManager cache clearing, and `KSP.log` diagnostics.
- Automatically writes the selected DLSS-G preset (`A / B / C`) into the NVIDIA driver profile for `KSP_x64.exe` before launching.

---

## Benchmarks & Parity Verification

All accelerated subsystems are verified against the stock C# reference implementations using **`KspRustBench`** (exact parity checks + microbenchmarks) and **33 automated Rust unit tests** (`cargo test --workspace`).

### `KspRustBench` — Stock C# vs Rust (`.NET 10` JIT vs native Rust)

| Subsystem | Parity Test Samples | Max Error | Mismatches | Stock C# | Rust FFI | Speedup |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: |
| **Occlusion (Solar, small)** | 1,000 vessels (104,193 parts) | `4.40e-6` | `0` | 157.55 ms | 11.79 ms | **13.36×** |
| **PQS Normals** | 256 verts, 450 tris × 20,000 | `3.91e-7` | `0` | 1,027.49 ms | 90.28 ms | **11.38×** |
| **VesselStats** | 500 vessels (100 parts × 20,000) | `2.06e-6` | `0` | 512.47 ms | 55.09 ms | **9.30×** |
| **Occlusion (Solar, large)** | 1,000 vessels (104,193 parts) | `4.40e-6` | `0` | 196.26 ms | 25.28 ms | **7.76×** |
| **Occ.Convection** | 500 vessels (53,057 parts) | `2.46e-6` | `0` | 346.06 ms | 57.00 ms | **6.07×** |
| **AeroStats (DragSetup)** | 500 vessels (52,035 parts) | `5.93e-7` | `0` | 49.72 ms | 10.75 ms | **4.63×** |
| **ThermalIntegrationPass** | 1,000 vessels (100,949 parts × 2 RK2) | `0.00e+0` | `0` | 330.21 ms | 78.43 ms | **4.21×** |
| **UpdateThermodynamics** | 500 vessels (40,054 parts) | `0.00e+0` | `0` | 294.24 ms | 73.18 ms | **4.02×** |
| **Conduction** | 2,000 vessels (204,697 parts) | `0.00e+0` | `0` | 125.23 ms | 34.53 ms | **3.63×** |
| **DragCube** | 100,000 samples | `2.44e-4` | `0` | 902.65 ms | 281.83 ms | **3.20×** |
| **AeroIntegrate** | 500 vessels (300 parts × 5,000) | `0.00e+0` | `0` | 260.30 ms | 86.19 ms | **3.02×** |
| **MassStats** | 2,000 vessels (272,796 parts) | `0.00e+0` | `0` | 240.86 ms | 129.87 ms | **1.85×** *(99.2% PhysX writes skipped)* |
| **Orbit.UpdateFromUT** | 50,000 orbits (500,000 calls) | `0.00e+0` | `0` | 237.09 ms | 144.17 ms | **1.64×** |

> **Note:** `KspRustBench` compares Rust against the modern **.NET 10** JIT compiler. Real-world gains over KSP 1.12.5's older **Unity 2019 Mono** runtime are larger.

### Runtime Safety: `Shadow` Mode & Automated Tests
- Every Rust subsystem supports **`Off | Shadow | Rust`** in `KspRustAccel.cfg` (or `KSPForever.exe → Advanced`).
- **`Shadow` mode** runs the original stock C# code and the Rust implementation side-by-side during live gameplay and logs any divergence without altering physics state.
- **33 automated unit tests** (`cargo test --workspace`):
  - `27` in `ksp-rust-accel` (energy conservation, Keplerian elliptic/hyperbolic orbits, solar & shock occlusion, `DragCube` Hermite curves, `NaN`/zero-size safety, thread-pool panic safety).
  - `6` in `ksp-forever` (config roundtrip, mod toggle/stock protection, save backup/restore, `KSP.log` parser, NVAPI DRS struct layout & live call).

---

## Security & `dxgi.dll` Transparency
- `dxgi.dll` is placed in the KSP root **only** to bridge DX11 presentation into DX12 for Frame Generation (`DLSS-G`, `FSR FG`, `Multi-FG`).
- Full source code is open and auditable in [`native/ksp-dxgi-proxy/dxgi_proxy.cpp`](native/ksp-dxgi-proxy/dxgi_proxy.cpp).
- You can disable the `dxgi.dll` bridge with **one click** in `KSPForever.exe → Graphics → DX12 Bridge Compatibility` (or simply remove `dxgi.dll`) — upscaling (`DLSS`, `FSR`, `TAAU`) and all 14 Rust CPU accelerations continue working in standard DX11 mode.
- Always verify downloaded archives against `SHA256SUMS.txt` attached to each GitHub Release.

---

## System Requirements
- **OS:** Windows 10 / 11 (x64)
- **Game:** Kerbal Space Program **1.12.5 x64** (Steam / GOG / Standalone)
- **GPU:** DirectX 11 / 12 compatible graphics card
  - **DLSS Super Resolution:** NVIDIA GeForce RTX 20+
  - **DLSS Frame Generation (DLSS-G):** NVIDIA GeForce RTX 40+ with **HAGS** (Hardware-Accelerated GPU Scheduling) enabled in Windows settings
  - **FSR 3.1 / TAAU v2 / FSR 1 / FSR FG / Multi-FG:** supported on any modern GPU

---

## Installation
1. Extract the contents of `KSPForever-v1.0.0-win64.zip` directly into your **Kerbal Space Program** root folder (next to `KSP_x64.exe`).
   - No stock KSP files are overwritten.
2. Launch the game via **`KSPForever.exe`** (or directly via `KSP_x64.exe`).
3. Press **`Alt+F11`** in-game to open the overlay.

### File Layout
```text
Kerbal Space Program/
├── KSPForever.exe
├── dxgi.dll
├── KSP_x64_Data/
│   └── Plugins/
│       └── x86_64/
│           ├── ksp_gfx_d3d11.dll
│           ├── ksp_fg_dx12.dll
│           ├── nvngx_dlss.dll
│           ├── nvngx_dlssg.dll
│           ├── sl.interposer.dll
│           ├── sl.common.dll
│           ├── sl.dlss_g.dll
│           ├── sl.reflex.dll
│           ├── sl.pcl.dll
│           ├── amd_fidelityfx_loader_dx12.dll
│           ├── amd_fidelityfx_upscaler_dx12.dll
│           └── amd_fidelityfx_framegeneration_dx12.dll
└── GameData/
    └── KspRustAccel/
        ├── KspRustAccel.dll
        ├── 0Harmony.dll
        ├── ksp_rust_accel.native
        └── KspRustAccel.cfg
```

---

## Uninstall
Delete the added files:
- `KSPForever.exe` and `dxgi.dll` from the game root;
- `GameData\KspRustAccel\`;
- `ksp_gfx_d3d11.dll`, `ksp_fg_dx12.dll`, `nvngx_dlss*.dll`, `sl.*.dll`, and `amd_fidelityfx_*.dll` from `KSP_x64_Data\Plugins\x86_64\`.

---

## AI Assistance & Contributing
This project was built with the assistance of AI.

**Forks, pull requests, and community contributions are warmly welcomed!** Whether you want to improve functionality, add support for more mods or hardware, fix bugs, optimize performance, or enhance overall stability — feel free to fork this repository and open a PR.

---

## License & Third-Party Notices
Original **KSP Forever** / **KspRustAccel** source code is licensed under the **MIT License** (see [`LICENSE`](LICENSE)) — you are free to use, modify, fork, and redistribute it with attribution.

Bundled third-party SDK binaries in the release archive remain the property of their respective owners and are governed by their respective licenses:
- **NVIDIA Streamline / NGX DLSS** (`sl.*.dll`, `nvngx_dlss*.dll`) — © NVIDIA Corporation.
- **AMD FidelityFX SDK** (`amd_fidelityfx_*.dll`) — © Advanced Micro Devices, Inc.
- **Harmony** (`0Harmony.dll`) — MIT License.
