// ============================================================================
//  ScreenSplitter - application entry: single instance, tray icon, hotkey
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenSplitter.App.Services;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Ipc;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Updates;
using Forms = System.Windows.Forms;

namespace ScreenSplitter.App;

public partial class App : Application
{
    private const string MutexName = @"Local\ScreenSplitter.App.SingleInstance";
    private const string ShowEventName = @"Local\ScreenSplitter.App.Show";
    private const int EmergencyHotkeyId = 0x5353;
    private const int ConfirmSeconds = 15;

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Forms.NotifyIcon? _tray;
    private HwndSource? _hotkeyWindow;
    private MainWindow? _window;
    private bool _trayHintShown;
    private readonly ServiceConnection _service = new();
    private UpdateController? _updates;
    private bool _balloonIsUpdate;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.Initialize("App");

        // ----- single instance: a second start just shows the existing window
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            if (e.Args.Contains("--render-test")) { Shutdown(1); return; } // do not disturb the running program
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var showThread = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(ShowMainWindow);
        }) { IsBackground = true, Name = "ShowEventListener" };
        showThread.Start();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show("Unerwarteter Fehler:\n" + args.Exception.Message + $"\n\nDetails im Log: {Log.FilePath}",
                "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception", args.ExceptionObject as Exception);

        CreateTray();
        RegisterEmergencyHotkey();

        _window = new MainWindow(_service);
        _updates = new UpdateController(text => { ShowBalloon(text); _balloonIsUpdate = true; });
        _updates.Updater.Enabled = LayoutStore.LoadSettings().CheckForUpdates;
        _window.AttachUpdates(_updates);

        // Self test: "--render-test <file.png>" renders the editor with a sample
        // layout into a PNG and exits (used for automated UI smoke tests / CI).
        int rt = Array.FindIndex(e.Args, a => a.Equals("--render-test", StringComparison.OrdinalIgnoreCase));
        if (rt >= 0 && rt + 1 < e.Args.Length)
        {
            string output = e.Args[rt + 1];
            _window.Left = -20000; // off-screen
            _window.ShowActivated = false;
            _window.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await Task.Delay(1500);
                    _window.RunRenderTest(output, documentation: e.Args.Any(a => a.Equals("--docs", StringComparison.OrdinalIgnoreCase)));
                }
                catch (Exception ex)
                {
                    Log.Error("Render test failed", ex);
                    Environment.ExitCode = 1;
                }
                ExitApplication();
            }, DispatcherPriority.ApplicationIdle);
            return;
        }

        bool startHidden = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startHidden) _window.Show();
        _trayHintShown = startHidden;

        // Looks for updates now and every 30 minutes, also when only the tray icon runs.
        _updates.Updater.Start();
        if (e.Args.Any(a => a.Equals("--updated", StringComparison.OrdinalIgnoreCase)))
            ShowBalloon($"ScreenSplitter wurde auf Version {_updates.Updater.CurrentVersion.ToString(3)} aktualisiert.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updates?.Dispose();
        if (_hotkeyWindow != null)
        {
            NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, EmergencyHotkeyId);
            _hotkeyWindow.Dispose();
        }
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    // ===================================================================== window
    public void ShowMainWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    public void NotifyHiddenToTray()
    {
        if (_trayHintShown || _tray == null) return;
        _trayHintShown = true;
        _balloonIsUpdate = false;
        _tray.ShowBalloonTip(4000, "ScreenSplitter läuft weiter",
            "Das Programm ist im Infobereich der Taskleiste. Rechtsklick auf das Symbol für das Menü.", Forms.ToolTipIcon.Info);
    }

    private void ExitApplication()
    {
        if (_window != null)
        {
            _window.AllowClose = true;
            _window.Close();
        }
        Shutdown();
    }

    // ======================================================================= tray
    private void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/ScreenSplitter.ico"))?.Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = iconStream != null ? new System.Drawing.Icon(iconStream) : System.Drawing.SystemIcons.Application,
            Text = "ScreenSplitter",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        _tray.DoubleClick += (_, _) => ShowMainWindow();
        _tray.BalloonTipClicked += (_, _) => { if (_balloonIsUpdate && _updates != null) _ = _updates.ActAsync(null); };
        _tray.ContextMenuStrip.Opening += async (_, _) => await RebuildTrayMenuAsync();
        _ = RebuildTrayMenuAsync();
    }

    private async Task RebuildTrayMenuAsync()
    {
        if (_tray?.ContextMenuStrip == null) return;
        await _service.RefreshAsync();
        var status = _service.LastStatus;
        var menu = _tray.ContextMenuStrip;
        menu.Items.Clear();

        string state = status == null ? "Dienst nicht erreichbar"
            : status.State == ServiceState.Active ? $"Aktiv: {status.ActiveLayoutName}"
            : status.State == ServiceState.Error ? "Fehler" : "Inaktiv";
        menu.Items.Add(new Forms.ToolStripMenuItem(state) { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());

        menu.Items.Add("Editor öffnen", null, (_, _) => Dispatcher.BeginInvoke(ShowMainWindow));

        bool active = status?.State is ServiceState.Active or ServiceState.PendingConfirmation;
        var toggle = new Forms.ToolStripMenuItem(active ? "Layout deaktivieren" : "Layout aktivieren") { Enabled = status != null };
        toggle.Click += async (_, _) =>
        {
            if (active) await DisableLayoutAsync(null);
            else await SendSimpleAsync(ServiceCommands.Enable, "Layout aktiviert.");
        };
        menu.Items.Add(toggle);

        var switchMenu = new Forms.ToolStripMenuItem("Layout wechseln") { Enabled = status != null };
        try
        {
            if (Directory.Exists(LayoutStore.LayoutDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(LayoutStore.LayoutDirectory, "*.json").OrderBy(f => f))
                {
                    string path = file;
                    var item = new Forms.ToolStripMenuItem(Path.GetFileNameWithoutExtension(file))
                    {
                        Checked = status?.State == ServiceState.Active &&
                                  string.Equals(status.ActiveLayoutName, Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase),
                    };
                    item.Click += async (_, _) =>
                    {
                        try
                        {
                            var layout = LayoutStore.Load(path);
                            await Dispatcher.InvokeAsync(() => ApplyLayoutWithConfirmationAsync(layout, null)).Task.Unwrap();
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                        {
                            ShowBalloon("Layout konnte nicht geladen werden: " + ex.Message, Forms.ToolTipIcon.Error);
                        }
                    };
                    switchMenu.DropDownItems.Add(item);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Layout directory not readable: " + ex.Message);
        }
        if (switchMenu.DropDownItems.Count == 0) switchMenu.DropDownItems.Add(new Forms.ToolStripMenuItem("(keine gespeicherten Layouts)") { Enabled = false });
        menu.Items.Add(switchMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        if (_updates is { } updates && UpdateTexts.HasUpdate(updates.Updater))
        {
            string text = updates.Updater.State == UpdateState.Ready ? "Update auf {0} installieren …" : "Update auf {0} herunterladen …";
            menu.Items.Add(string.Format(text, updates.Updater.NewVersion), null, (_, _) => Dispatcher.BeginInvoke(() => updates.ActAsync(null)));
        }
        menu.Items.Add("Beenden", null, (_, _) => Dispatcher.BeginInvoke(ExitApplication));
    }

    private void ShowBalloon(string text, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info)
    {
        _balloonIsUpdate = false;
        _tray?.ShowBalloonTip(4000, "ScreenSplitter", text, icon);
    }

    // ================================================================== hotkey
    private void RegisterEmergencyHotkey()
    {
        var parameters = new HwndSourceParameters("ScreenSplitterHotkey") { Width = 0, Height = 0, WindowStyle = 0 };
        _hotkeyWindow = new HwndSource(parameters);
        _hotkeyWindow.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == EmergencyHotkeyId)
            {
                handled = true;
                Log.Warn("Emergency hotkey pressed - disabling layout");
                _ = DisableLayoutAsync(null);
            }
            return IntPtr.Zero;
        });
        // Ctrl+Alt+Shift+F12. The compositor registers the same hotkey on the
        // input desktop, so it also works when this GUI is not running.
        if (!NativeMethods.RegisterHotKey(_hotkeyWindow.Handle, EmergencyHotkeyId,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F12))
        {
            Log.Warn("Emergency hotkey could not be registered (probably already registered by the compositor).");
        }
    }

    // ============================================================= service actions
    /// <summary>
    /// Applies a layout; the service reverts automatically unless the user
    /// confirms within <see cref="ConfirmSeconds"/> (like Windows' own display dialog).
    /// </summary>
    public async Task ApplyLayoutWithConfirmationAsync(LayoutDefinition layout, Window? owner)
    {
        var response = await _service.TrySendAsync(
            new ServiceRequest { Command = ServiceCommands.Apply, Layout = layout, ConfirmSeconds = ConfirmSeconds },
            TimeSpan.FromSeconds(120));

        if (response == null)
        {
            ShowError(owner, "Der ScreenSplitter-Dienst ist nicht erreichbar.\n\n" +
                             "Bitte installiere ScreenSplitter mit dem Setup (der Dienst und der Treiber werden dabei eingerichtet).");
            return;
        }
        if (!response.Ok)
        {
            ShowError(owner, "Das Layout konnte nicht aktiviert werden:\n\n" + response.Error +
                             "\n\nDer ursprüngliche Anzeigezustand wurde wiederhergestellt.");
            return;
        }

        // Give Windows a moment to settle before showing the dialog.
        await Task.Delay(500);
        var dlg = new ConfirmWindow(Math.Max(5, response.ConfirmSecondsLeft > 0 ? response.ConfirmSecondsLeft - 1 : ConfirmSeconds - 1));
        dlg.ShowDialog();

        if (dlg.Confirmed)
        {
            var confirm = await _service.TrySendAsync(new ServiceRequest { Command = ServiceCommands.Confirm });
            if (confirm?.Ok == true) ShowBalloon($"Layout \"{layout.Name}\" ist aktiv.");
            else ShowError(owner, "Die Bestätigung kam zu spät, der vorherige Zustand wurde wiederhergestellt.");
        }
        else
        {
            await _service.TrySendAsync(new ServiceRequest { Command = ServiceCommands.Disable }, TimeSpan.FromSeconds(30));
            ShowBalloon("Änderung verworfen, vorheriger Zustand wiederhergestellt.");
        }
    }

    public async Task DisableLayoutAsync(Window? owner)
    {
        var response = await _service.TrySendAsync(new ServiceRequest { Command = ServiceCommands.Disable }, TimeSpan.FromSeconds(30));
        if (response == null) ShowError(owner, "Der ScreenSplitter-Dienst ist nicht erreichbar.");
        else if (!response.Ok) ShowError(owner, "Deaktivieren fehlgeschlagen: " + response.Error);
        else ShowBalloon("Layout deaktiviert – Originalzustand wiederhergestellt.");
    }

    private async Task SendSimpleAsync(string command, string successMessage)
    {
        var response = await _service.TrySendAsync(new ServiceRequest { Command = command }, TimeSpan.FromSeconds(120));
        if (response == null) ShowBalloon("Dienst nicht erreichbar.", Forms.ToolTipIcon.Error);
        else if (!response.Ok) ShowBalloon(response.Error ?? "Fehler", Forms.ToolTipIcon.Error);
        else ShowBalloon(successMessage);
    }

    /// <summary>Changes a setting through the service (which owns settings.json).</summary>
    public async Task<bool> UpdateSettingsAsync(Action<AppSettings> change)
    {
        var settings = _service.LastStatus?.Settings ?? LayoutStore.LoadSettings();
        change(settings);
        var response = await _service.TrySendAsync(new ServiceRequest { Command = ServiceCommands.SetSettings, Settings = settings });
        if (response?.Ok == true) return true;

        // Fallback without service (e.g. during development): write directly if permitted.
        try
        {
            LayoutStore.SaveSettings(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Settings could not be saved: " + ex.Message);
            return false;
        }
    }

    private static void ShowError(Window? owner, string message)
    {
        if (owner != null) MessageBox.Show(owner, message, "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(message, "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
