param(
    [string]$Configuration = 'Release',
    [string]$GameDir,
    [string]$BepInExCoreDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'BellasTour.csproj'
$buildArgs = @('build', $project, '-c', $Configuration)
if ($GameDir) { $buildArgs += "-p:GameDir=$GameDir" }
if ($BepInExCoreDir) { $buildArgs += "-p:BepInExCoreDir=$BepInExCoreDir" }

& dotnet @buildArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$version = ([xml](Get-Content (Join-Path $root 'BellasTour.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$dist = Join-Path $root 'dist'
$packageName = "BellasTour-$version"
$packageDir = Join-Path $dist $packageName
if (Test-Path $packageDir) {
    Remove-Item -Recurse -Force $packageDir
}
New-Item -ItemType Directory -Force -Path $packageDir | Out-Null

Copy-Item (Join-Path $root "bin\$Configuration\BellasTour.dll") $packageDir
Copy-Item (Join-Path $root 'manifest.json') $packageDir
Copy-Item (Join-Path $root 'README.md') $packageDir
Copy-Item (Join-Path $root 'CHANGELOG.md') $packageDir
Copy-Item (Join-Path $root 'icon.png') $packageDir

$zipPath = Join-Path $dist "$packageName.zip"
if (Test-Path $zipPath) {
    Remove-Item -Force $zipPath
}
Compress-Archive -Path (Join-Path $packageDir '*') -DestinationPath $zipPath
Write-Host "Packaged $zipPath"
