$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$outDir = Join-Path $dir 'out'
$fgOut = Join-Path (Split-Path $dir -Parent) 'ksp-fg-dx12\out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# Stage ksp_fg_dx12 + Streamline DLLs next to ksp_proxy_test.exe so the proxy test finds them
Copy-Item (Join-Path $fgOut '*.dll') $outDir -Force

$vcvars = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat'
$cmd = "`"$vcvars`" && cd /d `"$dir`" && cl.exe /nologo /O2 /MD /EHsc /W4 /LD dxgi_proxy.cpp /Fe:`"$outDir\dxgi.dll`" /Fo:`"$outDir\dxgi_proxy.obj`" /link /DEF:dxgi_proxy.def user32.lib && cl.exe /nologo /O2 /MD /EHsc /W4 ksp_proxy_test.cpp /Fe:`"$outDir\ksp_proxy_test.exe`" /Fo:`"$outDir\ksp_proxy_test.obj`" /link d3d11.lib dxgi.lib user32.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw 'DXGI proxy build failed' }

Write-Host "Running ksp_proxy_test.exe..."
& (Join-Path $outDir 'ksp_proxy_test.exe')
if ($LASTEXITCODE -ne 0) { throw "ksp_proxy_test.exe failed with exit code $LASTEXITCODE" }
