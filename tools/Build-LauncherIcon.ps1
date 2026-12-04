$ErrorActionPreference='Stop'
$projectDir=Split-Path $PSScriptRoot
python -c "from PIL import Image; Image.open(r'$projectDir/launcher/Assets/BrandIcon.png').save(r'$projectDir/launcher/Assets/Latte.ico',format='ICO',bitmap_format='bmp',sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])"
if($LASTEXITCODE -ne 0){throw 'Icon conversion failed'}
