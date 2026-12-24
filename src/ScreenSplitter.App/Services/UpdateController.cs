// ============================================================================
//  ScreenSplitter - updates on Windows: notification and start of the setup
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.App.Services;

public sealed class UpdateController : IDisposable
{
    /// <summary>
    /// /SILENT shows a progress bar but no questions, /NORESTART never reboots by itself,
    /// /UPDATE=1 (see ScreenSplitter.iss) brings layout and tray icon back afterwards.
    /// </summary>
    public const string SetupArguments = "/SILENT /NORESTART /UPDATE=1";

    private readonly Action<string> _notify;
    private Version? _announced;
    private bool _installing;

    public Updater Updater { get; }

    /// <param name="notify">Shows a message that starts <see cref="InstallAsync"/> when clicked.</param>
    public UpdateController(Action<string> notify)
    {
        _notify = notify;
        // The portable copy has no uninstaller: a setup would install a second copy.
        bool installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
        Updater = new Updater { CanInstall = installed };
        Updater.Changed += () => Application.Current?.Dispatcher.BeginInvoke(Announce);
    }

    private void Announce()
    {
        if (!UpdateTexts.HasUpdate(Updater) || _announced == Updater.NewVersion) return;
        _announced = Updater.NewVersion;
        _notify(Updater.State == UpdateState.Ready
            ? $"Version {Updater.NewVersion} ist bereit. Klicke hier, um sie zu installieren."
            : $"Version {Updater.NewVersion} ist verfügbar. Klicke hier für die Download-Seite.");
    }

    /// <summary>Button and menu item: searches, installs or opens the download page.</summary>
    public async Task ActAsync(Window? owner)
    {
        if (Updater.State == UpdateState.Ready) await InstallAsync(owner);
        else if (Updater.State == UpdateState.Available) Process.Start(new ProcessStartInfo(Updater.ReleasePage) { UseShellExecute = true });
        else await Updater.CheckNowAsync();
    }

    private async Task InstallAsync(Window? owner)
    {
        if (_installing) return;
        _installing = true;
        try
        {
            string question = $"ScreenSplitter {Updater.NewVersion} jetzt installieren?\n\n" +
                              "Die geteilten Monitore gehen dabei für etwa eine halbe Minute aus und kommen danach von selbst zurück. " +
                              "Windows fragt einmal nach Administratorrechten.";
            var answer = owner is { IsVisible: true }
                ? MessageBox.Show(owner, question, "Update", MessageBoxButton.YesNo, MessageBoxImage.Question)
                : MessageBox.Show(question, "Update", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            // Stays open until the setup ends this program, so the file cannot be replaced.
            using var file = Updater.OpenVerified();
            if (file == null)
            {
                MessageBox.Show("Die Update-Datei ist beschädigt und wird neu geladen.", "Update", MessageBoxButton.OK, MessageBoxImage.Warning);
                _ = Updater.CheckNowAsync();
                return;
            }

            string log = Path.Combine(Updater.Folder, "setup.log");
            Log.Info($"Installing update {Updater.NewVersion}");
            Process? setup;
            // No "runas": the setup asks for the rights itself and can then start the
            // program again with the normal rights of the user.
            try { setup = Process.Start(new ProcessStartInfo(file.Name, $"{SetupArguments} /LOG=\"{log}\"") { UseShellExecute = true }); }
            catch (Win32Exception ex)
            {
                Log.Warn("Setup could not be started: " + ex.Message);
                if (ex.NativeErrorCode != 1223) // cancelled by the user
                    MessageBox.Show("Das Update konnte nicht gestartet werden:\n\n" + ex.Message, "Update", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (setup == null) return;
            // A successful setup ends this program. If we get past this line it did not run.
            await setup.WaitForExitAsync();
            Log.Warn($"Setup ended with code {setup.ExitCode}, this version keeps running");
            setup.Dispose();
        }
        finally { _installing = false; }
    }

    public void Dispose() => Updater.Dispose();
}
