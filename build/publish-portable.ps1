param(
    [string]$Version = "1.1.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$pubDir = Join-Path $root "release\nbrs.Drop-v$Version-win-x64"
$zipPath = Join-Path $root "release\nbrs.Drop-v$Version-win-x64-portable.zip"

if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

dotnet publish (Join-Path $root "src\nbrs.Drop.App\nbrs.Drop.App.csproj") `
    -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $pubDir

dotnet publish (Join-Path $root "src\nbrs.Drop.Worker\nbrs.Drop.Worker.csproj") `
    -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $pubDir

# Ensure QPDF native binary is in runtimes\win-x64\native and remove duplicate root copy
$nativeDir = Join-Path $pubDir "runtimes\win-x64\native"
New-Item -ItemType Directory -Force -Path $nativeDir | Out-Null
$rootQpdf = Join-Path $pubDir "qpdf30.dll"
if (Test-Path $rootQpdf) {
    Move-Item $rootQpdf (Join-Path $nativeDir "qpdf30.dll") -Force
}

# Remove debug symbols and unused OpenCV FFmpeg video binary (~157 MB uncompressed saved)
Get-ChildItem -Path $pubDir -Recurse -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue
$ffmpeg = Join-Path $pubDir "opencv_videoio_ffmpeg4140_64.dll"
if (Test-Path $ffmpeg) { Remove-Item $ffmpeg -Force }

Compress-Archive -Path "$pubDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
$zipItem = Get-Item $zipPath
Write-Host "Published portable ZIP: $($zipItem.FullName) ($([math]::Round($zipItem.Length / 1MB, 1)) MB)"
