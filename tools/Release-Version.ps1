param([Parameter(Mandatory)][string]$SourceVersion,[Parameter(Mandatory)][string]$LatestVersion)
$ErrorActionPreference = 'Stop'
foreach ($value in @($SourceVersion,$LatestVersion)) {
    if ($value -notmatch '^v?\d+\.\d+\.\d+(?:\.\d+)?$') { throw 'Invalid release version' }
}
$source = [version](([version]($SourceVersion -replace '^v','')).ToString(3))
$latest = [version](([version]($LatestVersion -replace '^v','')).ToString(3))
# Normal semantics: source wins when it is ahead of the latest tag; otherwise auto-increment the latest tag's patch.
# Scheme reset: when the source's Major differs from the latest tag's Major, the user has deliberately switched
# versioning schemes, so the source wins even if numerically smaller (e.g. 99.x -> 12.x). The workflow fails cleanly
# if the resulting tag already exists, protecting against accidental downshifts into an occupied series.
if ($source.Major -ne $latest.Major) { $result = $source.ToString(3) }
elseif ($source -gt $latest) { $result = $source.ToString(3) }
else { $result = '{0}.{1}.{2}' -f $latest.Major,$latest.Minor,($latest.Build+1) }
$version = [version]$result
if ($version.Major -gt 65534 -or $version.Minor -gt 65534 -or $version.Build -gt 65534) { throw 'Release version exceeds assembly limits' }
$result
