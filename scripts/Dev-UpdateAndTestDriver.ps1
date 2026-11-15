<#
.SYNOPSIS
    Developer helper: updates the installed driver from the repository build and
    runs an automatic 3-monitor smoke test (no user interaction needed).

.DESCRIPTION
    Requires administrator rights (requests elevation). Does NOT touch
    certificates, boot settings or anything else - it only updates the
    already trusted ScreenSplitter driver package, creates 3 test monitors,
    records `sstool status` after 10 s and removes the monitors again.
    Result: %TEMP%\ScreenSplitter-DevTest.log
#>
param([int]$Seconds = 10, [string]$RenderLuid = '', [switch]$NoUpdate)

$log = Join-Path $env:TEMP 'ScreenSplitter-DevTest.log'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Seconds', $Seconds)
    if ($RenderLuid) { $argList += @('-RenderLuid', $RenderLuid) }
    if ($NoUpdate) { $argList += '-NoUpdate' }
    $p = Start-Process powershell.exe -ArgumentList $argList -Verb RunAs -Wait -PassThru -WindowStyle Minimized
    exit $p.ExitCode
}

$root = Split-Path -Parent $PSScriptRoot
$ss = Join-Path $root 'bin\x64\Release\sstool.exe'
$inf = Join-Path $root 'bin\x64\Release\DriverPackage\ScreenSplitterIdd.inf'

Start-Transcript -Path $log -Force | Out-Null
try {
    if (-not $NoUpdate) {
        "== update driver"
        & $ss install $inf
        Start-Sleep -Seconds 3
    }
    if ($RenderLuid) {
        "== preferred render adapter $RenderLuid"
        & $ss renderadapter $RenderLuid
        Start-Sleep -Seconds 1
    }
    "== status before"
    & $ss status
    "== create 3 monitors"
    & $ss set 1280x720@60 1280x720@60 1280x720@60
    Start-Sleep -Seconds $Seconds
    "== status after $Seconds s"
    & $ss status
}
finally {
    "== remove monitors"
    & $ss clear
    Start-Sleep -Seconds 2
    & $ss status
    Stop-Transcript | Out-Null
}
