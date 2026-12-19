# KSP Forever

**Native Rust launcher, Rust CPU engine accelerator, and modern GPU upscaling & Frame Generation suite (DLSS 4 / 4.5, FSR 3.1 / 4, Frame Generation, Reflex) for Kerbal Space Program 1.12.5 x64.**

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
