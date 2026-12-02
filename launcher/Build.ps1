$ErrorActionPreference='Stop'
dotnet publish "$PSScriptRoot/LatteLauncher.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$PSScriptRoot/publish"
if($LASTEXITCODE -ne 0){throw 'Launcher build failed'}
Copy-Item -LiteralPath "$PSScriptRoot/publish/LatteLauncher.exe" -Destination "$PSScriptRoot/../LatteLauncher.exe" -Force
