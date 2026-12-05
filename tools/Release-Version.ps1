param([Parameter(Mandatory)][string]$SourceVersion,[Parameter(Mandatory)][string]$LatestVersion)
$ErrorActionPreference = 'Stop'
foreach ($value in @($SourceVersion,$LatestVersion)) {
    if ($value -notmatch '^v?\d+\.\d+\.\d+(?:\.\d+)?$') { throw 'Invalid release version' }
}
$source = [version](([version]($SourceVersion -replace '^v','')).ToString(3))
$latest = [version](([version]($LatestVersion -replace '^v','')).ToString(3))
if ($source -gt $latest) { $result = $source.ToString(3) }
else { $result = '{0}.{1}.{2}' -f $latest.Major,$latest.Minor,($latest.Build+1) }
$version = [version]$result
if ($version.Major -gt 65534 -or $version.Minor -gt 65534 -or $version.Build -gt 65534) { throw 'Release version exceeds assembly limits' }
$result
