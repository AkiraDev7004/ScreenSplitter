<#
.SYNOPSIS
    Installs the ScreenSplitter virtual display driver (requires administrator rights).

.DESCRIPTION
    1. Imports the public driver certificate (ScreenSplitter.cer) into the
       LocalMachine "Trusted Root Certification Authorities" and
       "Trusted Publishers" stores. For a user-mode (UMDF) driver this is
       sufficient on most systems - test signing is NOT required.
    2. Creates the root-enumerated device and installs the driver via sstool.exe.

    If the installation fails with a trust/signature error, enable test signing
    with Enable-TestSigning.ps1, reboot and run this script again.

.PARAMETER PackageDir
    Folder containing ScreenSplitterIdd.inf/.dll/.cat and ScreenSplitter.cer.
    Defaults to the installed location or the repository build output.
#>
[CmdletBinding()]
param(
    [string]$PackageDir,
    [string]$SsTool
)

$ErrorActionPreference = 'Stop'

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Admin)) {
    Write-Host 'Requesting administrator rights ...'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($PackageDir) { $argList += @('-PackageDir', "`"$PackageDir`"") }
    if ($SsTool) { $argList += @('-SsTool', "`"$SsTool`"") }
    $p = Start-Process powershell.exe -ArgumentList $argList -Verb RunAs -Wait -PassThru
    exit $p.ExitCode
}

$here = $PSScriptRoot
$candidates = @(
    (Join-Path $here '..\Driver'),                              # installed layout
    (Join-Path $here '..\bin\x64\Release\DriverPackage'),       # repository layout
    (Join-Path $here '..\bin\x64\Debug\DriverPackage')
)
if (-not $PackageDir) { $PackageDir = $candidates | Where-Object { Test-Path (Join-Path $_ 'ScreenSplitterIdd.inf') } | Select-Object -First 1 }
if (-not $PackageDir) { throw 'Driver package not found. Build it with build\Build-All.ps1 or pass -PackageDir.' }
$PackageDir = (Resolve-Path $PackageDir).Path

if (-not $SsTool) {
    $SsTool = @((Join-Path $here '..\sstool.exe'), (Join-Path $here '..\bin\x64\Release\sstool.exe'), (Join-Path $PackageDir '..\sstool.exe')) |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $SsTool) { throw 'sstool.exe not found.' }

Write-Host "Driver package: $PackageDir"

$cer = Join-Path $PackageDir 'ScreenSplitter.cer'
if (Test-Path $cer) {
    foreach ($store in 'Root', 'TrustedPublisher') {
        Write-Host "Importing certificate into LocalMachine\$store ..."
        Import-Certificate -FilePath $cer -CertStoreLocation "Cert:\LocalMachine\$store" | Out-Null
    }
} else {
    Write-Warning "ScreenSplitter.cer not found - assuming the driver is signed by a trusted publisher."
}

& $SsTool install (Join-Path $PackageDir 'ScreenSplitterIdd.inf')
$code = $LASTEXITCODE
switch ($code) {
    0 { Write-Host 'Driver installed.' -ForegroundColor Green }
    3 { Write-Host 'Driver installed. Please reboot to finish the installation.' -ForegroundColor Yellow }
    default {
        Write-Host "Driver installation failed (exit code $code)." -ForegroundColor Red
        Write-Host 'If Windows rejected the signature, run scripts\Enable-TestSigning.ps1, reboot and try again.'
    }
}
exit $code
