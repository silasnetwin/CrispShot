<#
.SYNOPSIS
    Signs a CrispShot executable with Authenticode (SHA-256 + RFC 3161 timestamp).

.DESCRIPTION
    Signing is optional for local builds. The release workflow calls this script
    with CRISPSHOT_SIGN_PFX_BASE64 and CRISPSHOT_SIGN_PASSWORD set; when no
    certificate is supplied the script warns and leaves the file unsigned.

.PARAMETER Path
    Executable to sign.

.PARAMETER PfxPath
    Path to a .pfx code-signing certificate.

.PARAMETER PfxBase64
    Base64-encoded .pfx contents (used by CI secrets).

.PARAMETER Password
    Certificate password. Defaults to $env:CRISPSHOT_SIGN_PASSWORD.

.PARAMETER TimestampUrl
    RFC 3161 timestamp server.

.PARAMETER RequireSignature
    Fail instead of warning when no certificate is available.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Path,

    [string]$PfxPath,
    [string]$PfxBase64 = $env:CRISPSHOT_SIGN_PFX_BASE64,
    [string]$Password = $env:CRISPSHOT_SIGN_PASSWORD,
    [string]$TimestampUrl = $(if ($env:CRISPSHOT_SIGN_TIMESTAMP_URL) { $env:CRISPSHOT_SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }),
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Resolve-SignTool {
    $candidates = @()
    if ($env:SIGNTOOL_PATH) { $candidates += $env:SIGNTOOL_PATH }

    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $kits) {
        $candidates += Get-ChildItem -Path $kits -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -ExpandProperty FullName
    }

    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) { $candidates += $command.Source }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    return $null
}

function Resolve-Certificate {
    param([string]$Base64, [string]$Pfx)

    if ($Base64) {
        $bytes = [Convert]::FromBase64String($Base64)
        $temp = Join-Path ([IO.Path]::GetTempPath()) ("crispshot-sign-" + [Guid]::NewGuid().ToString("N") + ".pfx")
        [IO.File]::WriteAllBytes($temp, $bytes)
        return @{ Path = $temp; Temporary = $true }
    }

    if ($Pfx) {
        if (-not (Test-Path $Pfx)) { throw "Certificate not found: $Pfx" }
        return @{ Path = (Resolve-Path $Pfx).Path; Temporary = $false }
    }

    return $null
}

if (-not (Test-Path $Path)) { throw "File to sign not found: $Path" }
$fullPath = (Resolve-Path $Path).Path
$certificate = Resolve-Certificate -Base64 $PfxBase64 -Pfx $PfxPath

if (-not $certificate) {
    if ($RequireSignature) {
        throw "No code-signing certificate supplied. Set CRISPSHOT_SIGN_PFX_BASE64/CRISPSHOT_SIGN_PASSWORD or pass -PfxPath."
    }
    Write-Warning "No code-signing certificate supplied; $fullPath stays unsigned."
    exit 0
}

$signTool = Resolve-SignTool
if (-not $signTool) {
    throw "signtool.exe was not found. Install the Windows SDK or set SIGNTOOL_PATH."
}

try {
    $arguments = @(
        "sign",
        "/fd", "sha256",
        "/tr", $TimestampUrl,
        "/td", "sha256",
        "/f", $certificate.Path
    )
    if ($Password) { $arguments += @("/p", $Password) }
    $arguments += $fullPath

    & $signTool @arguments
    if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE." }

    $signature = Get-AuthenticodeSignature -FilePath $fullPath
    if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
        throw "Signature verification failed: $($signature.Status) $($signature.StatusMessage)"
    }

    Write-Host "Signed and verified: $fullPath"
    Write-Host "Signer: $($signature.SignerCertificate.Subject)"
}
finally {
    if ($certificate.Temporary -and (Test-Path $certificate.Path)) {
        Remove-Item $certificate.Path -Force -ErrorAction SilentlyContinue
    }
}
