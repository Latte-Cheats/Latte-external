$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish "$PSScriptRoot\Latte.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "$PSScriptRoot\publish"
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    Copy-Item -LiteralPath "$PSScriptRoot\publish\Latte.exe" -Destination "$PSScriptRoot\Latte.exe" -Force
    Write-Host "Built: $PSScriptRoot\Latte.exe"
} finally { Pop-Location }
