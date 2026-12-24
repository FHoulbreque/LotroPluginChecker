[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipTests,
    [switch]$RequireSignature,
    [switch]$SkipInstaller,
    [string]$PfxPath = $env:CODE_SIGN_PFX_PATH,
    [string]$PfxPassword = $env:CODE_SIGN_PFX_PASSWORD,
    [string]$Thumbprint = $env:CODE_SIGN_CERT_THUMBPRINT,
    [string]$TimestampUrl = $(if ($env:CODE_SIGN_TIMESTAMP_URL) { $env:CODE_SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" })
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
Set-Location -LiteralPath $root

function Invoke-Native {
    param([Parameter(Mandatory = $true)][string]$FilePath, [Parameter(Mandatory = $true)][string[]]$Arguments)
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$FilePath failed with exit code $LASTEXITCODE." }
}

[xml]$props = Get-Content -LiteralPath (Join-Path $root "Directory.Build.props") -Raw -Encoding UTF8
$declaredVersion = [string](@($props.Project.PropertyGroup)[0].Version)
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = $declaredVersion }
if ($Version -ne $declaredVersion) {
    throw "Version mismatch: -Version '$Version' but Directory.Build.props declares '$declaredVersion'."
}
$semverPattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$'
if ($Version -notmatch $semverPattern) { throw "Version '$Version' is not a valid SemVer 2.0.0 version." }

$coreVersion = ($Version -split '-')[0]
$parts = $coreVersion.Split('.')
$numericVersion = "{0}.{1}.{2}.0" -f $parts[0], $parts[1], $parts[2]

$changelog = Join-Path $root "CHANGELOG.md"
$hasChangelogEntry = $false
if (Test-Path -LiteralPath $changelog) {
    $hasChangelogEntry = [bool](Select-String -LiteralPath $changelog -Pattern ("^## \[" + [regex]::Escape($Version) + "\]") -Quiet)
}
if (-not $hasChangelogEntry) {
    throw "CHANGELOG.md has no dated section for version $Version. Add '## [$Version] - YYYY-MM-DD' first."
}

$solution = Join-Path $root "LotroPluginChecker.sln"
$project = Join-Path $root "LotroPluginChecker\LotroPluginChecker.csproj"
$testProject = Join-Path $root "LotroPluginChecker.Tests\LotroPluginChecker.Tests.csproj"
$artifacts = Join-Path $root "artifacts"
$publish = Join-Path $artifacts "publish\win-x64"
$installerOutput = Join-Path $artifacts "installer"

if (Test-Path -LiteralPath $artifacts) { Remove-Item -LiteralPath $artifacts -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publish, $installerOutput | Out-Null

Invoke-Native "dotnet" @("restore", $solution)
Invoke-Native "dotnet" @("build", $solution, "-c", "Release", "--no-restore")
if (-not $SkipTests) {
    Invoke-Native "dotnet" @("test", $testProject, "-c", "Release", "--no-build", "--no-restore")
}

Invoke-Native "dotnet" @(
    "publish", $project, "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=false",
    "-p:DebugType=None", "-p:DebugSymbols=false", "-o", $publish
)
$appExe = Join-Path $publish "LotroPluginChecker.exe"
if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) { throw "Publish did not produce $appExe." }

$publishLite = Join-Path $artifacts "publish\win-x64-lite"
New-Item -ItemType Directory -Force -Path $publishLite | Out-Null
Invoke-Native "dotnet" @(
    "publish", $project, "-c", "Release", "-r", "win-x64", "--self-contained", "false",
    "-p:PublishSingleFile=true",
    "-p:DebugType=None", "-p:DebugSymbols=false", "-o", $publishLite
)
$appLiteExe = Join-Path $publishLite "LotroPluginChecker.exe"
if (-not (Test-Path -LiteralPath $appLiteExe -PathType Leaf)) { throw "Publish did not produce $appLiteExe." }

$signScript = Join-Path $PSScriptRoot "sign.ps1"
$signParameters = @{
    Path = @($appExe, $appLiteExe)
    PfxPath = $PfxPath
    PfxPassword = $PfxPassword
    Thumbprint = $Thumbprint
    TimestampUrl = $TimestampUrl
    RequireSignature = $RequireSignature
}
$exeSigned = [bool](& $signScript @signParameters)

$portableName = "LotroPluginChecker-$Version-portable-win-x64.zip"
$portablePath = Join-Path $artifacts $portableName
$portableStage = Join-Path $artifacts "portable-staging"
New-Item -ItemType Directory -Force -Path $portableStage | Out-Null
Copy-Item -Path (Join-Path $publish "*") -Destination $portableStage -Recurse -Force
[System.IO.File]::WriteAllText((Join-Path $portableStage "portable.flag"),
    "Portable edition: settings, cache, backups and WebView2 data are stored in the data folder next to this executable.`r`n",
    (New-Object System.Text.UTF8Encoding($false)))
Compress-Archive -Path (Join-Path $portableStage "*") -DestinationPath $portablePath -CompressionLevel Optimal
Remove-Item -LiteralPath $portableStage -Recurse -Force

$portableLiteName = "LotroPluginChecker-$Version-portable-lite-win-x64.zip"
$portableLitePath = Join-Path $artifacts $portableLiteName
$portableLiteStage = Join-Path $artifacts "portable-lite-staging"
New-Item -ItemType Directory -Force -Path $portableLiteStage | Out-Null
Copy-Item -Path (Join-Path $publishLite "*") -Destination $portableLiteStage -Recurse -Force
[System.IO.File]::WriteAllText((Join-Path $portableLiteStage "portable.flag"),
    "Portable edition (framework-dependent): requires .NET Desktop Runtime 10 x64 (.NET SDK is not required). Settings, cache, backups and WebView2 data are stored in the data folder next to this executable.`r`n",
    (New-Object System.Text.UTF8Encoding($false)))
Compress-Archive -Path (Join-Path $portableLiteStage "*") -DestinationPath $portableLitePath -CompressionLevel Optimal
Remove-Item -LiteralPath $portableLiteStage -Recurse -Force

$installerExe = $null
$installerSigned = $false
if (-not $SkipInstaller) {
    $iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $isccPath = if ($iscc) { $iscc.Source } else { $null }
    if (-not $isccPath) {
        $candidates = @(
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        )
        $isccPath = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    }
    if (-not $isccPath) { throw "Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isdl.php." }

    $iss = Join-Path $root "installer\LotroPluginChecker.iss"
    Invoke-Native $isccPath @(
        "/DMyAppVersion=$Version", "/DMyAppVersionNumeric=$numericVersion",
        "/DMyAppSourceDir=$publish", "/DMyAppOutputDir=$installerOutput", $iss
    )
    $installerExe = Join-Path $installerOutput "LotroPluginChecker-Setup-$Version.exe"
    if (-not (Test-Path -LiteralPath $installerExe -PathType Leaf)) { throw "Inno Setup did not produce $installerExe." }
    $installerSignParameters = $signParameters.Clone()
    $installerSignParameters.Path = @($installerExe)
    $installerSigned = [bool](& $signScript @installerSignParameters)
}

# Release notes are the changelog section for this version, plus an explicit
# unsigned-build notice when no certificate is configured.
$lines = Get-Content -LiteralPath $changelog -Encoding UTF8
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match ("^## \[" + [regex]::Escape($Version) + "\]")) { $start = $i + 1; break }
}
if ($start -lt 0) { throw "Could not locate the $Version changelog section." }
$end = $lines.Count
for ($i = $start; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^## \[') { $end = $i; break }
}
$notes = (@($lines[$start..($end - 1)] | Where-Object { $_ -notmatch '^\[[^\]]+\]:\s' }) -join "`n").Trim() + "`n"
if (-not $exeSigned) {
    $notes += "`n---`n`n**Unsigned build:** no code-signing certificate was configured for this release. Windows SmartScreen may warn on first launch; verify the SHA-256 checksums before running.`n"
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $artifacts "RELEASE_NOTES.md"), $notes, $utf8NoBom)

$checksumFiles = @($portableLitePath, $portablePath)
if ($installerExe) { $checksumFiles = @($installerExe) + $checksumFiles }
$checksumLines = foreach ($file in $checksumFiles) {
    "{0}  {1}" -f (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path -Leaf $file)
}
[System.IO.File]::WriteAllText((Join-Path $artifacts "SHA256SUMS.txt"), (($checksumLines -join "`n") + "`n"), $utf8NoBom)

Write-Host ""
Write-Host "Artifacts in $artifacts"
Write-Host "  Version: $Version ($numericVersion)"
Write-Host "  Application signed: $exeSigned"
Write-Host "  Installer: $(if ($installerExe) { $installerExe } else { 'skipped' }) (signed: $installerSigned)"
Write-Host "  Portable: $portablePath"
Write-Host "  Portable (lite, .NET Desktop Runtime required): $portableLitePath"
