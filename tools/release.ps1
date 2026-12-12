<#
.SYNOPSIS
    Builds a release-ready, self-contained CrispShot executable.

.DESCRIPTION
    1. Runs the xUnit test suite (unless -SkipTests).
    2. Publishes a compressed single-file win-x64 executable.
    3. Optionally signs it with Authenticode (tools/sign.ps1).
    4. Writes CrispShot.exe.sha256 next to the executable.

    The release asset name stays CrispShot.exe because the built-in updater
    looks for exactly that asset name on GitHub Releases.

.PARAMETER Version
    Release version, for example 1.7.0.

.PARAMETER OutputDir
    Destination directory. Defaults to publish/release.

.PARAMETER PfxPath
    Optional code-signing certificate; also read from the environment.

.PARAMETER SkipSign
    Build an unsigned release even if a certificate is configured.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$OutputDir = (Join-Path $PSScriptRoot "..\publish\release"),
    [string]$Runtime = "win-x64",
    [string]$PfxPath,
    [string]$PfxBase64 = $env:CRISPSHOT_SIGN_PFX_BASE64,
    [string]$PfxPassword = $env:CRISPSHOT_SIGN_PASSWORD,
    [string]$TimestampUrl = $(if ($env:CRISPSHOT_SIGN_TIMESTAMP_URL) { $env:CRISPSHOT_SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }),
    [switch]$SkipTests,
    [switch]$SkipSign,
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version must look like 1.7.0 (got '$Version')."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $repoRoot "CrispShot.csproj"
$testProject = Join-Path $repoRoot "tests\CrispShot.Tests\CrispShot.Tests.csproj"

Push-Location $repoRoot
try {
    if (-not $SkipTests) {
        Write-Host "Running unit tests..."
        & dotnet test $testProject -c Release
        if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
    }

    if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }
    New-Item -ItemType Directory -Path $OutputDir | Out-Null

    $staging = Join-Path $OutputDir "staging"
    Write-Host "Publishing CrispShot $Version ($Runtime, self-contained, single file)..."
    & dotnet publish $project `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -o $staging
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

    $publishedExe = Join-Path $staging "CrispShot.exe"
    if (-not (Test-Path $publishedExe)) { throw "Published executable not found: $publishedExe" }

    $releaseExe = Join-Path $OutputDir "CrispShot.exe"
    Move-Item $publishedExe $releaseExe
    Remove-Item $staging -Recurse -Force

    if (-not $SkipSign) {
        $signArgs = @{
            Path = $releaseExe
            PfxPath = $PfxPath
            PfxBase64 = $PfxBase64
            Password = $PfxPassword
            TimestampUrl = $TimestampUrl
        }
        if ($RequireSignature) { $signArgs.RequireSignature = $true }
        & (Join-Path $PSScriptRoot "sign.ps1") @signArgs
        if ($LASTEXITCODE -ne 0) { throw "Signing failed." }
    }

    $hash = (Get-FileHash -Path $releaseExe -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item $releaseExe).Length
    $shaFile = Join-Path $OutputDir "CrispShot.exe.sha256"
    "$hash  CrispShot.exe" | Set-Content -Path $shaFile -Encoding ascii -NoNewline
    Add-Content -Path $shaFile -Value "" -Encoding ascii

    $signature = Get-AuthenticodeSignature -FilePath $releaseExe
    $signed = $signature.Status -eq [System.Management.Automation.SignatureStatus]::Valid

    Write-Host ""
    Write-Host "Release build complete"
    Write-Host "  Version:   $Version"
    Write-Host "  File:      $releaseExe"
    Write-Host "  Size:      $size bytes"
    Write-Host "  SHA-256:   $hash"
    Write-Host "  Signature: $(if ($signed) { 'valid' } else { 'unsigned' })"
    Write-Host "  Checksums: $shaFile"
}
finally {
    Pop-Location
}
