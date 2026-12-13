# Builds a self-contained ZIP: users need neither the .NET runtime nor an installer.
param([string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
if (-not $Version) { $Version = ([xml](Get-Content Unsat.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, got '$Version'" }

$sdk = Join-Path $env:LOCALAPPDATA 'UnsatSDK\dotnet.exe'
if (-not (Test-Path $sdk)) { $sdk = 'dotnet' }
$out = Join-Path $root 'artifacts'
$stage = Join-Path $out 'UNSAT Records'
Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue

& $sdk publish Unsat.csproj -c Release -r win-x64 --self-contained true --artifacts-path (Join-Path $out 'build') -o $stage `
  -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:GenerateDocumentationFile=false
if ($LASTEXITCODE) { throw "dotnet publish failed: $LASTEXITCODE" }

$exe = Join-Path $stage 'Unsat.exe'
if ((Get-Item $exe).VersionInfo.ProductVersion -ne $Version) { throw 'Executable version mismatch' }
foreach ($file in 'Ogromnii.png','bolshoi.png','srednii.png','malenikii.png','skromnii.png','ikra.png','Calibration\StackDigits.png','Calibration\Inventory.png','Calibration\Warehouse.png','Calibration\Stash.png','Calibration\StashSquad.png') {
  if (-not (Test-Path (Join-Path $stage $file))) { throw "Missing $file" }
}
Get-ChildItem $stage -Filter *.pdb | Remove-Item
Copy-Item NOTICE.md, LICENSE $stage

$zip = Join-Path $out "UNSAT-Records-v$Version-win-x64.zip"
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $zip -Leaf)" | Set-Content -Encoding ascii "$zip.sha256"
Write-Host "Release: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
