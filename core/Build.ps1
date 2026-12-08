# Build LatteCore.dll - the injected DLL for Rivals silent aim + magic bullet.
#
# Finds Visual Studio via vswhere, sources vcvars64.bat into this session, runs cmake configure + build,
# copies LatteCore.dll next to Latte.exe so the injector can find it.

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$coreDir = $PSScriptRoot
$buildDir = Join-Path $coreDir "build"
$externalDir = Join-Path $projectRoot "external"

Write-Host "Project root : $projectRoot"
Write-Host "Core dir     : $coreDir"
Write-Host "Build dir    : $buildDir"
Write-Host "Target dir   : $externalDir"
Write-Host ""

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found. Install Visual Studio 2022 or 2026 with C plus plus workload."
}
$vsPath = & $vswhere -property installationPath -latest -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64
if (-not $vsPath) {
    $vsPath = & $vswhere -property installationPath -latest
    if (-not $vsPath) { throw "No Visual Studio installation detected." }
    Write-Warning "VS detected at $vsPath but C plus plus build tools may be missing."
}
Write-Host "Visual Studio: $vsPath"

$vcvars = Join-Path $vsPath "VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) {
    throw "vcvars64.bat not found - C plus plus tools workload missing."
}

Write-Host "Sourcing vcvars64..."
$cmdline = '"' + $vcvars + '" >nul 2>&1 & set'
$envOutput = cmd /c $cmdline
foreach ($line in $envOutput) {
    if ($line -match '^([^=]+)=(.*)$') {
        $name = $matches[1]
        $value = $matches[2]
        Set-Item -Path "Env:$name" -Value $value -ErrorAction SilentlyContinue
    }
}

$cl = Get-Command cl.exe -ErrorAction SilentlyContinue
if (-not $cl) { throw "cl.exe not available after sourcing vcvars64." }
Write-Host "cl.exe       : $($cl.Source)"
Write-Host ""

if (-not (Test-Path $buildDir)) { New-Item -ItemType Directory -Path $buildDir | Out-Null }
Push-Location $buildDir
try {
    Write-Host "Configuring..."
    & cmake -G "NMake Makefiles" "-DCMAKE_BUILD_TYPE=Release" $coreDir
    if ($LASTEXITCODE -ne 0) { throw "cmake configure failed with exit code $LASTEXITCODE" }

    Write-Host ""
    Write-Host "Building..."
    & cmake --build . --config Release
    if ($LASTEXITCODE -ne 0) { throw "cmake build failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

$dll = Join-Path $buildDir "LatteCore.dll"
if (-not (Test-Path $dll)) {
    $dll = Get-ChildItem $buildDir -Recurse -Filter "LatteCore.dll" | Select-Object -First 1 -ExpandProperty FullName
    if (-not $dll) { throw "LatteCore.dll not found after build." }
}

$targetPath = Join-Path $externalDir "LatteCore.dll"
Copy-Item $dll $targetPath -Force
$info = Get-Item $targetPath
Write-Host ""
Write-Host "Done: $($info.FullName) - $($info.Length) bytes - $($info.LastWriteTime)"
