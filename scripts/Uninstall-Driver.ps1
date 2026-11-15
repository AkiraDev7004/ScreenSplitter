<#
.SYNOPSIS
    Removes the ScreenSplitter virtual display driver (requires administrator rights).

.PARAMETER RemoveCertificate
    Also removes the ScreenSplitter certificate from the LocalMachine
    "Root" and "TrustedPublisher" stores.
#>
[CmdletBinding()]
param(
    [switch]$RemoveCertificate,
    [string]$SsTool
)

$ErrorActionPreference = 'Stop'

$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($RemoveCertificate) { $argList += '-RemoveCertificate' }
    if ($SsTool) { $argList += @('-SsTool', "`"$SsTool`"") }
    $p = Start-Process powershell.exe -ArgumentList $argList -Verb RunAs -Wait -PassThru
    exit $p.ExitCode
}

$here = $PSScriptRoot
if (-not $SsTool) {
    $SsTool = @((Join-Path $here '..\sstool.exe'), (Join-Path $here '..\bin\x64\Release\sstool.exe'), (Join-Path $here '..\bin\x64\Debug\sstool.exe')) |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $SsTool) { throw 'sstool.exe not found.' }

& $SsTool uninstall
$code = $LASTEXITCODE

if ($RemoveCertificate) {
    foreach ($store in 'Root', 'TrustedPublisher') {
        Get-ChildItem "Cert:\LocalMachine\$store" | Where-Object { $_.Subject -eq 'CN=ScreenSplitter Driver Signing' } | ForEach-Object {
            Write-Host "Removing certificate $($_.Thumbprint) from LocalMachine\$store"
            Remove-Item $_.PSPath
        }
    }
}

if ($code -eq 3) { Write-Host 'Please reboot to complete the removal.' -ForegroundColor Yellow }
elseif ($code -eq 0) { Write-Host 'Driver removed.' -ForegroundColor Green }
exit $code
