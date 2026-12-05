$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$root = Split-Path $PSScriptRoot -Parent
$count = 0
foreach ($folder in @('launcher/Assets','external/reference','external/assets')) {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root $folder) -Filter '*.png' -File -Recurse) {
        $stream = [System.IO.File]::OpenRead($file.FullName)
        try {
            $decoder = [System.Windows.Media.Imaging.BitmapDecoder]::Create($stream,[System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
            foreach ($frame in $decoder.Frames) {
                $stride = [int][Math]::Ceiling($frame.PixelWidth * $frame.Format.BitsPerPixel / 8)
                $pixels = [byte[]]::new($stride * $frame.PixelHeight)
                $frame.CopyPixels($pixels,$stride,0)
                if ($frame.PixelWidth -lt 1 -or $frame.PixelHeight -lt 1) { throw "Empty image: $($file.Name)" }
            }
            $count++
        } finally { $stream.Dispose() }
    }
}
if ($count -eq 0) { throw 'No application image resources checked' }
Write-Output "PASS: $count PNG resources fully decoded"
