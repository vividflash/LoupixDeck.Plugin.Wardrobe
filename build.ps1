# Builds the plugin in Release and packs dist\<id>-<version>-<platform>.zip (e.g. wardrobe-1.0.1-any.zip,
# the naming of the LoupixDeck plugin release workflow) plus a matching .sha256 file.
# Platform "All" is packed as "any", as the plugin store expects.
# Layout matches the LoupixDeck plugin release workflow: plugin.json plus every
# build output at the zip root, minus *.pdb, *.runtimeconfig.json and the SDK dll
# (the host supplies LoupixDeck.PluginSdk.dll itself).
[CmdletBinding()]
param(
    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root     = $PSScriptRoot
$project  = Join-Path $root 'src\LoupixDeck.Plugin.Wardrobe\LoupixDeck.Plugin.Wardrobe.csproj'
$manifest = Get-Content (Join-Path $root 'src\LoupixDeck.Plugin.Wardrobe\plugin.json') -Raw | ConvertFrom-Json
$version  = $manifest.version
$outDir   = Join-Path $root 'src\LoupixDeck.Plugin.Wardrobe\bin\Release'
$stage    = Join-Path $root 'dist\stage'
$platform = if ($manifest.platform -and $manifest.platform -ne 'All') { $manifest.platform.ToLowerInvariant() } else { 'any' }
$zipName  = "$($manifest.id)-$version-$platform.zip"
$zipPath  = Join-Path $root "dist\$zipName"

& $Dotnet build $project -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Get-ChildItem $outDir -File |
    Where-Object {
        $_.Extension -ne '.pdb' -and
        $_.Name -notlike '*.runtimeconfig.json' -and
        $_.Name -ne 'LoupixDeck.PluginSdk.dll'
    } |
    Copy-Item -Destination $stage

if (-not (Test-Path (Join-Path $stage 'plugin.json'))) { throw 'plugin.json missing from build output.' }

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath)
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText("$zipPath.sha256", "$hash  $zipName`n", (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Packed $zipPath"
Write-Host "SHA256 $hash"
