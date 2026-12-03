<#
.SYNOPSIS
    Developer end-to-end test: service (console mode) + driver + compositor.

.DESCRIPTION
    Requests elevation. Starts the service in console mode from the build
    output, applies a 2-column layout to the given physical display with a
    confirmation timeout and deliberately does NOT confirm, so the automatic
    revert is tested too. Takes a screenshot of the split display while the
    layout is active. Results: %TEMP%\ScreenSplitter-E2E.log / -E2E.png
#>
param(
    [string]$TargetGdi = '\\.\DISPLAY2',
    [int]$ConfirmSeconds = 25,
    # Test the installed Windows service instead of a console instance (no elevation needed).
    [switch]$UseInstalledService
)

$log = Join-Path $env:TEMP 'ScreenSplitter-E2E.log'
$png = Join-Path $env:TEMP 'ScreenSplitter-E2E.png'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $UseInstalledService -and -not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $p = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"",
        '-TargetGdi', $TargetGdi, '-ConfirmSeconds', $ConfirmSeconds) -Verb RunAs -Wait -PassThru -WindowStyle Minimized
    exit $p.ExitCode
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$root = Split-Path -Parent $PSScriptRoot
# Test the release staging folder (self-contained, exactly what the installer ships).
$svcDir = if ($UseInstalledService) { Join-Path $env:ProgramFiles 'ScreenSplitter' } else { Join-Path $root 'artifacts\staging' }
if (-not (Test-Path (Join-Path $svcDir 'ScreenSplitter.Service.exe'))) { throw "ScreenSplitter.Service.exe not found in $svcDir" }

function Send($obj) {
    $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', 'ScreenSplitter.Service.v1', [System.IO.Pipes.PipeDirection]::InOut)
    $c.Connect(5000)
    $w = New-Object System.IO.StreamWriter($c); $w.AutoFlush = $true
    $w.Write(($obj | ConvertTo-Json -Depth 6 -Compress) + "`n")
    $r = (New-Object System.IO.StreamReader($c)).ReadLine()
    $c.Dispose()
    return $r
}
# Live monitor enumeration (System.Windows.Forms.Screen caches the list in scripts).
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class LiveMonitors {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    delegate bool EnumProc(IntPtr h, IntPtr dc, ref RECT r, IntPtr d);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumProc proc, IntPtr d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);
    public static List<string> List() {
        var list = new List<string>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => {
            var mi = new MONITORINFOEX(); mi.cbSize = Marshal.SizeOf(mi); GetMonitorInfo(h, ref mi);
            list.Add(mi.szDevice + "|" + mi.rcMonitor.L + "|" + mi.rcMonitor.T + "|" + (mi.rcMonitor.R - mi.rcMonitor.L) + "|" + (mi.rcMonitor.B - mi.rcMonitor.T) + "|" + ((mi.dwFlags & 1) != 0));
            return true; }, IntPtr.Zero);
        return list;
    }
}
'@
function Screens { [LiveMonitors]::List() | ForEach-Object { $p = $_ -split '\|'; "  $($p[0]) ($($p[1]),$($p[2])) $($p[3])x$($p[4]) primary=$($p[5])" } }
function LiveRect($gdi) { [LiveMonitors]::List() | ForEach-Object { $p = $_ -split '\|'; if ($p[0] -eq $gdi) { [System.Drawing.Rectangle]::new([int]$p[1], [int]$p[2], [int]$p[3], [int]$p[4]) } } }

Start-Transcript -Path $log -Force | Out-Null
$svc = $null
try {
    "== screens before"; Screens
    # Device path of the target monitor from the compositor probe
    & (Join-Path $svcDir 'ScreenSplitterCompositor.exe') --probe | Out-Null
    Start-Sleep 1
    $line = Get-Content "$env:ProgramData\ScreenSplitter\Logs\Compositor.log" | Where-Object { $_ -like "*$TargetGdi *target*" } | Select-Object -Last 1
    $devicePath = ($line -split '\s+') | Where-Object { $_ -like '\\?\DISPLAY#*' } | Select-Object -First 1
    $screen = [System.Windows.Forms.Screen]::AllScreens | Where-Object { $_.DeviceName -eq $TargetGdi }
    "target $TargetGdi = $devicePath  $($screen.Bounds)"
    if (-not $devicePath -or -not $screen) { throw 'target display not found' }
    $w = $screen.Bounds.Width; $h = $screen.Bounds.Height; $half = [int]($w / 2) -band -2

    if (-not $UseInstalledService) {
        $svc = Start-Process (Join-Path $svcDir 'ScreenSplitter.Service.exe') -ArgumentList '--console' -PassThru -WindowStyle Hidden
        Start-Sleep 3
    }

    $layout = @{
        schemaVersion = 1; name = 'E2E-Test'
        target = @{ devicePath = $devicePath; friendlyName = 'E2E'; width = $w; height = $h; refreshHz = 60 }
        monitors = @(
            @{ x = 0; y = 0; width = $half; height = $h; isPrimary = $false },
            @{ x = $half; y = 0; width = $w - $half; height = $h; isPrimary = $false }
        )
    }
    # keep the current main display: no virtual monitor is primary -> validator would reject, so mark #1
    $layout.monitors[0].isPrimary = $true
    "== apply"
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Send @{ command = 'apply'; layout = $layout; confirmSeconds = $ConfirmSeconds }
    "apply took $([int]$sw.Elapsed.TotalSeconds) s"

    Start-Sleep 6
    "== screens while active"; Screens
    "== status"; Send @{ command = 'status' }
    & (Join-Path $svcDir 'sstool.exe') status

    # Screenshot of the physical display (now covered by the compositor)
    $b = LiveRect $TargetGdi
    if ($b) {
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.X, $b.Y, 0, 0, $b.Size)
        $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
        "screenshot of physical $TargetGdi at $b saved"
    }

    "== waiting for automatic revert"
    Start-Sleep ($ConfirmSeconds + 8)
    "== status after timeout"; Send @{ command = 'status' }
    "== screens after"; Screens
}
catch {
    "ERROR: $_"
    try { Send @{ command = 'disable' } } catch { }
}
finally {
    if ($svc) { Stop-Process -Id $svc.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep 2
    & (Join-Path $svcDir 'sstool.exe') status | Select-String 'Monitors'
    Stop-Transcript | Out-Null
}
