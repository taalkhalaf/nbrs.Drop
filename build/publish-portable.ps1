param(
    [string]$Version = "1.0.2"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$releaseDir = Join-Path $root "release"
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null

$pubDir = Join-Path $releaseDir "nbrs.Drop-v$Version-win-x64"
$zipPath = Join-Path $releaseDir "nbrs.Drop-v$Version-win-x64-portable.zip"

$stageId = [guid]::NewGuid().ToString("N").Substring(0, 8)
$stagingDir = Join-Path $releaseDir "_staging-nbrs.Drop-v$Version-$stageId"
$stagingZip = Join-Path $releaseDir "_staging-nbrs.Drop-v$Version-$stageId.zip"

try {
    New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null

    dotnet publish (Join-Path $root "src\nbrs.Drop.App\nbrs.Drop.App.csproj") `
        -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -o $stagingDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for nbrs.Drop.App.csproj with exit code $LASTEXITCODE."
    }

    dotnet publish (Join-Path $root "src\nbrs.Drop.Worker\nbrs.Drop.Worker.csproj") `
        -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $stagingDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for nbrs.Drop.Worker.csproj with exit code $LASTEXITCODE."
    }

    # Ensure QPDF native binary is in runtimes\win-x64\native and remove duplicate root copy
    $nativeDir = Join-Path $stagingDir "runtimes\win-x64\native"
    New-Item -ItemType Directory -Force -Path $nativeDir | Out-Null
    $rootQpdf = Join-Path $stagingDir "qpdf30.dll"
    if (Test-Path -LiteralPath $rootQpdf) {
        Move-Item -LiteralPath $rootQpdf -Destination (Join-Path $nativeDir "qpdf30.dll") -Force
    }

    # Remove debug symbols and unused OpenCV FFmpeg video binary (~157 MB uncompressed saved)
    Get-ChildItem -Path $stagingDir -Recurse -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue
    $ffmpeg = Join-Path $stagingDir "opencv_videoio_ffmpeg4140_64.dll"
    if (Test-Path -LiteralPath $ffmpeg) {
        Remove-Item -LiteralPath $ffmpeg -Force
    }

    # Verify critical worker and native binaries exist in staging before touching previous release artifacts
    $requiredBinaries = @(
        "nbrs.Drop.Worker.exe",
        "pdfium.dll",
        "qpdf30.dll",
        "OpenCvSharpExtern.dll",
        "x64\tesseract50.dll",
        "x64\leptonica-1.82.0.dll",
        "tessdata\ara.traineddata",
        "tessdata\eng.traineddata"
    )

    $missingBinaries = @()
    foreach ($binary in $requiredBinaries) {
        $inRoot = Test-Path -LiteralPath (Join-Path $stagingDir $binary)
        $inNative = Test-Path -LiteralPath (Join-Path $nativeDir $binary)
        if (-not ($inRoot -or $inNative)) {
            $missingBinaries += $binary
        }
    }

    if ($missingBinaries.Count -gt 0) {
        throw "Staging verification failed. Missing required binaries: $($missingBinaries -join ', ')"
    }

    Compress-Archive -Path "$stagingDir\*" -DestinationPath $stagingZip -CompressionLevel Optimal
    if (-not (Test-Path -LiteralPath $stagingZip)) {
        throw "Failed to create staged portable ZIP archive."
    }

    # Atomically replace previous release output only after staging build and validation succeed
    if (Test-Path -LiteralPath $pubDir) {
        Remove-Item -LiteralPath $pubDir -Recurse -Force
    }
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    Move-Item -LiteralPath $stagingDir -Destination $pubDir
    Move-Item -LiteralPath $stagingZip -Destination $zipPath

    $zipItem = Get-Item -LiteralPath $zipPath
    Write-Host "Published portable ZIP: $($zipItem.FullName) ($([math]::Round($zipItem.Length / 1MB, 1)) MB)"

    # Build traditional Windows Setup.exe via Inno Setup if available
    $isccCandidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LocalAppData}\Programs\Inno Setup 6\ISCC.exe"
    )
    $isccPath = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $isccPath) {
        $isccCmd = Get-Command iscc -ErrorAction SilentlyContinue
        if ($isccCmd) { $isccPath = $isccCmd.Source }
    }

    $issPath = Join-Path $PSScriptRoot "nbrs.Drop.iss"
    if ($isccPath -and (Test-Path -LiteralPath $issPath)) {
        $setupPath = Join-Path $releaseDir "nbrs.Drop-v$Version-win-x64-setup.exe"
        $stagingSetup = Join-Path $releaseDir "_staging-nbrs.Drop-v$Version-$stageId-setup.exe"
        & $isccPath "/DMyAppVersion=$Version" "/DSourceDir=$pubDir" "/DOutputDir=$releaseDir" "/F_staging-nbrs.Drop-v$Version-$stageId-setup" $issPath
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
        }
        if (Test-Path -LiteralPath $setupPath) {
            Remove-Item -LiteralPath $setupPath -Force
        }
        Move-Item -LiteralPath $stagingSetup -Destination $setupPath
        $setupItem = Get-Item -LiteralPath $setupPath
        Write-Host "Published Windows Setup: $($setupItem.FullName) ($([math]::Round($setupItem.Length / 1MB, 1)) MB)"
    }
}
finally {
    if (Test-Path -LiteralPath $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $stagingZip) {
        Remove-Item -LiteralPath $stagingZip -Force -ErrorAction SilentlyContinue
    }
}
