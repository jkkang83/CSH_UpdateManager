# Run in 64-bit Windows PowerShell as administrator, after reviewing source.
# New isolated TEST copy only; refuses to replace existing pilot installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$LauncherBuild,
    [Parameter(Mandatory=$true)][string]$TestRelease,
    [Parameter(Mandatory=$true)][string]$TrustedSigner,
    [string]$TestName = 'TEST_Phase26'
)
$ErrorActionPreference = 'Stop'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($id)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run Windows PowerShell as administrator.'
}
if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
    throw 'Use 64-bit Windows PowerShell.'
}
if ($TestName -notmatch '^TEST_[A-Za-z0-9_-]+$' -or $TestName -match '_Backup_') { throw 'Invalid TEST name.' }
$source = (Resolve-Path -LiteralPath $LauncherBuild).ProviderPath
$release = (Resolve-Path -LiteralPath $TestRelease).ProviderPath
$certificate = (Resolve-Path -LiteralPath $TrustedSigner).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $source 'ActRO_UpdateManager.exe') -PathType Leaf)) { throw 'Launcher build missing.' }
if (-not (Test-Path -LiteralPath (Join-Path $release 'CSH030Ex.exe') -PathType Leaf)) { throw 'Inspection executable missing.' }
if ([IO.Path]::GetExtension($certificate) -ne '.cer') { throw 'Public CER only. Do not copy private keys.' }
if (Test-Path -LiteralPath (Join-Path $release '.actro-update-pending.json')) { throw 'Select a clean TEST source; pending recovery marker found.' }
# Do not copy directory aliases/junctions from either source.
foreach ($dir in @($source, $release)) {
    $item = Get-Item -LiteralPath $dir -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $dir" }
    $found = Get-ChildItem -LiteralPath $dir -Force -Recurse | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1
    if ($found) { throw "Reparse point: $($found.FullName)" }
}
$root = Join-Path $env:ProgramFiles 'ActRO_CSH_UpdatePilot'
if (Test-Path -LiteralPath $root) { throw "Existing pilot folder: $root. No files changed." }
function Invoke-Icacls {
    param([string[]]$AclArgs)
    & icacls.exe @AclArgs
    if ($LASTEXITCODE -ne 0) { throw "icacls failed: $LASTEXITCODE" }
}
New-Item -ItemType Directory -Path $root | Out-Null
# Only SYSTEM and Administrators may modify; ordinary Users read and execute.
Invoke-Icacls -AclArgs @($root,'/inheritance:r','/grant:r','*S-1-5-32-544:(OI)(CI)F','*S-1-5-18:(OI)(CI)F','*S-1-5-32-545:(OI)(CI)RX')
$launcher = Join-Path $root 'Launcher'
$targets = Join-Path $root 'Targets'
$test = Join-Path $targets $TestName
New-Item -ItemType Directory -Path $launcher,$targets,$test | Out-Null
# Copy from approved build and approved non-operating inspection copy; never alter source.
Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $launcher -Recurse
Get-ChildItem -LiteralPath $release -Force | Copy-Item -Destination $test -Recurse
Copy-Item -LiteralPath $certificate -Destination (Join-Path $launcher 'TrustedSigner.cer') -Force
Invoke-Icacls -AclArgs @($launcher,'/reset','/T')
Invoke-Icacls -AclArgs @($targets,'/reset','/T')
Invoke-Icacls -AclArgs @($root,'/setowner','*S-1-5-32-544','/T')
Write-Host "Launcher: $(Join-Path $launcher 'ActRO_UpdateManager.exe')"
Write-Host "Target:   $(Join-Path $test 'CSH030Ex.exe')"
Write-Host 'Close this elevated PowerShell. Launch from ordinary Explorer and select the TEST target.'
