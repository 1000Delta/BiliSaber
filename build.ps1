param(
    [string]$GameDir="$env:USERPROFILE\BSManager\BSInstances\1.40.8",
    [switch]$SkipRestore,
    [switch]$CompileOnlyReferences
)
$ErrorActionPreference='Stop'
$GameDir=(Resolve-Path -LiteralPath $GameDir).ProviderPath
$manifest=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Plugin\manifest.json') -Raw | ConvertFrom-Json
if (!$CompileOnlyReferences) {
    $assets=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $GameDir 'Beat Saber_Data\globalgamemanagers')))
    if ([regex]::Match($assets,'\b(1\.\d+\.\d+)_\d+\b').Groups[1].Value -ne $manifest.gameVersion) {
        throw "Expected Beat Saber $($manifest.gameVersion)."
    }
}
$env:DOTNET_CLI_HOME=Join-Path $PSScriptRoot '.build-home'
$env:NUGET_PACKAGES=Join-Path $PSScriptRoot '.packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $PSScriptRoot '.build-home\nuget-http'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'; $env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$sdkPath=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$properties=@("-p:GameDir=$GameDir",'-p:TargetPlatformDisplayName=Windows',"-p:TargetPlatformSdkPath=$sdkPath",'-p:UseSharedCompilation=false')
$testProject=Join-Path $PSScriptRoot 'Tests\BiliSaber.Tests.csproj'
$pluginProject=Join-Path $PSScriptRoot 'Plugin\BiliSaber.Plugin.csproj'
if(!$SkipRestore) {
    foreach($project in $testProject,$pluginProject) {
        dotnet restore $project --configfile (Join-Path $PSScriptRoot 'NuGet.Config') @properties
        if($LASTEXITCODE -ne 0) { throw "Restore failed: $project" }
    }
}
foreach($project in $pluginProject,$testProject) {
    dotnet build $project -c Release --no-restore --nologo @properties -v:minimal
    if($LASTEXITCODE -ne 0) { throw "Build failed: $project" }
}
$plugin=Join-Path $PSScriptRoot 'Plugin\bin\Release\net472\BiliSaber.dll'
dotnet (Join-Path $PSScriptRoot 'Tests\bin\Release\net6.0-windows\BiliSaber.Tests.dll') $plugin $GameDir
if($LASTEXITCODE -ne 0) { throw 'Behavior checks failed.' }
$stage=Join-Path $PSScriptRoot 'dist\single-plugin\Plugins'
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item -LiteralPath $plugin -Destination (Join-Path $stage 'BiliSaber.dll') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $stage 'BiliSaber.NOTICES.txt') -Force
$zip=Join-Path $PSScriptRoot "dist\BiliSaber-$($manifest.version)-alpha-bs$($manifest.gameVersion).zip"
Compress-Archive -LiteralPath $stage -DestinationPath $zip -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($zip)
try {
    $files=@($archive.Entries | Where-Object Name | ForEach-Object { $_.FullName.Replace('\','/') })
    if ($files.Count -ne 2 -or 'Plugins/BiliSaber.dll' -notin $files -or 'Plugins/BiliSaber.NOTICES.txt' -notin $files) {
        throw 'Unexpected files in plugin archive.'
    }
} finally {
    $archive.Dispose()
}
Get-FileHash -LiteralPath $plugin,$zip -Algorithm SHA256 | Format-List Path,Hash
