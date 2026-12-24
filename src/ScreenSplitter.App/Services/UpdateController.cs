// ============================================================================
//  ScreenSplitter - updates on Windows: message with a button, start of the setup
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.App.Services;

/// <summary>
/// Says once per version that there is an update. Everything else (download, setup) only
/// happens after a click on the button.
/// </summary>
public sealed class UpdateController : IDisposable
{
    /// <summary>
    /// /SILENT shows a progress bar but no questions, /NORESTART never reboots by itself,
    /// /UPDATE=1 (see ScreenSplitter.iss) brings layout and tray icon back afterwards.
    /// </summary>
    public const string SetupArguments = "/SILENT /NORESTART /UPDATE=1";

    private readonly DispatcherTimer _waitForGame = new() { Interval = TimeSpan.FromSeconds(20) };
    private Version? _announced;
    private UpdateWindow? _window;

    public Updater Updater { get; }

    /// <summary>True from the click on the button until the update has ended or failed.</summary>
    public bool Busy { get; private set; }

    /// <summary>Replaces the normal text of the window, for example after an error.</summary>
    public string? Message { get; private set; }

    public UpdateController()
    {
        // The portable copy has no uninstaller: a setup would install a second copy.
        bool installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
        Updater = new Updater { CanInstall = installed };
        Updater.Changed += () => Application.Current?.Dispatcher.BeginInvoke(OnChanged);
        _waitForGame.Tick += (_, _) => Announce();
    }

    private void OnChanged()
    {
        _window?.Refresh();
        if (_announced != Updater.NewVersion) Announce();
    }

    private void Announce()
    {
        _waitForGame.Stop();
        if (!UpdateTexts.HasUpdate(Updater) || _announced == Updater.NewVersion) return;
        // Never in front of a game or a video. It appears as soon as that has ended.
        if (NativeMethods.IsFullscreenProgramActive()) { _waitForGame.Start(); return; }
        _announced = Updater.NewVersion;
        ShowWindow();
    }

    private void ShowWindow()
    {
        if (_window == null)
        {
            _window = new UpdateWindow(this);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        _window.Refresh();
    }

    /// <summary>Button in the editor and menu item: updates, or searches if no update is known.</summary>
    public async Task ActAsync()
    {
        if (Busy) return;
        if (!UpdateTexts.HasUpdate(Updater)) { await Updater.CheckNowAsync(); return; }
        _announced = Updater.NewVersion;
        if (Updater.CanDownload) ShowWindow(); // shows the progress
        await StartAsync();
    }

    /// <summary>The user has clicked on "update": download, verify, start the setup.</summary>
    public async Task StartAsync()
    {
        if (Busy || !UpdateTexts.HasUpdate(Updater)) return;
        if (!Updater.CanDownload)
        {
            Process.Start(new ProcessStartInfo(Updater.ReleasePage) { UseShellExecute = true });
            _window?.Close();
            return;
        }
        Busy = true;
        Message = null;
        _window?.Refresh();
        try
        {
            if (await Updater.DownloadAsync()) Message = await InstallAsync();
        }
        finally
        {
            Busy = false;
            _window?.Refresh();
        }
    }

    /// <summary>Returns only if the update did not work, with the reason.</summary>
    private async Task<string?> InstallAsync()
    {
        // Stays open until the setup ends this program, so the file cannot be replaced.
        using var file = Updater.OpenVerified();
        if (file == null) return null; // the reason is in Updater.DownloadError

        Message = "Das Update wird installiert. Windows fragt einmal nach Administratorrechten.";
        _window?.Refresh();
        string log = Path.Combine(Updater.Folder, "setup.log");
        Log.Info($"Installing update {Updater.NewVersion}");
        Process? setup;
        // No "runas": the setup asks for the rights itself and can then start the
        // program again with the normal rights of the user.
        try { setup = Process.Start(new ProcessStartInfo(file.Name, $"{SetupArguments} /LOG=\"{log}\"") { UseShellExecute = true }); }
        catch (Win32Exception ex)
        {
            Log.Warn("Setup could not be started: " + ex.Message);
            return ex.NativeErrorCode == 1223 // cancelled by the user
                ? "Das Update wurde abgebrochen. Du kannst es jederzeit noch einmal starten."
                : "Das Update konnte nicht gestartet werden: " + ex.Message;
        }
        if (setup == null) return "Das Update konnte nicht gestartet werden.";
        // A successful setup ends this program. If we get past this line it did not run.
        await setup.WaitForExitAsync();
        Log.Warn($"Setup ended with code {setup.ExitCode}, this version keeps running");
        setup.Dispose();
        return "Das Update wurde nicht installiert. Du kannst es noch einmal versuchen.";
    }

    public void Dispose()
    {
        _waitForGame.Stop();
        Updater.Dispose();
    }
}
