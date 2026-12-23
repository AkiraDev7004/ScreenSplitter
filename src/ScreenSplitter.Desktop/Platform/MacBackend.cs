// ============================================================================
//  ScreenSplitter - macOS backend: controls the native engine process
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  The Swift engine (macos/Engine) creates the virtual displays and draws them
//  onto the physical one. macOS ties virtual displays to the process that
//  created them: if the engine or this app ends for ANY reason, the engine
//  exits (its stdin is closed) and the original display setup returns.
//
//  Protocol: one JSON object per line on stdout, see macos/README.md.
// ============================================================================
using System.Diagnostics;
using System.Security;
using System.Text.Json;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Desktop.Platform;

public sealed class MacBackend : ISplitBackend
{
    // Exit codes of the engine (macos/Engine/Sources/ScreenSplitterEngine/main.swift)
    private const int ExitPermission = 3, ExitEmergency = 4, ExitDisplayGone = 10, ExitLocked = 11;

    private sealed record EngineDisplay(string Uuid, string Name, int X, int Y, int Width, int Height, int RefreshHz, bool Primary);
    private sealed record EngineEvent(string Event, string? Code, string? Message);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    /// <summary>Engine program and time between two checks (changed by tests only).</summary>
    internal string EnginePath { get; init; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Helpers", "screensplitter-engine"));
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1.5);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly List<DateTime> _restarts = new();
    private Process? _engine;
    private LayoutDefinition? _layout;
    private volatile string? _lastErrorCode;
    private bool _disposed;

    public bool RequiresRunningApp => true;
    public bool IsActive => _layout != null;
    public event Action<string>? Stopped;

    public IReadOnlyList<DisplayItem> GetDisplays()
    {
        var r = ProcessRunner.Run(EnginePath, new[] { "list" });
        if (!r.Ok) { Log.Error("engine list: " + r.Message); return Array.Empty<DisplayItem>(); }
        return (JsonSerializer.Deserialize<List<EngineDisplay>>(r.Output, Json) ?? new())
            .Select(d => new DisplayItem(d.Uuid, d.Name, d.X, d.Y, d.Width, d.Height, d.RefreshHz, d.Primary)).ToList();
    }

    public Readiness Check()
    {
        var r = ProcessRunner.Run(EnginePath, new[] { "permission" });
        if (r.Ok) return Readiness.Ok;
        if (r.ExitCode == ExitPermission)
            return new(ReadinessLevel.Blocked,
                "ScreenSplitter braucht die Freigabe „Bildschirmaufnahme“, um die virtuellen Monitore auf deinen Bildschirm zu zeichnen. " +
                "Es wird nichts gespeichert oder gesendet. Die zweite Abfrage „Bedienungshilfen“ ist optional: Damit ziehen offene Fenster automatisch auf die neuen Monitore um.",
                "Freigabe öffnen", () =>
                {
                    ProcessRunner.Run(EnginePath, new[] { "permission", "--request" }, 60000);
                    ProcessRunner.Run("/usr/bin/open", new[] { "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture" });
                });
        return new(ReadinessLevel.Blocked, "Die macOS-Komponente konnte nicht gestartet werden: " + r.Message);
    }

    public async Task<string?> ActivateAsync(LayoutDefinition layout)
    {
        await _lock.WaitAsync();
        try
        {
            StopEngine();
            string? error = null;
            // "capture": macOS mixed up the pictures of the virtual displays. Creating
            // them again (new engine process) resolves that.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                error = await StartEngineAsync(layout);
                if (error == null || _lastErrorCode != "capture") break;
                await Task.Delay(1000);
            }
            _layout = error == null ? layout.Clone() : null;
            _restarts.Clear();
            return error;
        }
        finally { _lock.Release(); }
    }

    public async Task DeactivateAsync()
    {
        await _lock.WaitAsync();
        try { _layout = null; await Task.Run(StopEngine); }
        finally { _lock.Release(); }
    }

    private async Task<string?> StartEngineAsync(LayoutDefinition layout)
    {
        _lastErrorCode = null;
        string plan = Path.Combine(LayoutStore.DataDirectory, "active-plan.json");
        LayoutStore.Save(layout, plan);

        var psi = new ProcessStartInfo(EnginePath) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add(plan);
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var ready = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) { outputEnded.TrySetResult(); return; }
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            Log.Info("engine: " + e.Data);
            try
            {
                var ev = JsonSerializer.Deserialize<EngineEvent>(e.Data, Json);
                if (ev?.Event == "ready") ready.TrySetResult(null);
                else if (ev?.Event == "error")
                {
                    _lastErrorCode = ev.Code;
                    ready.TrySetResult(ev.Message ?? "Unbekannter Fehler");
                }
            }
            catch (JsonException) { }
        };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log.Warn("engine: " + e.Data); };
        p.Exited += async (_, _) =>
        {
            int code;
            try { code = p.ExitCode; }
            catch (InvalidOperationException) { return; } // stopped and disposed by us meanwhile
            Log.Info($"engine exited with code {code}");
            // The exit is often reported before the last line of output has been read. That
            // line says why the engine ended, so it goes first.
            await Task.WhenAny(outputEnded.Task, Task.Delay(2000));
            if (!ready.TrySetResult($"Die macOS-Komponente wurde unerwartet beendet (Code {code}).")) _ = OnEngineExitedAsync(p, code);
        };

        try { p.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { return "Die macOS-Komponente konnte nicht gestartet werden: " + ex.Message; }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _engine = p;

        if (await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(40))) != ready.Task) ready.TrySetResult("Zeitüberschreitung beim Aktivieren des Layouts.");
        string? error = await ready.Task;
        if (error != null) StopEngine();
        return error;
    }

    /// <summary>The engine ended although a layout is active: explain, wait or restart.</summary>
    private async Task OnEngineExitedAsync(Process p, int code)
    {
        LayoutDefinition layout;
        await _lock.WaitAsync();
        try
        {
            if (_disposed || _layout == null || !ReferenceEquals(_engine, p)) return;
            _engine = null;
            layout = _layout;

            if (code == ExitEmergency) { Fail("Das Layout wurde mit dem Notfall-Tastenkürzel oder im macOS-Menü ausgeschaltet."); return; }
            if (code == ExitPermission) { Fail("macOS hat die Freigabe „Bildschirmaufnahme“ entzogen. Bitte in den Systemeinstellungen wieder einschalten."); return; }
            if (code is not (ExitDisplayGone or ExitLocked))
            {
                _restarts.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(2));
                if (_restarts.Count >= 3) { Fail("Die macOS-Komponente ist wiederholt abgestürzt. Das Layout wurde deaktiviert."); return; }
                _restarts.Add(DateTime.UtcNow);
            }
        }
        finally { _lock.Release(); }

        // Screen locked, TV switched off or Mac asleep: the real display is back in normal
        // use. Bring the layout back as soon as the screen is unlocked and connected. The
        // lock is not held while waiting, so the user can switch the layout off meanwhile.
        for (int failures = 0; ;)
        {
            while (StillWanted(layout) && !await Task.Run(() => CanResume(layout))) await Task.Delay(PollInterval);
            await Task.Delay(PollInterval); // let macOS remove the old virtual displays first

            await _lock.WaitAsync();
            try
            {
                if (!StillWanted(layout)) return;
                string? error = await StartEngineAsync(layout);
                if (error == null) return;
                if (_lastErrorCode is not ("locked" or "displayGone") && ++failures >= 3) { Fail(error); return; }
            }
            finally { _lock.Release(); }
        }
    }

    private bool StillWanted(LayoutDefinition layout) => !_disposed && ReferenceEquals(_layout, layout);

    private bool CanResume(LayoutDefinition layout) =>
        ProcessRunner.Run(EnginePath, new[] { "locked" }).Ok && GetDisplays().Any(d => d.Id == layout.Target.DevicePath);

    private void Fail(string message)
    {
        _layout = null;
        Log.Warn(message);
        Stopped?.Invoke(message);
    }

    private void StopEngine()
    {
        var p = _engine;
        _engine = null;
        if (p == null) return;
        try
        {
            p.StandardInput.Close(); // the engine exits when its stdin ends
            if (!p.WaitForExit(4000)) p.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
        p.Dispose();
    }

    // ------------------------------------------------------------- autostart (LaunchAgent)
    private const string AgentLabel = "org.screensplitter.app.autostart";
    private static string AgentFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", AgentLabel + ".plist");

    /// <summary>Path of the .app bundle: .../ScreenSplitter.app/Contents/MacOS/ -> .../ScreenSplitter.app</summary>
    private static string BundlePath => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));

    public bool AutostartEnabled => File.Exists(AgentFile);

    public void SetAutostart(bool enabled)
    {
        if (!enabled) { File.Delete(AgentFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(AgentFile)!);
        // Started through "open" so macOS treats it as the app itself (permissions, menu bar).
        File.WriteAllText(AgentFile, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict>
              <key>Label</key><string>{AgentLabel}</string>
              <key>ProgramArguments</key><array>
                <string>/usr/bin/open</string><string>-a</string><string>{SecurityElement.Escape(BundlePath)}</string>
                <string>--args</string><string>--tray</string>
              </array>
              <key>RunAtLoad</key><true/>
            </dict></plist>
            """);
    }

    public void Dispose()
    {
        _disposed = true;
        _layout = null;
        StopEngine();
    }
}
