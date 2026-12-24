// ============================================================================
//  ScreenSplitter for macOS and Linux - application, tray/menu bar icon
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Updates;
using ScreenSplitter.Desktop.Platform;
using ScreenSplitter.Desktop.Views;

namespace ScreenSplitter.Desktop;

public sealed class App : Application
{
    private ISplitBackend? _backend;
    private MainWindow? _window;
    private NativeMenuItem? _toggle, _updateItem;
    private Updater? _updater;

    public override void Initialize()
    {
        Name = "ScreenSplitter";
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _backend = SplitBackend.Create();
            _window = new MainWindow(_backend);
            _window.StateChanged += UpdateTray;
            _window.Closing += (_, e) =>
            {
                // macOS: the virtual monitors live as long as the app, so closing the
                // window only hides it. Linux: nothing has to keep running.
                if (!_backend.RequiresRunningApp || e.CloseReason != WindowCloseReason.WindowClosing) return;
                e.Cancel = true;
                _window.Hide();
            };
            _window.Closed += (_, _) => desktop.Shutdown();
            desktop.Exit += (_, _) => { _updater?.Dispose(); _backend.Dispose(); };

            if (_backend.RequiresRunningApp) CreateTray(desktop);

            // Looks for updates now and every 30 minutes while the program runs.
            _updater = new Updater { CanInstall = UpdateInstaller.CanInstall };
            _updater.Enabled = LayoutStore.LoadSettings().CheckForUpdates;
            _window.AttachUpdates(_updater, quit: () => desktop.Shutdown());
            _updater.Changed += () => Dispatcher.UIThread.Post(UpdateTray);
            _updater.Start();
            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
                activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); };

            bool tray = desktop.Args?.Contains("--tray", StringComparer.OrdinalIgnoreCase) == true;
            if (!tray) _window.Show();
            else Dispatcher.UIThread.Post(async () => { if (!await _window.RestoreLastAsync()) ShowWindow(); });
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void ShowWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void CreateTray(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var open = new NativeMenuItem("Editor öffnen");
        open.Click += (_, _) => ShowWindow();
        _toggle = new NativeMenuItem("Layout aktivieren");
        _toggle.Click += async (_, _) => { if (_window != null) await _window.ToggleAsync(); };
        _updateItem = new NativeMenuItem("Update herunterladen …") { IsVisible = false };
        _updateItem.Click += async (_, _) => { if (_window != null) await _window.ActOnUpdateAsync(); };
        var quit = new NativeMenuItem("ScreenSplitter beenden");
        quit.Click += (_, _) => desktop.Shutdown();

        var icon = new TrayIcon
        {
            Icon = new WindowIcon(MainWindow.OpenLogo()),
            ToolTipText = "ScreenSplitter",
            Menu = new NativeMenu { open, _toggle, new NativeMenuItemSeparator(), _updateItem, quit },
        };
        TrayIcon.SetIcons(this, new TrayIcons { icon });
    }

    private void UpdateTray()
    {
        if (_toggle != null && _backend != null) _toggle.Header = _backend.IsActive ? "Layout deaktivieren" : "Layout aktivieren";
        if (_updateItem == null || _updater == null) return;
        _updateItem.IsVisible = UpdateTexts.HasUpdate(_updater);
        _updateItem.Header = $"Update auf {_updater.NewVersion} {(_updater.State == UpdateState.Ready ? "installieren" : "herunterladen")} …";
    }
}
