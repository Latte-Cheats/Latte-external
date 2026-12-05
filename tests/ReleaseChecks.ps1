$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../tools/Release-Version.ps1'
foreach ($case in @(@('3.1.19','v3.1.15','3.1.19'),@('3.1.19','v3.1.19','3.1.20'),@('3.1.19','v3.1.20','3.1.21'),@('3.2.0','v3.1.20','3.2.0'),@('3.1.19','v3.2.0','3.2.1'))) {
    $actual = & $script -SourceVersion $case[0] -LatestVersion $case[1]
    if ($actual -ne $case[2]) { throw "Wrong release version: $actual" }
}
$rejected = $false
$equivalent = & $script -SourceVersion '3.1.19.0' -LatestVersion 'v3.1.19'
if ($equivalent -ne '3.1.20') { throw 'Equivalent assembly version would reuse a release tag' }
try { & $script -SourceVersion 'invalid' -LatestVersion 'v3.1.15' } catch { $rejected = $true }
if (-not $rejected) { throw 'Invalid release version accepted' }
Write-Output 'PASS: source version, automatic increments, newer release preservation, major/minor transition, invalid input rejection'
