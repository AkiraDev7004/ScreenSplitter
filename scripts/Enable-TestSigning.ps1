<#
.SYNOPSIS
    Enables Windows test signing mode (bcdedit /set testsigning on).

.DESCRIPTION
    Only needed if Windows refuses to install the self-signed ScreenSplitter
    driver even after its certificate was imported (Install-Driver.ps1).

    IMPORTANT
      * For driver development only. Games with Easy Anti-Cheat (e.g. Rust) and
        others do not start while this mode is on.
      * Secure Boot must be DISABLED in the UEFI/BIOS setup, otherwise
        bcdedit refuses to change the setting.
      * If BitLocker / device encryption is active, changing Secure Boot can
        trigger BitLocker recovery on the next start. Make sure you have your
        recovery key (https://account.microsoft.com/devices/recoverykey).
      * A reboot is required. Afterwards Windows shows "Test Mode" in the
        lower right corner of the desktop.
#>
[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', "`"$PSCommandPath`"")
    if ($Force) { $a += '-Force' }
    Start-Process powershell.exe -ArgumentList $a -Verb RunAs
    exit
}

try {
    if (Confirm-SecureBootUEFI) {
        Write-Host 'Secure Boot is ENABLED. Disable it in the UEFI/BIOS setup first, then run this script again.' -ForegroundColor Red
        exit 1
    }
} catch {
    Write-Host 'Secure Boot state could not be determined (legacy BIOS?) - continuing.'
}

$bl = Get-CimInstance -Namespace root\cimv2\Security\MicrosoftVolumeEncryption -ClassName Win32_EncryptableVolume -ErrorAction SilentlyContinue |
    Where-Object { $_.DriveLetter -eq $env:SystemDrive -and $_.ProtectionStatus -eq 1 }
if ($bl -and -not $Force) {
    Write-Host 'BitLocker is active on the system drive. Make sure you have your recovery key before continuing.' -ForegroundColor Yellow
    $answer = Read-Host 'Continue? (y/N)'
    if ($answer -notmatch '^[yYjJ]') { exit 1 }
}

bcdedit /set testsigning on
if ($LASTEXITCODE) { Write-Host 'bcdedit failed.' -ForegroundColor Red; exit $LASTEXITCODE }
Write-Host 'Test signing enabled. Please reboot your PC.' -ForegroundColor Green
