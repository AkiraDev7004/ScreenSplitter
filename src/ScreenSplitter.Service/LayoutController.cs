// ============================================================================
//  ScreenSplitter service - activation state machine
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Activate(layout):
//    1. snapshot of the current display configuration (compositor --snapshot)
//    2. driver: create the virtual monitors (watchdog enabled, heartbeats)
//    3. write plan.txt (rectangles + OS target ids reported by the driver)
//    4. start compositor --run plan.txt in the console session, wait for "ready"
//    5. optional confirmation timeout -> automatic revert
//  Deactivate():
//    stop compositor, remove monitors, restore snapshot (compositor --restore)
//
//  Failure anywhere => Deactivate(), so the user always gets the real display back.
// ============================================================================
using System.Globalization;
using System.Text;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Driver;
using ScreenSplitter.Core.Ipc;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Service;

internal sealed class LayoutController : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly EventWaitHandle _stopEvent;
    private readonly EventWaitHandle _readyEvent;
    private readonly EventWaitHandle _aliveEvent;
    private readonly Timer _heartbeatTimer;
    private readonly Timer _monitorTimer;

    private SessionProcess? _compositor;
    private LayoutDefinition? _activeLayout;
    private DateTime? _confirmDeadline;
    private DateTime _lastAlive = DateTime.UtcNow;
    private readonly List<DateTime> _restarts = new();
    private bool _disposed;

    public ServiceState State { get; private set; } = ServiceState.Inactive;
    public string? LastError { get; private set; }
    public AppSettings Settings { get; private set; }

    public LayoutController()
    {
        Settings = LayoutStore.LoadSettings();
        _stopEvent = CreateGlobalEvent(ss_StopEvent, manualReset: true);
        _readyEvent = CreateGlobalEvent(ss_ReadyEvent, manualReset: true);
        _aliveEvent = CreateGlobalEvent(ss_AliveEvent, manualReset: false);
        _heartbeatTimer = new Timer(_ => SendHeartbeat(), null, Timeout.Infinite, Timeout.Infinite);
        _monitorTimer = new Timer(_ => _ = SuperviseAsync(), null, 1000, 1000);
    }

    // Names must match src/Compositor/Common.h
    private const string ss_StopEvent = @"Global\ScreenSplitter.Compositor.Stop";
    private const string ss_ReadyEvent = @"Global\ScreenSplitter.Compositor.Ready";
    private const string ss_AliveEvent = @"Global\ScreenSplitter.Compositor.Alive";

    private static EventWaitHandle CreateGlobalEvent(string name, bool manualReset)
    {
        // Global\ objects need SeCreateGlobalPrivilege (services have it). In
        // console/debug mode fall back to a session local name.
        try
        {
            return new EventWaitHandle(false, manualReset ? EventResetMode.ManualReset : EventResetMode.AutoReset, name);
        }
        catch (UnauthorizedAccessException)
        {
            Log.Warn($"Cannot create {name} - using local event (debug mode)");
            return new EventWaitHandle(false, manualReset ? EventResetMode.ManualReset : EventResetMode.AutoReset);
        }
    }

    // ================================================================ status
    public ServiceResponse BuildStatus(bool ok = true, string? error = null)
    {
        string? driverStatus = null;
        bool driverAvailable = false;
        try
        {
            var st = DriverClient.GetStatus();
            driverAvailable = st.AdapterReady;
            driverStatus = $"Treiber {st.Version} (Build {st.BuildStamp}), {st.Monitors.Count} Monitor(e)" +
                           (st.SoftwareRendering ? ", Software-Rendering (GPU lehnt Treibergerät ab)"
                            : st.Using11On12 ? ", GPU-Rendering (D3D11On12)" : "");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            driverStatus = ex.Message;
        }

        return new ServiceResponse
        {
            Ok = ok,
            Error = error ?? (State == ServiceState.Error ? LastError : null),
            State = State,
            ActiveLayoutName = _activeLayout?.Name,
            DriverAvailable = driverAvailable,
            DriverStatus = driverStatus,
            ConfirmSecondsLeft = _confirmDeadline is { } d ? Math.Max(0, (int)(d - DateTime.UtcNow).TotalSeconds) : 0,
            Settings = Settings,
            ServiceVersion = typeof(LayoutController).Assembly.GetName().Version?.ToString() ?? "",
        };
    }

    // ============================================================== commands
    public async Task<ServiceResponse> ApplyAsync(LayoutDefinition layout, int confirmSeconds)
    {
        layout.NormalizePrimary();
        var issues = LayoutValidator.Validate(layout);
        if (LayoutValidator.HasErrors(issues))
            return BuildStatus(false, string.Join(" ", issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message)));

        await _lock.WaitAsync();
        try
        {
            if (State != ServiceState.Inactive) await DeactivateCoreAsync(restoreSnapshot: false, reason: "switching layout");
            string? error = await ActivateCoreAsync(layout);
            if (error != null)
            {
                await DeactivateCoreAsync(restoreSnapshot: true, reason: "activation failed");
                State = ServiceState.Inactive;
                LastError = error;
                return BuildStatus(false, error);
            }

            if (confirmSeconds > 0)
            {
                _confirmDeadline = DateTime.UtcNow.AddSeconds(confirmSeconds);
                State = ServiceState.PendingConfirmation;
            }
            else
            {
                CommitActive();
            }
            return BuildStatus();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<ServiceResponse> ConfirmAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (State != ServiceState.PendingConfirmation) return BuildStatus(false, "Keine Bestätigung ausstehend.");
            CommitActive();
            return BuildStatus();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<ServiceResponse> DisableAsync(string reason, bool persist = true)
    {
        await _lock.WaitAsync();
        try
        {
            await DeactivateCoreAsync(restoreSnapshot: true, reason: reason);
            if (persist)
            {
                Settings.LayoutActive = false;
                SaveSettings();
            }
            return BuildStatus();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Re-activates the last layout (tray "Layout aktivieren" and autostart).</summary>
    public async Task<ServiceResponse> EnableLastAsync()
    {
        if (!File.Exists(ServicePaths.ActiveLayoutFile)) return BuildStatus(false, "Es wurde noch kein Layout übernommen.");
        LayoutDefinition layout;
        try
        {
            layout = LayoutStore.Load(ServicePaths.ActiveLayoutFile);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            return BuildStatus(false, "Gespeichertes Layout ist beschädigt: " + ex.Message);
        }
        return await ApplyAsync(layout, confirmSeconds: 0);
    }

    public ServiceResponse SetSettings(AppSettings settings)
    {
        Settings.StartWithWindows = settings.StartWithWindows;
        Settings.GridSize = Math.Clamp(settings.GridSize, 0, 1000);
        Settings.CheckForUpdates = settings.CheckForUpdates;
        var before = PlanOptions;
        Settings.LockCursorInGames = settings.LockCursorInGames;
        Settings.Picture = settings.Picture ?? new PictureSettings();
        SaveSettings();
        if (!before.SequenceEqual(PlanOptions)) UpdatePlanOptions();
        return BuildStatus();
    }

    private string[] PlanOptions => ["lockcursor " + (Settings.LockCursorInGames ? "1" : "0"), (Settings.Picture ?? new PictureSettings()).ToPlanLine()];

    /// <summary>The running compositor reads the changed file at once.</summary>
    private void UpdatePlanOptions()
    {
        try
        {
            if (!File.Exists(ServicePaths.PlanFile)) return;
            var lines = File.ReadAllLines(ServicePaths.PlanFile)
                .Where(l => !l.StartsWith("lockcursor", StringComparison.Ordinal) && !l.StartsWith("picture", StringComparison.Ordinal))
                .Concat(PlanOptions);
            // Replaced in one step, so the compositor never reads half a file.
            var temp = ServicePaths.PlanFile + ".new";
            File.WriteAllLines(temp, lines, new UTF8Encoding(false));
            File.Move(temp, ServicePaths.PlanFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Changing the plan failed: " + ex.Message); }
    }

    /// <summary>
    /// Called at service start: restore the last layout if configured. After an update
    /// (<paramref name="afterSetup"/>) a layout that was active always comes back.
    /// </summary>
    public async Task AutostartAsync(bool afterSetup, CancellationToken ct)
    {
        if (!(Settings.StartWithWindows || afterSetup) || !Settings.LayoutActive || !File.Exists(ServicePaths.ActiveLayoutFile))
        {
            Log.Info("Autostart: nothing to do");
            return;
        }

        // Wait for the driver and a console session (early boot).
        for (int i = 0; i < 120 && !ct.IsCancellationRequested; i++)
        {
            bool driverReady = false;
            try { driverReady = DriverClient.GetStatus().AdapterReady; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException) { }
            if (driverReady && SessionProcess.ActiveConsoleSession != 0xFFFFFFFF) break;
            await Task.Delay(1000, ct);
        }
        if (ct.IsCancellationRequested) return;

        Log.Info("Autostart: activating last layout");
        var result = await EnableLastAsync();
        if (!result.Ok) Log.Error("Autostart failed: " + result.Error);
    }

    /// <summary>Console session changed (fast user switching / RDP): restart the compositor there.</summary>
    public async Task OnConsoleSessionChangedAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_activeLayout == null || State is ServiceState.Inactive or ServiceState.Error) return;
            uint session = SessionProcess.ActiveConsoleSession;
            if (_compositor != null && _compositor.SessionId == session && !_compositor.HasExited) return;
            Log.Info($"Console session changed to {session} - restarting compositor");
            StopCompositor();
            if (session != 0xFFFFFFFF) StartCompositor();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Service stop / system shutdown. Keeps LayoutActive so the layout returns after reboot.</summary>
    public void Shutdown()
    {
        _lock.Wait(TimeSpan.FromSeconds(10));
        try
        {
            StopCompositor();
            RemoveMonitors();
        }
        finally
        {
            _lock.Release();
        }
    }

    // ============================================================= internals
    private void CommitActive()
    {
        _confirmDeadline = null;
        State = ServiceState.Active;
        LastError = null;
        if (_activeLayout != null)
        {
            LayoutStore.Save(_activeLayout, ServicePaths.ActiveLayoutFile);
            Settings.LastLayoutFile = LayoutStore.ToFileName(_activeLayout.Name);
        }
        Settings.LayoutActive = true;
        SaveSettings();
        Log.Info($"Layout '{_activeLayout?.Name}' confirmed and active");
    }

    private void SaveSettings()
    {
        try { LayoutStore.SaveSettings(Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving settings failed", ex); }
    }

    private async Task<string?> ActivateCoreAsync(LayoutDefinition layout)
    {
        State = ServiceState.Activating;
        LastError = null;
        Log.Info($"Activating layout '{layout.Name}' with {layout.Monitors.Count} monitor(s) on {layout.Target.FriendlyName} {layout.Target.Width}x{layout.Target.Height}");

        if (!File.Exists(ServicePaths.CompositorExe)) return "ScreenSplitterCompositor.exe fehlt in " + ServicePaths.InstallDirectory;
        if (SessionProcess.ActiveConsoleSession == 0xFFFFFFFF) return "Keine aktive Konsolensitzung.";

        DriverStatus status;
        try
        {
            status = DriverClient.GetStatus();
            if (!status.AdapterReady) return "Der ScreenSplitter-Treiber ist noch nicht bereit.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            return "Treiber nicht verfügbar: " + ex.Message;
        }

        // 1. snapshot (only if our monitors are not present yet)
        if (status.Monitors.Count == 0)
        {
            var code = SessionProcess.Run(ServicePaths.CompositorExe, $"--snapshot \"{ServicePaths.SnapshotFile}\"", TimeSpan.FromSeconds(15));
            if (code != 0) Log.Warn($"Display snapshot failed (exit {code}) - continuing, Windows' own database will be used for restore");
        }

        // 2. virtual monitors
        int refresh = layout.Target.RefreshHz is >= 24 and <= 240 ? layout.Target.RefreshHz : 60;
        var descs = layout.Monitors.Select(m => new DriverMonitorDesc(m.Width, m.Height, refresh)).ToList();
        try
        {
            DriverClient.SetMonitors(descs, enableWatchdog: true);
            _heartbeatTimer.Change(1000, 1000);
            status = DriverClient.GetStatus();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            return "Virtuelle Monitore konnten nicht erstellt werden: " + ex.Message;
        }
        if (status.Monitors.Count != layout.Monitors.Count)
            return $"Treiber meldet {status.Monitors.Count} statt {layout.Monitors.Count} Monitore (Stufe {status.LastErrorStage}, Status 0x{status.LastErrorStatus:X8}).";

        // 3. plan
        var plan = new StringBuilder();
        plan.AppendLine("version 1");
        plan.AppendLine("target " + layout.Target.DevicePath);
        foreach (var option in PlanOptions) plan.AppendLine(option);
        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            var m = layout.Monitors[i];
            var s = status.Monitors[i];
            plan.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"monitor {i} {s.OsTargetId} {s.AdapterLuidHigh} {s.AdapterLuidLow} {m.X} {m.Y} {m.Width} {m.Height} {(m.IsPrimary ? 1 : 0)}"));
        }
        await File.WriteAllTextAsync(ServicePaths.PlanFile, plan.ToString(), new UTF8Encoding(false));

        // 4. compositor
        _activeLayout = layout.Clone();
        _restarts.Clear();
        _readyEvent.Reset();
        string? startError = StartCompositor();
        if (startError != null) return startError;

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (_readyEvent.WaitOne(200))
            {
                Log.Info("Compositor reports ready");
                _lastAlive = DateTime.UtcNow;
                return null;
            }
            if (_compositor == null || _compositor.HasExited)
            {
                int? code = _compositor?.ExitCode;
                return code switch
                {
                    4 => "Windows hat die Monitoranordnung nicht übernommen (Details im Compositor-Log).",
                    2 => "Ungültige Aktivierungsdaten.",
                    _ => $"Der Compositor wurde unerwartet beendet (Code {code}).",
                };
            }
        }
        return "Zeitüberschreitung beim Aktivieren des Layouts.";
    }

    private string? StartCompositor()
    {
        try
        {
            _stopEvent.Reset();
            _compositor?.Dispose();
            _compositor = SessionProcess.Start(ServicePaths.CompositorExe, $"--run \"{ServicePaths.PlanFile}\"");
            _lastAlive = DateTime.UtcNow;
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("Starting the compositor failed", ex);
            return "Compositor konnte nicht gestartet werden: " + ex.Message;
        }
    }

    private void StopCompositor()
    {
        var c = _compositor;
        _compositor = null;
        if (c == null) return;
        _stopEvent.Set();
        if (c.WaitForExit(TimeSpan.FromSeconds(5)) == null)
        {
            Log.Warn("Compositor did not stop in time - terminating");
            c.Kill();
        }
        c.Dispose();
    }

    private void RemoveMonitors()
    {
        _heartbeatTimer.Change(Timeout.Infinite, Timeout.Infinite);
        try { DriverClient.SetMonitors(Array.Empty<DriverMonitorDesc>(), enableWatchdog: false); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Warn("Removing monitors: " + ex.Message); }
    }

    private async Task DeactivateCoreAsync(bool restoreSnapshot, string reason)
    {
        Log.Info($"Deactivating ({reason})");
        _confirmDeadline = null;
        StopCompositor();
        RemoveMonitors();
        _activeLayout = null;
        State = ServiceState.Inactive;

        if (restoreSnapshot && File.Exists(ServicePaths.SnapshotFile) && SessionProcess.ActiveConsoleSession != 0xFFFFFFFF)
        {
            await Task.Delay(1500); // let Windows process the monitor removal first
            try
            {
                SessionProcess.Run(ServicePaths.CompositorExe, $"--restore \"{ServicePaths.SnapshotFile}\"", TimeSpan.FromSeconds(15));
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log.Warn("Restore failed: " + ex.Message);
            }
        }
    }

    private void SendHeartbeat()
    {
        try { DriverClient.Heartbeat(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Warn("Heartbeat failed: " + ex.Message); }
    }

    /// <summary>Runs every second: confirmation timeout, compositor crash/hang detection.</summary>
    private async Task SuperviseAsync()
    {
        if (_disposed || !await _lock.WaitAsync(0)) return;
        try
        {
            if (_confirmDeadline is { } d && DateTime.UtcNow > d)
            {
                Log.Warn("Layout not confirmed in time - reverting");
                await DeactivateCoreAsync(restoreSnapshot: true, reason: "confirmation timeout");
                return;
            }

            if (State is not (ServiceState.Active or ServiceState.PendingConfirmation) || _compositor == null) return;

            if (_aliveEvent.WaitOne(0)) _lastAlive = DateTime.UtcNow;

            if (_compositor.HasExited)
            {
                int? code = _compositor.ExitCode;
                if (code == 3)
                {
                    Log.Warn("Emergency hotkey used - disabling layout");
                    await DeactivateCoreAsync(restoreSnapshot: true, reason: "emergency hotkey");
                    Settings.LayoutActive = false;
                    SaveSettings();
                    return;
                }
                await RestartOrFailAsync($"compositor exited with code {code}");
            }
            else if (DateTime.UtcNow - _lastAlive > TimeSpan.FromSeconds(20))
            {
                Log.Warn("Compositor not responding - terminating");
                _compositor.Kill();
                await RestartOrFailAsync("compositor hung");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Supervisor error", ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RestartOrFailAsync(string reason)
    {
        _restarts.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(2));
        if (_restarts.Count >= 3)
        {
            Log.Error($"{reason} - too many restarts, disabling layout");
            await DeactivateCoreAsync(restoreSnapshot: true, reason: reason);
            State = ServiceState.Error;
            LastError = "Der Compositor ist wiederholt abgestürzt. Das Layout wurde deaktiviert.";
            return;
        }
        _restarts.Add(DateTime.UtcNow);
        Log.Warn($"{reason} - restarting compositor ({_restarts.Count}/3)");
        StartCompositor();
    }

    public void Dispose()
    {
        _disposed = true;
        _heartbeatTimer.Dispose();
        _monitorTimer.Dispose();
        _compositor?.Dispose();
        _stopEvent.Dispose();
        _readyEvent.Dispose();
        _aliveEvent.Dispose();
    }
}
