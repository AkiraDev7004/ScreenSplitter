// ============================================================================
//  ScreenSplitter for macOS and Linux - main window
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Updates;
using ScreenSplitter.Desktop.Platform;

namespace ScreenSplitter.Desktop.Views;

public sealed class MainWindow : Window
{
    private static readonly int[] GridSizes = { 0, 8, 10, 16, 20, 32, 40, 64, 80, 120, 160 };
    private static readonly IBrush Panel = Brush.Parse("#141924"), Line = Brush.Parse("#2A3245"), Muted = Brush.Parse("#8B95A7"),
        Error = Brush.Parse("#F87171"), Good = Brush.Parse("#10B981"), Warn = Brush.Parse("#F59E0B");

    private readonly ISplitBackend _backend;
    private readonly ComboBox _displays = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _presets = new() { PlaceholderText = "Vorlage wählen …", MinWidth = 190 };
    private readonly ComboBox _grid = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _list = new() { Background = Brushes.Transparent, MaxHeight = 330 };
    private readonly TextBox _x = Box(), _y = Box(), _w = Box(), _h = Box();
    private readonly StackPanel _properties = new() { Spacing = 6 };
    private readonly CheckBox _autostart = new() { Content = "Beim Anmelden automatisch aktivieren" };
    private readonly CheckBox _updateCheck = new() { Content = UpdateTexts.Setting, IsChecked = true };
    private readonly TextBlock _updateText = new() { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button _updateButton = new() { Content = "Jetzt suchen" };
    private Updater? _updater;
    private Action? _quit;
    private Version? _announced;

    /// <summary>The message about a new version while it is open.</summary>
    public UpdateWindow? UpdateMessage { get; private set; }
    private readonly TextBlock _title = new() { Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) };
    private readonly TextBlock _status = new() { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _state = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _noticeAction = new() { Margin = new Thickness(12, 0, 0, 0) };
    private readonly Border _noticeBar;
    private readonly Button _apply = new() { Content = "✓  Übernehmen", Classes = { "accent" } };
    private readonly Button _disable = new() { Content = "Deaktivieren" };

    private AppSettings _settings = LayoutStore.LoadSettings();
    private string? _file;
    private bool _dirty, _updating, _busy;

    public LayoutEditor Editor { get; } = new();
    public LayoutCanvas Canvas { get; }

    /// <summary>Raised when a layout was activated or deactivated.</summary>
    public event Action? StateChanged;

    public MainWindow(ISplitBackend backend)
    {
        _backend = backend;
        Canvas = new LayoutCanvas(Editor);
        Title = "ScreenSplitter";
        Icon = new WindowIcon(OpenLogo());
        Width = 1240; Height = 780; MinWidth = 940; MinHeight = 560;
        Background = Brush.Parse("#0B0E14");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _noticeBar = new Border { Background = Brush.Parse("#3B2A12"), Padding = new Thickness(16, 10), IsVisible = false, Child = Dock(_noticeAction, _notice) };
        Content = BuildContent();

        Editor.Changed += () => { _dirty = true; Refresh(); };
        Editor.SelectionChanged += Refresh;
        Editor.Hint += SetStatus;
        _backend.Stopped += message => Dispatcher.UIThread.Post(() =>
        {
            SaveActive(false);
            Refresh();
            SetStatus(message, true);
            Show();
            Activate();
        });

        if (Program.LoadLast(_settings) is { } last)
        {
            Editor.Load(last);
            _file = Path.Combine(LayoutStore.LayoutDirectory, _settings.LastLayoutFile!);
        }
        LoadDisplays();
        Refresh();
        Opened += (_, _) => { UpdateReadiness(); };
        Activated += (_, _) => UpdateReadiness();
    }

    public static Stream OpenLogo() => typeof(MainWindow).Assembly.GetManifestResourceStream("ScreenSplitter.png")!;

    // ====================================================================== layout
    private static TextBox Box() => new() { MinWidth = 60 };

    private static DockPanel Dock(Control right, Control fill)
    {
        DockPanel.SetDock(right, Avalonia.Controls.Dock.Right);
        return new DockPanel { Children = { right, fill } };
    }

    private static TextBlock Header(string text) => new() { Text = text, Foreground = Muted, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 4) };

    private static Button Action(string text, EventHandler<RoutedEventArgs> click)
    {
        var b = new Button { Content = text };
        b.Click += click;
        return b;
    }

    private Control BuildContent()
    {
        foreach (var p in LayoutPresets.All) _presets.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        _presets.SelectionChanged += PresetSelected;
        foreach (int g in GridSizes) _grid.Items.Add(new ComboBoxItem { Content = g == 0 ? "Aus" : $"{g} px", Tag = g });
        _grid.SelectedIndex = Math.Max(0, Array.IndexOf(GridSizes, _settings.GridSize));
        Editor.GridSize = _settings.GridSize;
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedItem is not ComboBoxItem { Tag: int g }) return;
            Editor.GridSize = _settings.GridSize = g;
            SaveSettings();
            Canvas.InvalidateVisual();
        };
        _displays.SelectionChanged += (_, _) => { if (!_updating && _displays.SelectedItem is DisplayItem d) UseDisplay(d); };
        _list.SelectionChanged += (_, _) => { if (!_updating) Editor.SelectedIndex = _list.SelectedIndex; };
        foreach (var box in new[] { _x, _y, _w, _h })
        {
            box.LostFocus += (_, _) => CommitGeometry();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitGeometry(); };
        }
        _autostart.IsChecked = _backend.AutostartEnabled;
        _autostart.IsCheckedChanged += (_, _) =>
        {
            if (_updating) return;
            try { _backend.SetAutostart(_autostart.IsChecked == true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetStatus("Autostart konnte nicht geändert werden: " + ex.Message, true); }
        };
        _apply.Click += async (_, _) => await ApplyAsync(confirm: true);
        _disable.Click += async (_, _) => await DeactivateAsync();

        // ---- toolbar
        var toolbar = new Border
        {
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 10),
            Child = Dock(
                Row(_presets, Action("Neu", NewClicked), Action("Laden …", LoadClicked), Action("Speichern …", SaveClicked), new Border { Width = 10 }, _disable, _apply),
                Row(new Image { Source = new Bitmap(OpenLogo()), Width = 26, Height = 26 }, new TextBlock { Text = "ScreenSplitter", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, _title)),
        };

        // ---- side panel
        var geometry = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,12,Auto,*"), RowDefinitions = new RowDefinitions("Auto,6,Auto") };
        void Cell(Control c, int row, int column) { Avalonia.Controls.Grid.SetRow(c, row); Avalonia.Controls.Grid.SetColumn(c, column); geometry.Children.Add(c); }
        TextBlock Label(string t) => new() { Text = t, Foreground = Muted, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        Cell(Label("X"), 0, 0); Cell(_x, 0, 1); Cell(Label("Y"), 0, 3); Cell(_y, 0, 4);
        Cell(Label("B"), 2, 0); Cell(_w, 2, 1); Cell(Label("H"), 2, 3); Cell(_h, 2, 4);
        _properties.Children.Add(Header("AUSGEWÄHLTER MONITOR"));
        _properties.Children.Add(geometry);
        _properties.Children.Add(Row(Action("★ Hauptbildschirm", (_, _) => Editor.SetPrimary(Editor.SelectedIndex)), Action("Löschen", (_, _) => Editor.DeleteSelected())));
        _properties.Children.Add(Action("Freien Bereich ausfüllen", (_, _) => Editor.FillFreeSpace()));

        var side = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        side.Children.Add(Header("BILDSCHIRM"));
        side.Children.Add(_displays);
        side.Children.Add(new Border { Height = 6 });
        side.Children.Add(Action("↻ Bildschirme neu einlesen", (_, _) => { LoadDisplays(); Refresh(); }));
        side.Children.Add(Header("MONITORE"));
        side.Children.Add(_list);
        side.Children.Add(_properties);
        side.Children.Add(Header("RASTER"));
        side.Children.Add(_grid);
        side.Children.Add(Header("EINSTELLUNGEN"));
        side.Children.Add(_autostart);
        side.Children.Add(_updateCheck);
        side.Children.Add(_updateText);
        side.Children.Add(_updateButton);
        side.Children.Add(Header("BEDIENUNG"));
        side.Children.Add(new TextBlock
        {
            Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18,
            Text = "• Auf freier Fläche ziehen: neuer Monitor\n• Monitor ziehen: verschieben, Rand: Größe\n• Doppelklick: Hauptbildschirm\n• Entf: löschen · Pfeiltasten: 1 px\n• Umschalt+Pfeil: Rasterschritt · Strg+Pfeil: Größe\n• Alt beim Ziehen: Raster ignorieren",
        });

        var statusBar = new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 7), Child = Dock(_state, _status) };

        var root = new DockPanel();
        void Add(Control c, Avalonia.Controls.Dock dock) { DockPanel.SetDock(c, dock); root.Children.Add(c); }
        Add(toolbar, Avalonia.Controls.Dock.Top);
        Add(_noticeBar, Avalonia.Controls.Dock.Top);
        Add(statusBar, Avalonia.Controls.Dock.Bottom);
        Add(new Border { Width = 312, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = side } }, Avalonia.Controls.Dock.Left);
        root.Children.Add(Canvas);
        return root;
    }

    private static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        p.Children.AddRange(items);
        return p;
    }

    // ==================================================================== displays
    private void LoadDisplays()
    {
        IReadOnlyList<DisplayItem> displays;
        try { displays = _backend.GetDisplays(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Log.Error("Reading displays failed", ex);
            displays = Array.Empty<DisplayItem>();
        }
        var select = displays.FirstOrDefault(d => d.Id == Editor.Layout.Target.DevicePath) ?? displays.MaxBy(d => (long)d.Width * d.Height);
        _updating = true;
        _displays.ItemsSource = displays;
        _displays.SelectedItem = select;
        _updating = false;
        if (select != null) UseDisplay(select);
    }

    private void UseDisplay(DisplayItem d)
    {
        if (Editor.SetTarget(d.Id, d.Name, d.Width, d.Height, d.RefreshHz)) { _dirty = true; SetStatus($"Layout auf {d.Width} × {d.Height} umgerechnet."); }
        Refresh();
    }

    private void UpdateReadiness()
    {
        if (_busy) return;
        var r = _backend.Check();
        _noticeBar.IsVisible = r.Level != ReadinessLevel.Ready;
        _notice.Text = r.Message;
        _noticeAction.IsVisible = r.Action != null;
        _noticeAction.Content = r.ActionLabel;
        _noticeAction.Tag = r.Action;
        _noticeAction.Click -= NoticeActionClicked;
        _noticeAction.Click += NoticeActionClicked;
        _apply.IsEnabled = r.Level != ReadinessLevel.Blocked;
    }

    private void NoticeActionClicked(object? sender, RoutedEventArgs e)
    {
        if (_noticeAction.Tag is Action action) _ = Task.Run(action);
    }

    // ===================================================================== refresh
    private void Refresh()
    {
        _updating = true;
        var monitors = Editor.Layout.Monitors;
        _list.ItemsSource = monitors.Select((m, i) => new ListBoxItem
        {
            Padding = new Thickness(6),
            Content = Row(
                new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(LayoutCanvas.ColorFor(i)), Child = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                new TextBlock { Text = $"{m.Width} × {m.Height}{(m.IsPrimary ? "  ★" : "")}\nPosition {m.X}, {m.Y}", FontSize = 12 }),
        }).ToList();
        _list.SelectedIndex = Editor.SelectedIndex;
        _properties.IsVisible = Editor.Selected != null;
        if (Editor.Selected is { } s)
        {
            string T(int v) => v.ToString(CultureInfo.InvariantCulture);
            _x.Text = T(s.X); _y.Text = T(s.Y); _w.Text = T(s.Width); _h.Text = T(s.Height);
        }
        _title.Text = Editor.Layout.Name + (_dirty ? " *" : "");
        bool active = _backend.IsActive;
        _state.Text = active ? "● Aktiv" : "● Inaktiv";
        _state.Foreground = active ? Good : Muted;
        _disable.IsEnabled = active;
        _updating = false;

        var issues = LayoutValidator.Validate(Editor.Layout);
        var issue = issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error) ?? issues.FirstOrDefault();
        if (monitors.Count == 0) SetStatus("Ziehe mit der Maus ein Rechteck auf den Bildschirm oder wähle oben eine Vorlage.");
        else if (issue != null) { SetStatus(issue.Message); if (issue.Severity == IssueSeverity.Error) _status.Foreground = Warn; }
        else SetStatus($"{monitors.Count} Monitor(e) – bereit zum Übernehmen.");
        Canvas.InvalidateVisual();
    }

    // ------------------------------------------------------------------ updates
    public void AttachUpdates(Updater updater, Action quit)
    {
        _updater = updater;
        _quit = quit;
        _updateCheck.IsChecked = updater.Enabled;
        ToolTip.SetTip(_updateCheck, UpdateTexts.SettingHint);
        _updateCheck.IsCheckedChanged += (_, _) =>
        {
            updater.Enabled = _updateCheck.IsChecked == true;
            var settings = LayoutStore.LoadSettings();
            settings.CheckForUpdates = updater.Enabled;
            try { LayoutStore.SaveSettings(settings); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetStatus("Einstellung konnte nicht gespeichert werden: " + ex.Message, true); }
        };
        _updateButton.Click += async (_, _) => await ActOnUpdateAsync();
        updater.Changed += () => Dispatcher.UIThread.Post(ShowUpdateState);
        ShowUpdateState();
    }

    private void ShowUpdateState()
    {
        if (_updater == null) return;
        _updateText.Text = UpdateTexts.Status(_updater);
        _updateButton.Content = UpdateTexts.Button(_updater);
        _updateButton.IsEnabled = _updater.State is not (UpdateState.Checking or UpdateState.Downloading);
        UpdateMessage?.Refresh(null);
        if (!UpdateTexts.HasUpdate(_updater) || _announced == _updater.NewVersion) return;
        _announced = _updater.NewVersion; // once per version, then only the button and the menu
        ShowUpdateMessage();
    }

    private void ShowUpdateMessage()
    {
        if (_updater == null || UpdateMessage != null) return;
        UpdateMessage = new UpdateWindow(_updater, ActOnUpdateAsync);
        UpdateMessage.Closed += (_, _) => UpdateMessage = null;
        UpdateMessage.Show();
    }

    /// <summary>Button: updates, opens the download page or searches, whatever fits the current state.</summary>
    public async Task ActOnUpdateAsync()
    {
        if (_updater == null) return;
        try
        {
            if (_updater.State == UpdateState.Downloading) return;
            if (!UpdateTexts.HasUpdate(_updater)) { await _updater.CheckNowAsync(); return; }
            if (!_updater.CanDownload) { UpdateInstaller.OpenReleasePage(); UpdateMessage?.Close(); return; }

            ShowUpdateMessage(); // with the progress
            if (!await _updater.DownloadAsync()) return; // the window says why
            using var package = _updater.OpenVerified();
            if (package == null) return;
            UpdateMessage?.Refresh("Das Update wird installiert, ScreenSplitter startet gleich neu …");
            await Task.Run(() => UpdateInstaller.StartInstallation(package, _updater.Folder).Dispose());
            _quit?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Update failed", ex);
            UpdateMessage?.Refresh("Das Update konnte nicht installiert werden: " + ex.Message);
        }
    }

    private void SetStatus(string text) => SetStatus(text, false);

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.Foreground = error ? Error : Muted;
    }

    private void CommitGeometry()
    {
        if (_updating || Editor.Selected is not { } m) return;
        int P(TextBox b, int fallback) => int.TryParse(b.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        int x = P(_x, m.X), y = P(_y, m.Y), w = P(_w, m.Width), h = P(_h, m.Height);
        if (x != m.X || y != m.Y || w != m.Width || h != m.Height) Editor.SetGeometry(x, y, w, h);
    }

    // ======================================================================= files
    private void PresetSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_presets.SelectedItem is not ComboBoxItem { Tag: LayoutPreset p } || Editor.Layout.Target.Width <= 0) return;
        Dispatcher.UIThread.Post(() => _presets.SelectedIndex = -1);
        var layout = Editor.Layout.Clone();
        layout.Name = p.Name;
        layout.Monitors = p.Build(layout.Target.Width, layout.Target.Height);
        Editor.Load(layout);
        _file = null;
        _dirty = true;
        Refresh();
    }

    private void NewClicked(object? sender, RoutedEventArgs e)
    {
        var layout = Editor.Layout.Clone();
        layout.Name = "Layout";
        layout.Monitors.Clear();
        Editor.Load(layout);
        _file = null;
        _dirty = false;
        Refresh();
    }

    private static readonly FilePickerFileType JsonType = new("ScreenSplitter-Layout") { Patterns = new[] { "*.json" }, AppleUniformTypeIdentifiers = new[] { "public.json" } };

    private async Task<IStorageFolder?> LayoutFolderAsync()
    {
        Directory.CreateDirectory(LayoutStore.LayoutDirectory);
        return await StorageProvider.TryGetFolderFromPathAsync(LayoutStore.LayoutDirectory);
    }

    private async void LoadClicked(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Layout laden", FileTypeFilter = new[] { JsonType }, SuggestedStartLocation = await LayoutFolderAsync() });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            var layout = LayoutStore.Load(path);
            layout.NormalizePrimary();
            Editor.Load(layout);
            _file = path;
            _dirty = false;
            LoadDisplays();
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            SetStatus("Das Layout konnte nicht geladen werden: " + ex.Message, true);
        }
    }

    private async void SaveClicked(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Layout speichern", DefaultExtension = "json", FileTypeChoices = new[] { JsonType },
            SuggestedFileName = LayoutStore.ToFileName(Editor.Layout.Name), SuggestedStartLocation = await LayoutFolderAsync(),
        });
        if (file?.TryGetLocalPath() is { } path) Save(path);
    }

    private bool Save(string path)
    {
        try
        {
            Editor.Layout.Name = Path.GetFileNameWithoutExtension(path);
            LayoutStore.Save(Editor.Layout, path);
            _file = path;
            _dirty = false;
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Speichern fehlgeschlagen: " + ex.Message, true);
            return false;
        }
    }

    private void SaveSettings()
    {
        try { LayoutStore.SaveSettings(_settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Settings: " + ex.Message); }
    }

    private void SaveActive(bool active)
    {
        _settings.LayoutActive = active;
        SaveSettings();
    }

    // ============================================================ activate / deactivate
    /// <summary>Activates the layout; with confirmation it is reverted after 15 s without an answer.</summary>
    public async Task<bool> ApplyAsync(bool confirm)
    {
        if (_busy) return false;
        CommitGeometry();
        Editor.Layout.NormalizePrimary();
        if (LayoutValidator.Validate(Editor.Layout).FirstOrDefault(i => i.Severity == IssueSeverity.Error) is { } issue)
        {
            SetStatus("So geht es noch nicht: " + issue.Message, true);
            return false;
        }

        // The autostart needs a copy in the layout folder.
        string stored = Path.Combine(LayoutStore.LayoutDirectory, LayoutStore.ToFileName(Editor.Layout.Name));
        if ((_file == null || _dirty) && !Save(_file ?? stored)) return false;
        if (_file != stored) LayoutStore.Save(Editor.Layout, stored);

        _busy = true;
        _apply.IsEnabled = _disable.IsEnabled = false;
        SetStatus("Layout wird aktiviert …");
        string? error;
        try { error = await _backend.ActivateAsync(Editor.Layout); }
        catch (Exception ex) { Log.Error("Activation failed", ex); error = ex.Message; }

        bool keep = error == null;
        if (keep && confirm) keep = await ConfirmWindow.AskAsync(15);
        if (error == null && !keep) await _backend.DeactivateAsync();

        _busy = false;
        _settings.LastLayoutFile = Path.GetFileName(stored);
        SaveActive(keep);
        UpdateReadiness();
        Refresh();
        if (error != null) SetStatus(error, true);
        else SetStatus(keep ? $"Layout „{Editor.Layout.Name}“ ist aktiv." : "Nicht bestätigt – der vorherige Zustand ist wiederhergestellt.");
        StateChanged?.Invoke();
        return keep;
    }

    public async Task DeactivateAsync()
    {
        if (_busy) return;
        await _backend.DeactivateAsync();
        SaveActive(false);
        Refresh();
        SetStatus("Layout deaktiviert – der ursprüngliche Zustand ist wiederhergestellt.");
        StateChanged?.Invoke();
    }

    public Task ToggleAsync() => _backend.IsActive ? DeactivateAsync() : ApplyAsync(confirm: false);

    /// <summary>Autostart: activates the last layout if it was active. False if the window should be shown.</summary>
    public async Task<bool> RestoreLastAsync() => !_settings.LayoutActive || await ApplyAsync(confirm: false);
}
