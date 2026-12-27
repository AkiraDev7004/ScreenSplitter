<#
.SYNOPSIS
    Splits the real display with the installed ScreenSplitter and checks windows and mouse.

.DESCRIPTION
    For build servers and test machines only: activates a layout, opens fullscreen
    windows and moves the mouse. Never run it on a PC in use.
#>
param(
    [Parameter(Mandatory)] [string]$TestProgram,
    [string]$Screenshot
)
$ErrorActionPreference = 'Stop'
$app = "$env:ProgramFiles\ScreenSplitter"
$data = "$env:ProgramData\ScreenSplitter"
$log = "$data\Logs\Compositor.log"
Write-Host "== compositor $((Get-Item "$app\ScreenSplitter.exe").VersionInfo.FileVersion)"
Get-Process ScreenSplitter -ErrorAction SilentlyContinue | Stop-Process -Force
Stop-Service ScreenSplitter
Write-Host '     service stopped'
Start-Sleep 2

# The log of the diagnosis mode names the display.
$probe = Start-Process "$app\ScreenSplitterCompositor.exe" '--probe' -PassThru
$null = $probe.WaitForExit(20000)
$found = Get-Content $log -Tail 40 | Select-String '(\d+)x(\d+) at \(-?\d+,-?\d+\)\s+target \d+\s+(\\\\\?\\DISPLAY#(?!SSP5353)\S+)' | Select-Object -Last 1
if (-not $found) { Get-Content $log -Tail 40; Write-Host 'FAIL no display found'; exit 1 }
$w = [int]$found.Matches[0].Groups[1].Value; $h = [int]$found.Matches[0].Groups[2].Value; $path = $found.Matches[0].Groups[3].Value
Write-Host "     display $w x $h $path"

# As in the bug report: the main monitor is low, and Windows places the real display right
# below it. A window in the size of the display then still belongs to the display when it is
# moved to the main monitor.
$top = [int][Math]::Floor($h * 0.52)
$layout = @{
    schemaVersion = 1; name = 'test'
    target = @{ devicePath = $path; friendlyName = 'test'; width = $w; height = $h; refreshHz = 60 }
    monitors = @(@{ x = 0; y = $top; width = $w; height = $h - $top; isPrimary = $true }, @{ x = 0; y = 0; width = $w; height = $top; isPrimary = $false })
}
$layout | ConvertTo-Json -Depth 5 | Set-Content "$data\active-layout.json" -Encoding ascii
$s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
$s.startWithWindows = $true; $s.layoutActive = $true
$s | ConvertTo-Json | Set-Content "$data\settings.json" -Encoding ascii
$before = (Get-Content $log).Count
Start-Service ScreenSplitter
for ($i = 0; $i -lt 60; $i++) {
    if (Get-Content $log | Select-Object -Skip $before | Select-String 'Compositor initialized') { break }
    Start-Sleep 1
}
Start-Sleep 2

# The copy lies in a folder of games, so it is treated like a game.
$games = Join-Path $env:TEMP 'steamapps\common\Test'
New-Item -ItemType Directory -Path $games -Force | Out-Null
Copy-Item $TestProgram "$games\game.exe" -Force
function Invoke-Test([string]$Program, [string]$Arguments) {
    $test = Start-Process $Program $Arguments -PassThru -NoNewWindow
    $null = $test.Handle
    if (-not $test.WaitForExit(90000)) { $test.Kill(); Write-Host 'FAIL the test did not end'; return 1 }
    return $test.ExitCode
}
$code = Invoke-Test "$games\game.exe" "--live `"$TestProgram`""
# The window of Steam looks like a game (same window class), but must never hold the pointer.
$steam = Join-Path $env:TEMP 'Steam\bin\cef'
New-Item -ItemType Directory -Path $steam -Force | Out-Null
Copy-Item $TestProgram "$steam\steamwebhelper.exe" -Force
if (Invoke-Test "$steam\steamwebhelper.exe" '--free') { $code = 1 }
if (Invoke-Test $TestProgram "--latency 0 $top") { $code = 1 }

# Colour correction: the plan is changed like the service does it, the compositor follows at once.
function Set-Picture([string]$Line) {
    $plan = "$data\plan.txt"
    $lines = @(Get-Content $plan | Where-Object { $_ -notmatch '^picture' }) + $Line
    [IO.File]::WriteAllLines("$plan.new", $lines)
    Move-Item "$plan.new" $plan -Force
}
foreach ($c in @(
        @('picture 50 50 100 50', '64 128 200', 'unchanged'),
        @('picture 50 50 200 50', '128 181 226', 'gamma 2.0'),
        @('picture 60 50 100 50', '90 154 226', 'brighter'),
        @('picture 50 50 100 0', '120 120 120', 'grey'),
        @('picture 50 50 100 50', '64 128 200', 'unchanged again'))) {
    Write-Host "     colours: $($c[2])"
    Set-Picture $c[0]
    if (Invoke-Test $TestProgram "--colour 0 $top $($c[1])") { $code = 1 }
}

if ($Screenshot) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $v = [Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object Drawing.Bitmap $v.Width, $v.Height
    try {
        [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($v.Location, [Drawing.Point]::Empty, $v.Size)
        $bmp.Save($Screenshot)
    } catch { Write-Host "     no screenshot: $_" }
}
Get-Content $log | Select-Object -Skip $before | ForEach-Object { '     ' + $_ } | Select-Object -Last 70
Get-ChildItem "$data\Logs" -Filter 'Service*.log' | ForEach-Object { Get-Content $_.FullName -Tail 12 } | ForEach-Object { '     ' + $_ }
Stop-Service ScreenSplitter
exit $code
