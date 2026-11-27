param([Parameter(Mandatory)][string]$GameReferences)

$ErrorActionPreference = 'Stop'
$GameReferences = (Resolve-Path -LiteralPath $GameReferences).ProviderPath
$managed = Join-Path $GameReferences 'Beat Saber_Data/Managed'
if (!(Test-Path -LiteralPath (Join-Path $managed 'Main.dll'))) {
    throw 'Expected the stripped Beat Saber 1.40.8 reference checkout.'
}

$scratch = Join-Path (Split-Path $PSScriptRoot -Parent) '.ci-deps'
New-Item -ItemType Directory -Path $scratch -Force | Out-Null

function Expand-VerifiedDependency([string]$name, [string]$url, [string]$sha256) {
    $zip = Join-Path $scratch "$name.zip"
    $folder = Join-Path $scratch $name
    if (!(Test-Path -LiteralPath $zip)) {
        Invoke-WebRequest -Uri $url -OutFile $zip
    }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $sha256) {
        throw "Checksum mismatch for $name."
    }
    Expand-Archive -LiteralPath $zip -DestinationPath $folder -Force
    return $folder
}

$ipa = Expand-VerifiedDependency 'BSIPA-4.3.7' `
    'https://github.com/nike4613/BeatSaber-IPA-Reloaded/releases/download/4.3.7/BSIPA-net472-x64.zip' `
    '899B8A1DDA91935BD5C19A211FA48E44E32F7BE9AB82B6FC796709C753B7B2BC'
$bsml = Expand-VerifiedDependency 'BSML-1.12.5' `
    'https://github.com/monkeymanboy/BeatSaberMarkupLanguage/releases/download/v1.12.5/BeatSaberMarkupLanguage-v1.12.5%2Bbs.1.40.0-RELEASE.zip' `
    '2E34A76E7B5750CE617C0DF5ADC995745CB9AB0D71DDE9E0076B2EA592EBB7BD'

# Copy only the build references. The installer and game are never run in CI.
$libs = Join-Path $GameReferences 'Libs'
$plugins = Join-Path $GameReferences 'Plugins'
New-Item -ItemType Directory -Path $libs,$plugins -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $ipa 'IPA/Data/Managed/IPA.Loader.dll') -Destination $managed -Force
foreach ($file in '0Harmony.dll','Newtonsoft.Json.dll','Mono.Cecil.dll') {
    Copy-Item -LiteralPath (Join-Path $ipa "IPA/Libs/$file") -Destination $libs -Force
}
Copy-Item -LiteralPath (Join-Path $bsml 'Plugins/BSML.dll') -Destination $plugins -Force
