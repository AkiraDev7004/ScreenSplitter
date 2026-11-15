<#
.SYNOPSIS
    Driver smoke test: creates 3 fixed virtual monitors, shows the status,
    waits for a key press and removes them again (requires administrator rights).

.DESCRIPTION
    Use this right after Install-Driver.ps1. While the monitors exist they are
    visible in Settings > System > Display. Pressing Enter (or closing the
    window) removes them; the real display configuration comes back.

.PARAMETER Modes
    Monitor modes, default: three times 1280x720@60.
#>
[CmdletBinding()]
param(
    [string[]]$Modes = @('1280x720@60', '1280x720@60', '1280x720@60'),
    [int]$AutoRemoveSeconds = 0
)

$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-AutoRemoveSeconds', $AutoRemoveSeconds, '-Modes') + $Modes
    $p = Start-Process powershell.exe -ArgumentList $a -Verb RunAs -Wait -PassThru
    exit $p.ExitCode
}

$here = $PSScriptRoot
$ss = @((Join-Path $here '..\sstool.exe'), (Join-Path $here '..\bin\x64\Release\sstool.exe')) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $ss) { throw 'sstool.exe not found.' }

$log = Join-Path $env:TEMP 'ScreenSplitter-DriverTest.log'
Start-Transcript -Path $log -Force | Out-Null
try {
    & $ss isinstalled
    if ($LASTEXITCODE) { throw 'ScreenSplitter driver is not installed - run scripts\Install-Driver.ps1 first.' }
    & $ss set @Modes
    if ($LASTEXITCODE) { throw "sstool set failed ($LASTEXITCODE)" }
    Start-Sleep -Seconds 3
    & $ss status
    Add-Type -AssemblyName System.Windows.Forms
    Write-Host "`nScreens seen by Windows:"
    [System.Windows.Forms.Screen]::AllScreens | ForEach-Object { '  {0}  {1}  primary={2}' -f $_.DeviceName, $_.Bounds, $_.Primary } | Write-Host

    if ($AutoRemoveSeconds -gt 0) {
        Write-Host "`nRemoving monitors in $AutoRemoveSeconds s ..."
        Start-Sleep -Seconds $AutoRemoveSeconds
    } else {
        Read-Host "`nCheck Settings > System > Display, then press Enter to remove the virtual monitors"
    }
}
finally {
    & $ss clear
    Stop-Transcript | Out-Null
    Write-Host "Log written to $log"
}
