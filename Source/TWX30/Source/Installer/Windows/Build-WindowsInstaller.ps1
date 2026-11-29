param(
    [ValidateSet('x64', 'arm64')]
    [string]$Architecture = 'x64',

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$ProgramDirDefault = 'C:\twxproxy',

    [string]$MombotReleaseSource = ''
)

$ErrorActionPreference = 'Stop'

$isRunningOnWindows = $false
if (Get-Variable -Name IsWindows -ErrorAction SilentlyContinue) {
    $isRunningOnWindows = [bool]$IsWindows
} else {
    $isRunningOnWindows = ($env:OS -eq 'Windows_NT')
}

if (-not $isRunningOnWindows) {
    throw 'Build-WindowsInstaller.ps1 must be run on Windows.'
}

function Invoke-ReleaseDotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$ErrorMessage
    )

    # The SDK resolver looks for global.json from the working directory.
    Push-Location -LiteralPath $sourceRoot
    try {
        & dotnet @Arguments
        if ($LASTEXITCODE -ne 0) {
            throw $ErrorMessage
        }
    } finally {
        Pop-Location
    }
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceRoot = Resolve-Path (Join-Path $scriptRoot '..\..')
$repoRoot = Resolve-Path (Join-Path $sourceRoot '..')
$sdkVersion = (Get-Content -LiteralPath (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
Write-Host "==> Checking .NET SDK ($sdkVersion)"
Invoke-ReleaseDotNet -Arguments @('--version') -ErrorMessage "Install the .NET SDK $sdkVersion pinned in global.json."

if ([string]::IsNullOrWhiteSpace($MombotReleaseSource)) {
    $MombotReleaseSource = $env:MOMBOT_RELEASE_SOURCE
}
if ([string]::IsNullOrWhiteSpace($MombotReleaseSource)) {
    $MombotReleaseSource = 'C:\tw2002\mombot\mombot5.0\Release\mombot'
}
$mombotReleaseSourcePath = (Resolve-Path -LiteralPath $MombotReleaseSource).ProviderPath
$payloadRoot = Join-Path $scriptRoot "artifacts\$Architecture\payload"
$programDirPayload = Join-Path $payloadRoot 'ProgramDir'
$scriptsPayload = Join-Path $payloadRoot 'scripts'
$mtcPayload = Join-Path $payloadRoot 'MTC'
$twxpPayload = Join-Path $payloadRoot 'TWXP'
$outputRoot = Join-Path $scriptRoot "artifacts\$Architecture"
$rid = "win-$Architecture"
$twxpRid = if ($Architecture -eq 'x64') { 'win-x64' } else { 'win-arm64' }
$twxdbSource = Join-Path $repoRoot "bin\$rid\twxdb-assistant"
$twxdbBuilder = Join-Path $repoRoot 'twxdb-assistant\scripts\build_portable.py'
$wixProject = Join-Path $scriptRoot 'TWXWindowsInstaller.wixproj'
$sourceControlBuildProperties = @(
    '-p:EnableSourceControlManagerQueries=false',
    '-p:ContinuousIntegrationBuild=false'
)

Write-Host "==> Building TWXDB Assistant payload ($rid)"
& python $twxdbBuilder --rid $rid
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $twxdbSource)) {
    throw "TWXDB Assistant payload build failed for $rid."
}

Write-Host "==> Cleaning payload for $Architecture"
Remove-Item $payloadRoot -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $programDirPayload, $scriptsPayload, $mtcPayload, $twxpPayload | Out-Null

Write-Host "==> Staging Mombot scripts payload from $mombotReleaseSourcePath"
$mombotPayload = Join-Path $scriptsPayload 'mombot'
New-Item -ItemType Directory -Force -Path $mombotPayload | Out-Null
Get-ChildItem -LiteralPath $mombotReleaseSourcePath -Force | Copy-Item -Destination $mombotPayload -Recurse -Force

Write-Host "==> Staging TWXDB Assistant payload"
$twxdbPayload = Join-Path $programDirPayload 'bin\twxdb-assistant'
$modelsPayload = Join-Path $programDirPayload 'models'
New-Item -ItemType Directory -Force -Path $twxdbPayload, $modelsPayload | Out-Null
Get-ChildItem -LiteralPath $twxdbSource -Force |
    Where-Object { $_.Name -notin @('model', 'manifest.json') } |
    Copy-Item -Destination $twxdbPayload -Recurse -Force
Copy-Item -LiteralPath (Join-Path $twxdbSource 'model\twxdb-assistant-q4_k_m.gguf') -Destination $modelsPayload

Write-Host "==> Publishing MTC ($rid) - single-file self-contained"
Invoke-ReleaseDotNet -Arguments @(
    'publish',
    (Join-Path $sourceRoot 'MTC\MTC.csproj'),
    '-c', $Configuration,
    '-r', $rid,
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    $sourceControlBuildProperties,
    '-o', $mtcPayload
) -ErrorMessage "MTC publish failed for $rid."

Write-Host "==> Publishing TWXC ($rid) - NativeAOT"
try {
    Invoke-ReleaseDotNet -Arguments @(
        'publish',
        (Join-Path $sourceRoot 'TWXC\TWXC.csproj'),
        '-c', $Configuration,
        '-r', $rid,
        '-p:PublishAot=true',
        $sourceControlBuildProperties,
        '-o', $programDirPayload
    ) -ErrorMessage "TWXC NativeAOT publish failed for $rid."
} catch {
    Write-Warning "TWXC NativeAOT publish failed for $rid. Falling back to single-file self-contained."
    Invoke-ReleaseDotNet -Arguments @(
        'publish',
        (Join-Path $sourceRoot 'TWXC\TWXC.csproj'),
        '-c', $Configuration,
        '-r', $rid,
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        $sourceControlBuildProperties,
        '-o', $programDirPayload
    ) -ErrorMessage "TWXC fallback publish failed for $rid."
}

Write-Host "==> Publishing TWXD ($rid) - NativeAOT"
try {
    Invoke-ReleaseDotNet -Arguments @(
        'publish',
        (Join-Path $sourceRoot 'TWXD\TWXD.csproj'),
        '-c', $Configuration,
        '-r', $rid,
        '-p:PublishAot=true',
        $sourceControlBuildProperties,
        '-o', $programDirPayload
    ) -ErrorMessage "TWXD NativeAOT publish failed for $rid."
} catch {
    Write-Warning "TWXD NativeAOT publish failed for $rid. Falling back to single-file self-contained."
    Invoke-ReleaseDotNet -Arguments @(
        'publish',
        (Join-Path $sourceRoot 'TWXD\TWXD.csproj'),
        '-c', $Configuration,
        '-r', $rid,
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        $sourceControlBuildProperties,
        '-o', $programDirPayload
    ) -ErrorMessage "TWXD fallback publish failed for $rid."
}

Write-Host "==> Publishing TWXP ($twxpRid) - single-file self-contained"
Invoke-ReleaseDotNet -Arguments @(
    'publish',
    (Join-Path $sourceRoot 'TWXP\TWXP.csproj'),
    '-c', $Configuration,
    '-r', $twxpRid,
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    $sourceControlBuildProperties,
    '-o', $twxpPayload
) -ErrorMessage "TWXP publish failed for $twxpRid."

Write-Host "==> Building MSI ($Architecture)"
Invoke-ReleaseDotNet -Arguments @(
    'build', $wixProject,
    '-c', $Configuration,
    "-p:InstallerPlatform=$Architecture",
    "-p:ProgramDirDefault=$ProgramDirDefault",
    "-p:PayloadRoot=$payloadRoot",
    $sourceControlBuildProperties,
    '-p:SuppressValidation=true'
) -ErrorMessage "Installer build failed for $Architecture."

$builtMsi = Join-Path $scriptRoot "bin\$Configuration\$Architecture\TWXProxy-$Architecture.msi"
$finalMsi = Join-Path $outputRoot "TWXProxy-$Architecture.msi"
$repoBinRoot = Join-Path $repoRoot 'bin'
$repoBinMsi = Join-Path $repoBinRoot "twx30-win-$Architecture.msi"

if (-not (Test-Path $builtMsi)) {
    throw "Installer build completed but MSI was not found at $builtMsi"
}

New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null
Copy-Item $builtMsi $finalMsi -Force
New-Item -ItemType Directory -Force -Path $repoBinRoot | Out-Null
Copy-Item $builtMsi $repoBinMsi -Force

Write-Host ''
Write-Host "==> Done: $finalMsi"
Write-Host "==> Copied to: $repoBinMsi"
