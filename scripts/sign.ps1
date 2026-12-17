[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Path,

    [string]$PfxPath = $env:CODE_SIGN_PFX_PATH,
    [string]$PfxPassword = $env:CODE_SIGN_PFX_PASSWORD,
    [string]$Thumbprint = $env:CODE_SIGN_CERT_THUMBPRINT,
    [string]$TimestampUrl = $(if ($env:CODE_SIGN_TIMESTAMP_URL) { $env:CODE_SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }),
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $candidates = @()
    $kitRoots = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin",
        "$env:ProgramFiles\Windows Kits\10\bin"
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }
    foreach ($root in $kitRoots) {
        $candidates += Get-ChildItem -LiteralPath $root -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' }
    }
    $nugetRoot = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.windows.sdk.buildtools"
    if (Test-Path -LiteralPath $nugetRoot) {
        $candidates += Get-ChildItem -LiteralPath $nugetRoot -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' }
    }
    return ($candidates | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName)
}

$hasPfx = -not [string]::IsNullOrWhiteSpace($PfxPath)
$hasThumbprint = -not [string]::IsNullOrWhiteSpace($Thumbprint)
if (-not $hasPfx -and -not $hasThumbprint) {
    $message = "Signature skipped: no certificate configured. Set CODE_SIGN_PFX_PATH + CODE_SIGN_PFX_PASSWORD, or CODE_SIGN_CERT_THUMBPRINT."
    if ($RequireSignature) { throw $message }
    Write-Warning $message
    return $false
}

$signTool = Find-SignTool
if (-not $signTool) {
    $message = "signtool.exe was not found. Install the Windows SDK (Signing Tools) or the Microsoft.Windows.SDK.BuildTools package."
    if ($RequireSignature) { throw $message }
    Write-Warning $message
    return $false
}

if ($hasPfx) {
    if (-not (Test-Path -LiteralPath $PfxPath -PathType Leaf)) {
        throw "The code-signing PFX file does not exist: $PfxPath"
    }
    $PfxPath = (Resolve-Path -LiteralPath $PfxPath).Path
}

foreach ($file in $Path) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "The file to sign does not exist: $file"
    }

    $signArguments = @(
        "sign", "/fd", "SHA256", "/td", "SHA256", "/tr", $TimestampUrl,
        "/d", "LOTRO Plugin Checker"
    )
    if ($hasPfx) {
        $signArguments += @("/f", $PfxPath)
        if (-not [string]::IsNullOrEmpty($PfxPassword)) { $signArguments += @("/p", $PfxPassword) }
    } else {
        $signArguments += @("/sha1", $Thumbprint)
    }
    $signArguments += $file

    & $signTool @signArguments
    if ($LASTEXITCODE -ne 0) { throw "signtool sign failed for $file (exit code $LASTEXITCODE)." }

    & $signTool verify /pa /v $file
    if ($LASTEXITCODE -ne 0) { throw "signtool verify failed for $file (exit code $LASTEXITCODE)." }
    Write-Host "Signed and verified: $file"
}

return $true
