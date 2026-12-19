$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$genDir = Join-Path $dir 'generated'
$outDir = Join-Path $dir 'out'
$thirdParty = Split-Path (Split-Path $dir -Parent) -Parent | Join-Path -ChildPath 'third_party'
$slDir = Join-Path $thirdParty 'streamline'
$slInc = Join-Path $slDir 'include'
$nvapiInc = Join-Path $slDir 'external\nvapi'
$slLib = Join-Path $slDir 'lib\x64\sl.interposer.lib'
$slBin = Join-Path $slDir 'bin\x64'
$ffxLib = Join-Path $thirdParty 'ffx\lib'

New-Item -ItemType Directory -Path $genDir -Force | Out-Null
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$fxc = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter 'fxc.exe' | Where-Object { $_.FullName -like '*\x64\*' } | Select-Object -First 1).FullName
if (-not $fxc) { throw 'fxc.exe not found' }

& $fxc /nologo /T cs_5_0 /O3 /Fh (Join-Path $genDir 'fg_mfg_interp_cs.h') /Vn g_fg_mfg_interp_cs (Join-Path $dir 'shaders\fg_mfg_interp.hlsl')
if ($LASTEXITCODE -ne 0) { throw 'fg_mfg_interp.hlsl compile failed' }

$runtimeDlls = @(
    'sl.interposer.dll',
    'sl.common.dll',
    'sl.dlss_g.dll',
    'nvngx_dlssg.dll',
    'sl.reflex.dll',
    'sl.pcl.dll'
)
foreach ($dll in $runtimeDlls) {
    $src = Join-Path $slBin $dll
    if (-not (Test-Path $src)) { throw "Missing Streamline DLL: $src" }
    Copy-Item $src (Join-Path $outDir $dll) -Force
}

foreach ($fdll in @('amd_fidelityfx_loader_dx12.dll','amd_fidelityfx_upscaler_dx12.dll','amd_fidelityfx_framegeneration_dx12.dll')) {
    $src = Join-Path $ffxLib $fdll
    if (Test-Path $src) {
        Copy-Item $src (Join-Path $outDir $fdll) -Force
    }
}

$vcvars = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat'
$cmd = "`"$vcvars`" && cd /d `"$dir`" && cl.exe /nologo /O2 /MD /EHsc /W4 /std:c++17 /LD /I`"$dir`" /I`"$slInc`" /I`"$nvapiInc`" ksp_fg_dx12.cpp /Fe:`"$outDir\ksp_fg_dx12.dll`" /Fo:`"$outDir\ksp_fg_dx12.obj`" /link /IMPLIB:`"$outDir\ksp_fg_dx12.lib`" `"$slLib`" d3d12.lib d3d11.lib dxgi.lib user32.lib && cl.exe /nologo /O2 /MD /EHsc /W4 /std:c++17 /I`"$dir`" ksp_fg_test.cpp /Fe:`"$outDir\ksp_fg_test.exe`" /Fo:`"$outDir\ksp_fg_test.obj`" /link `"$outDir\ksp_fg_dx12.lib`" d3d11.lib dxgi.lib user32.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw 'C++ build failed' }

Write-Host "Running ksp_fg_test.exe..."
& (Join-Path $outDir 'ksp_fg_test.exe')
if ($LASTEXITCODE -ne 0) { throw "ksp_fg_test.exe failed with exit code $LASTEXITCODE" }
