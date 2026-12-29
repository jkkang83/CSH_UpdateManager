# Windows PowerShell 5.1 x64, elevated. Existing TEST Release path is retained.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$LauncherBuild,
    [Parameter(Mandatory=$true)][string]$TestRelease,
    [Parameter(Mandatory=$true)][string]$TrustedSigner
)
$ErrorActionPreference = 'Stop'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]::new($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run PowerShell as administrator.' }
if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) { throw 'Use 64-bit Windows PowerShell.' }
$source = (Resolve-Path -LiteralPath $LauncherBuild).ProviderPath
$release = (Resolve-Path -LiteralPath $TestRelease).ProviderPath.TrimEnd('\')
$cert = (Resolve-Path -LiteralPath $TrustedSigner).ProviderPath
$exe = Join-Path $release 'CSH030Ex.exe'
$leaf = Split-Path -Leaf $release
$backup = $release + '_ActRO261_Backups'
$root = Join-Path $env:ProgramFiles 'ActRO_CSH_UpdatePilot_261'
$launcher = Join-Path $root 'Launcher'
if ($leaf -notmatch '^TEST_' -or $leaf -match '_Backup_|_ActRO261_Backups$') { throw 'Existing TEST_ Release directory only.' }
if (-not [IO.File]::Exists($exe) -or -not [IO.File]::Exists((Join-Path $source 'ActRO_UpdateManager.exe'))) { throw 'Executable missing.' }
if ([IO.Path]::GetExtension($cert) -ine '.cer') { throw 'Public CER only.' }
if (([IO.DriveInfo]::new([IO.Path]::GetPathRoot($release))).DriveFormat -ne 'NTFS') { throw 'Local NTFS TEST volume required.' }
if (([IO.DriveInfo]::new([IO.Path]::GetPathRoot($release))).DriveType -ne 'Fixed') { throw 'Local fixed disk required.' }
if ($source.StartsWith($release + '\',[StringComparison]::OrdinalIgnoreCase) -or $source -ieq $release -or $release.StartsWith($source + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Launcher build and TEST folder must be separate.' }
if ((Test-Path -LiteralPath $root) -or (Test-Path -LiteralPath $backup)) { throw 'Existing Phase 2.6.1 installation or backup path. No changes made. Do not delete existing backups.' }
if (Test-Path -LiteralPath (Join-Path $release '.actro-update-pending.json')) { throw 'Pending recovery: recover with previous version first.' }
if (Get-Process -Name CSH030Ex,ActRO_UpdateManager -ErrorAction SilentlyContinue) { throw 'Close all inspection programs and Launchers first.' }
# Reject reparse points, and hard-linked files (ACL change would affect all aliases).
if (-not ('ActRO261File' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class ActRO261File {
    [StructLayout(LayoutKind.Sequential)]
    private struct Info {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info info);
    public static bool SingleLink(string path) {
        using (var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            Info i;
            return GetFileInformationByHandle(f.SafeFileHandle, out i) && i.Links == 1;
        }
    }
}
'@
}
function Check-Ancestors([string]$path) {
    $item = Get-Item -LiteralPath $path -Force
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $($item.FullName)" }
        if ($item -is [IO.FileInfo]) { $item = $item.Directory } else { $item = $item.Parent }
    }
}
function Check-Tree([string]$path, [bool]$checkLinks) {
    Check-Ancestors $path
    # Do not recursively enumerate through a junction.
    foreach ($entry in Get-ChildItem -LiteralPath $path -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $($entry.FullName)" }
        if ($entry.PSIsContainer) { Check-Tree $entry.FullName $checkLinks }
        elseif ($checkLinks -and -not [ActRO261File]::SingleLink($entry.FullName)) { throw "Hard link or unreadable file: $($entry.FullName)" }
    }
}
Check-Tree $source $false
Check-Tree $release $true
Check-Ancestors $cert
Write-Host "Existing TEST target (no move / no copy): $release"
Write-Host "New same-volume backup directory: $backup"
Write-Host "Protected Launcher: $launcher"
Write-Host 'The TEST directory and its descendants will become administrator-owned. Ordinary users receive read/execute only.'
Write-Host 'Back up TEST data separately first. Existing backups beside the TEST directory are not modified or imported.'
if ((Read-Host 'Type APPLY to authorize these ACL changes') -cne 'APPLY') { throw 'Cancelled, no files changed.' }
function Invoke-Icacls([string[]]$AclArgs) {
    & icacls.exe @AclArgs
    if ($LASTEXITCODE -ne 0) { throw "icacls failed: $LASTEXITCODE" }
}
function Protect-Root([string]$dir) {
    # Replace the root DACL, not merely inherited grants. SID-based for localized Windows.
    Invoke-Icacls @($dir,'/setowner','*S-1-5-32-544')
    $acl = Get-Acl -LiteralPath $dir
    $acl.SetAccessRuleProtection($true,$false)
    foreach ($rule in @($acl.Access)) { $acl.RemoveAccessRuleAll($rule) }
    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    foreach ($sid in @('S-1-5-32-544','S-1-5-18','S-1-5-32-545')) {
        $rights = if ($sid -eq 'S-1-5-32-545') { 'ReadAndExecute' } else { 'FullControl' }
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            [Security.Principal.SecurityIdentifier]::new($sid), [Security.AccessControl.FileSystemRights]$rights, $inherit, [Security.AccessControl.PropagationFlags]::None, [Security.AccessControl.AccessControlType]::Allow)
        $acl.AddAccessRule($rule)
    }
    Set-Acl -LiteralPath $dir -AclObject $acl
}
New-Item -ItemType Directory -Path $root | Out-Null
Protect-Root $root
# Save DACLs for administrator recovery; this is not a data/owner backup.
Invoke-Icacls @($release,'/save',(Join-Path $root 'OriginalTestDacl.txt'),'/T')
New-Item -ItemType Directory -Path $launcher | Out-Null
Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $launcher -Recurse
Copy-Item -LiteralPath $cert -Destination (Join-Path $launcher 'TrustedSigner.cer') -Force
New-Item -ItemType Directory -Path $backup | Out-Null
Protect-Root $backup
Protect-Root $release
# Reset descendants only (not the newly protected root), then set their owner.
foreach ($entry in Get-ChildItem -LiteralPath $release -Force) {
    Invoke-Icacls @($entry.FullName,'/reset','/T')
}
Invoke-Icacls @($release,'/setowner','*S-1-5-32-544','/T')
[IO.File]::WriteAllText((Join-Path $launcher 'RegisteredTarget.txt'),$exe,([Text.UTF8Encoding]::new($false)))
Invoke-Icacls @($launcher,'/reset','/T')
Invoke-Icacls @($root,'/setowner','*S-1-5-32-544','/T')
Write-Host "Launcher: $(Join-Path $launcher 'ActRO_UpdateManager.exe')"
Write-Host "Target:   $exe"
Write-Host 'Close elevated PowerShell. Start installed Launcher from ordinary Explorer, select the existing TEST executable, then prepare administrator work.'
