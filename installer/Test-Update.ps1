<#
.SYNOPSIS
    Installs the setup and updates the installation exactly like the program does.

.DESCRIPTION
    For build servers and test machines only: installs the driver, its certificate and
    the service, and leaves them installed.
#>
param(
    [Parameter(Mandatory)] [string]$Setup,
    [string]$Screenshot,
    # Install this older setup first instead of the new one.
    [string]$Previous
)
$ErrorActionPreference = 'Stop'
$app = "$env:ProgramFiles\ScreenSplitter\ScreenSplitter.exe"
$log = Join-Path $env:TEMP 'ss-update-test'
New-Item -ItemType Directory -Path $log -Force | Out-Null
$script:failed = $false
function Assert-That([string]$What, [bool]$Ok) {
    if ($Ok) { Write-Host "ok   $What" } else { Write-Host "FAIL $What"; $script:failed = $true }
}
# The setup only gives the start command, the service needs a moment after it.
function Assert-ServiceRuns {
    $service = Get-Service ScreenSplitter -ErrorAction SilentlyContinue
    if ($service) { try { $service.WaitForStatus('Running', '00:00:15') } catch { } ; $service.Refresh() }
    Assert-That 'service is running' ($service -and $service.Status -eq 'Running')
}
function Show-Log([string]$File) {
    Get-Content $File | Select-String 'Exec |Message box|Error|error|Exception|not ' | ForEach-Object { '     ' + $_.Line.Substring(0, [Math]::Min(230, $_.Line.Length)) }
}

# Not "Start-Process -Wait": that also waits for the program the setup starts at the end.
function Invoke-Setup([string]$Arguments, [string]$LogFile, [string]$File = $Setup) {
    $p = Start-Process $File "$Arguments /SUPPRESSMSGBOXES /LOG=`"$LogFile`"" -PassThru
    $null = $p.Handle # otherwise ExitCode stays empty
    $ended = $p.WaitForExit(240000)
    Show-Log $LogFile
    Assert-That 'setup ended in time' $ended
    if ($ended) { Assert-That "setup ended with code $($p.ExitCode)" ($p.ExitCode -eq 0) } else { $p.Kill() }
}

if ($Previous) {
    Write-Host '== uninstall'
    Get-Process ScreenSplitter -ErrorAction SilentlyContinue | Stop-Process -Force
    $u = Start-Process "$env:ProgramFiles\ScreenSplitter\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru
    for ($i = 0; $i -lt 60 -and ((Test-Path $app) -or (Get-Service ScreenSplitter -ErrorAction SilentlyContinue)); $i++) { Start-Sleep 1 }
    $null = $u.WaitForExit(30000)
    Assert-That 'program and service were removed' (-not (Test-Path $app) -and -not (Get-Service ScreenSplitter -ErrorAction SilentlyContinue))
}

Write-Host '== fresh installation'
$first = if ($Previous) { $Previous } else { $Setup }
Invoke-Setup '/VERYSILENT /NORESTART' "$log\install.log" $first
Write-Host "     installed version: $((Get-Item $app).VersionInfo.FileVersion)"
Assert-ServiceRuns

if ($Screenshot) {
    $r = Start-Process $app "--render-test `"$Screenshot`"" -PassThru
    if (-not $r.WaitForExit(60000)) { $r.Kill() }
    Assert-That 'editor was drawn' (Test-Path $Screenshot)
}

Write-Host '== update while the program is running'
# A layout that is active must come back even if "start with Windows" is off.
$settings = "$env:ProgramData\ScreenSplitter\settings.json"
Stop-Service ScreenSplitter
$s = Get-Content $settings -Raw | ConvertFrom-Json
$s.startWithWindows = $false; $s.layoutActive = $true
$s | ConvertTo-Json | Set-Content $settings -Encoding ascii
$layout = '{"schemaVersion":1,"name":"t","target":{"devicePath":"none","friendlyName":"none","width":1920,"height":1080,"refreshHz":60},"monitors":[{"x":0,"y":0,"width":960,"height":1080,"isPrimary":true},{"x":960,"y":0,"width":960,"height":1080,"isPrimary":false}]}'
$layout | Set-Content "$env:ProgramData\ScreenSplitter\active-layout.json" -Encoding ascii
Start-Service ScreenSplitter
$old = Start-Process $app '--tray' -PassThru
Start-Sleep 5
Assert-That 'program is running before the update' (-not $old.HasExited)

# Same arguments and same open file as in UpdateController.cs.
$source = Get-Content (Join-Path $PSScriptRoot '..\src\ScreenSplitter.App\Services\UpdateController.cs') -Raw
$arguments = [regex]::Match($source, 'SetupArguments = "([^"]+)"').Groups[1].Value
Assert-That "updater arguments: $arguments" ($arguments -match '/NORESTART')
$hold = [IO.File]::Open($Setup, 'Open', 'Read', 'Read')
Invoke-Setup $arguments "$log\update.log"
$hold.Dispose()
Start-Sleep 5
Assert-That 'old program was ended' $old.HasExited
$expected = (Get-Item $Setup).VersionInfo.FileVersion.Trim()
$actual = (Get-Item $app).VersionInfo.FileVersion.Trim()
Assert-That "installed version is $actual, setup is $expected" ($actual -eq $expected)
Assert-That 'new program is running' ($null -ne (Get-Process ScreenSplitter -ErrorAction SilentlyContinue))
Assert-ServiceRuns
$serviceLog = Get-ChildItem "$env:ProgramData\ScreenSplitter\Logs" -Filter 'Service*.log' | ForEach-Object { Get-Content $_.FullName -Tail 25 }
$serviceLog | ForEach-Object { '     ' + $_ }
$start = ($serviceLog | Select-String 'Service started' | Select-Object -Last 1).LineNumber
Assert-That 'service tried to bring the layout back' (-not ($serviceLog | Select-Object -Skip $start | Select-String 'nothing to do'))
Get-ChildItem "$env:ProgramData\ScreenSplitter\Logs", "$env:LOCALAPPDATA\ScreenSplitter" -Filter 'App*.log' -Recurse -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 12 } | ForEach-Object { '     ' + $_ }

if ($script:failed) { exit 1 }
