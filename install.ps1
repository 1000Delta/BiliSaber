param([string]$GameDir="$env:USERPROFILE\BSManager\BSInstances\1.40.8")
$ErrorActionPreference='Stop'
$targetRoot=(Resolve-Path -LiteralPath $GameDir).ProviderPath.TrimEnd('\')
$assets=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $targetRoot 'Beat Saber_Data\globalgamemanagers')))
if([regex]::Match($assets,'\b(1\.\d+\.\d+)_\d+\b').Groups[1].Value -ne '1.40.8') { throw 'Expected Beat Saber 1.40.8.' }
if(Get-Process -Name 'Beat Saber','BiliSaber.Companion' -ErrorAction SilentlyContinue) { throw 'Close Beat Saber and the old BiliSaber Companion before installing.' }
foreach($dependency in 'Plugins\BSML.dll','Beat Saber_Data\Managed\IPA.Loader.dll') {
    if(!(Test-Path -LiteralPath (Join-Path $targetRoot $dependency))) { throw "Missing dependency: $dependency" }
}
$source=Join-Path $PSScriptRoot 'dist\single-plugin\Plugins\BiliSaber.dll'
if(!(Test-Path -LiteralPath $source)) { throw 'Build the single-plugin distribution first.' }
$destination=[IO.Path]::GetFullPath((Join-Path $targetRoot 'Plugins\BiliSaber.dll'))
if(!$destination.StartsWith($targetRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Install destination escaped the game instance.' }
if(Test-Path -LiteralPath $destination) { Copy-Item -LiteralPath $destination -Destination ($destination+'.'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.bak') }
Copy-Item -LiteralPath $source -Destination $destination -Force
if((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash) { throw 'Installed DLL failed SHA-256 verification.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $targetRoot 'Plugins\BiliSaber.NOTICES.txt') -Force
# Remove only the seven application files installed by the obsolete companion package.
$legacyRoot=[IO.Path]::GetFullPath((Join-Path $targetRoot 'Tools\BiliSaber'))
if(!$legacyRoot.StartsWith($targetRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Legacy app path escaped the game instance.' }
foreach($name in 'BiliSaber.Companion.deps.json','BiliSaber.Companion.dll','BiliSaber.Companion.exe','BiliSaber.Companion.runtimeconfig.json','BiliSaber.Core.dll','QRCoder.dll','THIRD-PARTY-NOTICES.txt') {
    $legacyFile=Join-Path $legacyRoot $name
    if(Test-Path -LiteralPath $legacyFile) { Remove-Item -LiteralPath $legacyFile -Force; Write-Output "Removed obsolete companion file: $name" }
}
if((Test-Path -LiteralPath $legacyRoot) -and @(Get-ChildItem -LiteralPath $legacyRoot -Force).Count -eq 0) { Remove-Item -LiteralPath $legacyRoot }
Write-Output "Installed and verified single-plugin BiliSaber 0.3.3: $destination"
