<#
.SYNOPSIS
    Disables Windows test signing mode (bcdedit /set testsigning off). Reboot afterwards.
#>
$ErrorActionPreference = 'Stop'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', "`"$PSCommandPath`"") -Verb RunAs
    exit
}
bcdedit /set testsigning off
if ($LASTEXITCODE) { Write-Host 'bcdedit failed.' -ForegroundColor Red; exit $LASTEXITCODE }
Write-Host 'Test signing disabled. Please reboot your PC.' -ForegroundColor Green
