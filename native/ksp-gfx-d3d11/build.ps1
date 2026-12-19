$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$genDir = Join-Path $dir 'generated'
$outDir = Join-Path $dir 'out'
$dlssDir = Join-Path (Split-Path (Split-Path $dir -Parent) -Parent) 'third_party\dlss'
$dlssInc = Join-Path $dlssDir 'include'
$dlssLib = Join-Path $dlssDir 'lib\nvsdk_ngx_d.lib'
$dlssDll = Join-Path $dlssDir 'lib\nvngx_dlss.dll'

New-Item -ItemType Directory -Path $genDir -Force | Out-Null
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$fxc = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter 'fxc.exe' | Where-Object { $_.FullName -like '*\x64\*' } | Select-Object -First 1).FullName
if (-not $fxc) { throw 'fxc.exe not found' }

Write-Host "Using fxc: $fxc"
& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'fsr1_easu_cs.h') /Vn g_fsr1_easu_cs (Join-Path $dir 'shaders\fsr1_easu.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'fsr1_easu.hlsl compile failed' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'fsr1_rcas_cs.h') /Vn g_fsr1_rcas_cs (Join-Path $dir 'shaders\fsr1_rcas.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'fsr1_rcas.hlsl compile failed' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'taau_temporal_cs.h') /Vn g_taau_temporal_cs (Join-Path $dir 'shaders\taau_temporal.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'taau_temporal.hlsl compile failed' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'dlss_prep_cs.h') /Vn g_dlss_prep_cs (Join-Path $dir 'shaders\dlss_prep.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'dlss_prep.hlsl compile failed' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'fg_export_cs.h') /Vn g_fg_export_cs (Join-Path $dir 'shaders\fg_export.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'fg_export.hlsl compile failed' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'reactive_mask_cs.h') /Vn g_reactive_mask_cs (Join-Path $dir 'shaders\reactive_mask.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'reactive_mask.hlsl compile failed' }

if (-not (Test-Path $dlssLib)) { throw "DLSS static lib missing: $dlssLib" }
if (-not (Test-Path $dlssDll)) { throw "DLSS runtime dll missing: $dlssDll" }
Copy-Item $dlssDll (Join-Path $outDir 'nvngx_dlss.dll') -Force

$vcvars = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat'
$cmd = "`"$vcvars`" && cd /d `"$dir`" && cl.exe /nologo /O2 /MD /EHsc /W4 /LD /I`"$dir`" /I`"$dlssInc`" ksp_gfx_d3d11.cpp /Fe:`"$outDir\ksp_gfx_d3d11.dll`" /Fo:`"$outDir\ksp_gfx_d3d11.obj`" /link /IMPLIB:`"$outDir\ksp_gfx_d3d11.lib`" `"$dlssLib`" d3d11.lib dxgi.lib advapi32.lib user32.lib && cl.exe /nologo /O2 /MD /EHsc /W4 ksp_gfx_test.cpp /Fe:`"$outDir\ksp_gfx_test.exe`" /Fo:`"$outDir\ksp_gfx_test.obj`" /link `"$outDir\ksp_gfx_d3d11.lib`" d3d11.lib dxgi.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw 'C++ build failed' }

Write-Host "Running ksp_gfx_test.exe..."
& (Join-Path $outDir 'ksp_gfx_test.exe')
if ($LASTEXITCODE -ne 0) { throw 'ksp_gfx_test.exe failed' }
