// ============================================================================
//  ScreenSplitter - main window (layout editor)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenSplitter.App.Controls;
using ScreenSplitter.App.Services;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Displays;
using ScreenSplitter.Core.Ipc;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.App;

public sealed class MonitorItem
{
    public required int Number { get; init; }
    public required Brush Brush { get; init; }
    public required string Size { get; init; }
    public required string Position { get; init; }
    public required Visibility PrimaryVisibility { get; init; }
}

public partial class MainWindow : Window
{
    private static readonly int[] GridSizes = { 0, 8, 10, 16, 20, 32, 40, 64, 80, 120, 160 };

    private readonly ServiceConnection _service;
    private LayoutDefinition _layout = new();
    private string? _layoutFile;
    private bool _dirty;
    private bool _suppressEvents;
    private readonly DispatcherTimer _statusTimer;

    public bool AllowClose { get; set; }

    public MainWindow(ServiceConnection service)
    {
        _service = service;
        InitializeComponent();

        PresetCombo.Items.Add(new ComboBoxItem { Content = "Vorlage wählen…", IsEnabled = false });
        foreach (var preset in LayoutPresets.All) PresetCombo.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
        PresetCombo.SelectedIndex = 0;

        foreach (int g in GridSizes)
            GridCombo.Items.Add(new ComboBoxItem { Content = g == 0 ? "Aus" : $"{g} px", Tag = g });

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Tick += async (_, _) => await RefreshServiceStatusAsync();

        Loaded += OnLoaded;
        Closing += OnClosing;
        _service.StatusChanged += (_, _) => Dispatcher.BeginInvoke(UpdateServiceStatusUi);
    }

    // ===================================================================== startup
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var settings = LayoutStore.LoadSettings();
        _suppressEvents = true;
        GridCombo.SelectedIndex = Math.Max(0, Array.IndexOf(GridSizes, settings.GridSize));
        AutostartCheck.IsChecked = settings.StartWithWindows;
        LockCursorCheck.IsChecked = settings.LockCursorInGames;
        ShowPicture(settings.Picture ?? new PictureSettings());
        _suppressEvents = false;
        Canvas.GridSize = settings.GridSize;

        // Restore the last used layout (if any).
        if (settings.LastLayoutFile != null)
        {
            var path = Path.Combine(LayoutStore.LayoutDirectory, settings.LastLayoutFile);
            if (File.Exists(path))
            {
                try
                {
                    _layout = LayoutStore.Load(path);
                    _layoutFile = path;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                {
                    Log.Warn($"Last layout could not be loaded: {ex.Message}");
                }
            }
        }

        RefreshDisplays();
        UpdateAll();
        await RefreshServiceStatusAsync();
        _statusTimer.Start();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (AllowClose) return;
        // Closing the window only hides it; the tray icon keeps running.
        e.Cancel = true;
        Hide();
        ((App)Application.Current).NotifyHiddenToTray();
    }

    // ==================================================================== displays
    private void RefreshDisplays()
    {
        IReadOnlyList<DisplayInfo> displays;
        try
        {
            displays = DisplayEnumerator.GetActiveDisplays();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Error("Display enumeration failed", ex);
            SetStatus("Bildschirme konnten nicht gelesen werden: " + ex.Message, true);
            return;
        }

        Picker.Displays = displays;
        var physical = displays.Where(d => !d.IsScreenSplitterMonitor).ToList();

        // Prefer the display of the current layout, otherwise the largest one.
        DisplayInfo? select = null;
        if (!string.IsNullOrEmpty(_layout.Target.DevicePath))
            select = physical.FirstOrDefault(d => string.Equals(d.DevicePath, _layout.Target.DevicePath, StringComparison.OrdinalIgnoreCase));
        select ??= physical.OrderByDescending(d => (long)d.Width * d.Height).FirstOrDefault();

        _suppressEvents = true;
        Picker.SelectedDisplay = select;
        _suppressEvents = false;
        if (select != null) ApplyTargetDisplay(select, capture: true);
    }

    private void Picker_SelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents || Picker.SelectedDisplay == null) return;
        ApplyTargetDisplay(Picker.SelectedDisplay, capture: true);
        UpdateAll();
    }

    /// <summary>Makes the given display the layout target; scales existing monitors if the resolution differs.</summary>
    private void ApplyTargetDisplay(DisplayInfo display, bool capture)
    {
        var t = _layout.Target;
        int newW = display.Width, newH = display.Height;

        if (t.Width > 0 && t.Height > 0 && (t.Width != newW || t.Height != newH) && _layout.Monitors.Count > 0)
        {
            double sx = newW / (double)t.Width, sy = newH / (double)t.Height;
            foreach (var m in _layout.Monitors)
            {
                int x0 = Even(m.X * sx), y0 = Even(m.Y * sy);
                int x1 = m.Right == t.Width ? newW : Even(m.Right * sx);
                int y1 = m.Bottom == t.Height ? newH : Even(m.Bottom * sy);
                m.X = x0; m.Y = y0; m.Width = x1 - x0; m.Height = y1 - y0;
            }
            SetStatus($"Layout auf {newW} × {newH} skaliert.");
            _dirty = true;
        }

        t.DevicePath = display.DevicePath;
        t.FriendlyName = display.FriendlyName;
        t.Width = newW;
        t.Height = newH;
        t.RefreshHz = display.RefreshHz;

        SelectedDisplayText.Text = $"{display.FriendlyName}  ·  {display.Width} × {display.Height} @ {display.RefreshHz} Hz" +
                                   (display.IsPrimary ? "  ·  Hauptbildschirm" : "");
        if (capture) Canvas.PreviewImage = ScreenCapture.Capture(display);
        Canvas.Layout = null;       // force DP change notification
        Canvas.Layout = _layout;
    }

    private void RefreshDisplays_Click(object sender, RoutedEventArgs e)
    {
        RefreshDisplays();
        UpdateAll();
    }

    private void RefreshPreview_Click(object sender, RoutedEventArgs e)
    {
        if (Picker.SelectedDisplay == null) return;
        // Hide our own window briefly so it is not part of the screenshot.
        var oldOpacity = Opacity;
        Opacity = 0;
        Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        Thread.Sleep(150);
        Canvas.PreviewImage = ScreenCapture.Capture(Picker.SelectedDisplay);
        Opacity = oldOpacity;
    }

    // ================================================================= editor events
    private void Canvas_LayoutChanged(object? sender, EventArgs e)
    {
        _dirty = true;
        UpdateAll();
    }

    private void Canvas_LayoutChanging(object? sender, EventArgs e) => UpdateProperties();

    private void Canvas_SelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents) return;
        _suppressEvents = true;
        MonitorList.SelectedIndex = Canvas.SelectedIndex;
        _suppressEvents = false;
        UpdateProperties();
    }

    private void Canvas_Hint(object? sender, string message) => SetStatus(message);

    private void MonitorList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        Canvas.SelectedIndex = MonitorList.SelectedIndex;
    }

    // =================================================================== properties
    private void Property_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Property_Commit(sender, e);
    }

    private void Property_Commit(object sender, RoutedEventArgs e)
    {
        int idx = Canvas.SelectedIndex;
        if (_suppressEvents || idx < 0 || idx >= _layout.Monitors.Count) return;
        var m = _layout.Monitors[idx];
        int tw = _layout.Target.Width, th = _layout.Target.Height;

        int Parse(TextBox box, int fallback) =>
            int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int v) ? v : fallback;

        int w = Math.Clamp(Parse(WBox, m.Width), LayoutValidator.MinDimension, Math.Max(LayoutValidator.MinDimension, tw));
        int h = Math.Clamp(Parse(HBox, m.Height), LayoutValidator.MinDimension, Math.Max(LayoutValidator.MinDimension, th));
        int x = Math.Clamp(Parse(XBox, m.X), 0, Math.Max(0, tw - w));
        int y = Math.Clamp(Parse(YBox, m.Y), 0, Math.Max(0, th - h));
        if (x == m.X && y == m.Y && w == m.Width && h == m.Height)
        {
            UpdateProperties();
            return;
        }
        m.X = x; m.Y = y; m.Width = w; m.Height = h;
        _dirty = true;
        Canvas.InvalidateVisual();
        UpdateAll();
    }

    private void SetPrimary_Click(object sender, RoutedEventArgs e) => Canvas.SetPrimary(Canvas.SelectedIndex);

    private void Delete_Click(object sender, RoutedEventArgs e) => Canvas.DeleteSelected();

    // ===================================================================== toolbar
    private void Preset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PresetCombo.SelectedItem is not ComboBoxItem { Tag: LayoutPreset preset }) return;
        PresetCombo.SelectedIndex = 0;
        if (_layout.Target.Width <= 0) return;
        if (_layout.Monitors.Count > 0 &&
            MessageBox.Show(this, $"Vorlage \"{preset.Name}\" anwenden? Die aktuellen Monitore werden ersetzt.", "ScreenSplitter",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _layout.Monitors = preset.Build(_layout.Target.Width, _layout.Target.Height);
        _layout.Name = preset.Name;
        Canvas.SelectedIndex = 0;
        _dirty = true;
        Canvas.InvalidateVisual();
        UpdateAll();
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (_layout.Monitors.Count > 0 &&
            MessageBox.Show(this, "Alle Monitore entfernen?", "ScreenSplitter", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _layout.Monitors.Clear();
        _layout.Name = "Layout";
        _layoutFile = null;
        Canvas.SelectedIndex = -1;
        _dirty = true;
        Canvas.InvalidateVisual();
        UpdateAll();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_layoutFile is { } file && File.Exists(file))
        {
            LoadLayoutFile(file);
            SetStatus("Auf den gespeicherten Stand zurückgesetzt.");
        }
        else
        {
            _layout.Monitors.Clear();
            Canvas.SelectedIndex = -1;
            Canvas.InvalidateVisual();
            _dirty = false;
            UpdateAll();
            SetStatus("Layout geleert.");
        }
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Layout laden",
            Filter = "ScreenSplitter-Layout (*.json)|*.json|Alle Dateien (*.*)|*.*",
            InitialDirectory = EnsureLayoutDirectory(),
        };
        if (dlg.ShowDialog(this) == true) LoadLayoutFile(dlg.FileName);
    }

    private void LoadLayoutFile(string path)
    {
        try
        {
            var layout = LayoutStore.Load(path);
            layout.NormalizePrimary();
            _layout = layout;
            _layoutFile = path;
            _dirty = false;

            // Re-target to the matching physical display (scales if resolution differs).
            var displays = Picker.Displays ?? Array.Empty<DisplayInfo>();
            var match = displays.FirstOrDefault(d => !d.IsScreenSplitterMonitor &&
                            string.Equals(d.DevicePath, layout.Target.DevicePath, StringComparison.OrdinalIgnoreCase))
                        ?? Picker.SelectedDisplay;
            if (match != null)
            {
                _suppressEvents = true;
                Picker.SelectedDisplay = match;
                _suppressEvents = false;
                ApplyTargetDisplay(match, capture: true);
            }
            Canvas.SelectedIndex = -1;
            Canvas.Layout = null;
            Canvas.Layout = _layout;
            UpdateAll();
            SetStatus($"Layout \"{layout.Name}\" geladen.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Das Layout konnte nicht geladen werden:\n" + ex.Message, "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveAs();

    private bool SaveAs()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Layout speichern",
            Filter = "ScreenSplitter-Layout (*.json)|*.json",
            InitialDirectory = EnsureLayoutDirectory(),
            FileName = _layoutFile != null ? Path.GetFileName(_layoutFile) : LayoutStore.ToFileName(_layout.Name),
        };
        if (dlg.ShowDialog(this) != true) return false;
        return SaveTo(dlg.FileName);
    }

    private bool SaveTo(string path)
    {
        try
        {
            _layout.Name = Path.GetFileNameWithoutExtension(path);
            LayoutStore.Save(_layout, path);
            _layoutFile = path;
            _dirty = false;
            UpdateAll();
            SetStatus($"Gespeichert: {path}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Speichern fehlgeschlagen:\n" + ex.Message, "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private static string EnsureLayoutDirectory()
    {
        try
        {
            Directory.CreateDirectory(LayoutStore.LayoutDirectory);
            return LayoutStore.LayoutDirectory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
    }

    // ================================================================ apply / disable
    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        CommitFocusedTextBox();
        _layout.NormalizePrimary();
        var issues = LayoutValidator.Validate(_layout);
        if (LayoutValidator.HasErrors(issues))
        {
            MessageBox.Show(this, "Das Layout kann so nicht übernommen werden:\n\n• " +
                string.Join("\n• ", issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message)),
                "ScreenSplitter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // The service persists the layout itself; we also keep a named copy for the user.
        if (_layoutFile == null)
        {
            string auto = Path.Combine(EnsureLayoutDirectory(), LayoutStore.ToFileName(_layout.Name));
            SaveTo(auto);
        }
        else if (_dirty)
        {
            SaveTo(_layoutFile);
        }

        ApplyButton.IsEnabled = false;
        try
        {
            await ((App)Application.Current).ApplyLayoutWithConfirmationAsync(_layout, this);
        }
        finally
        {
            ApplyButton.IsEnabled = true;
            await RefreshServiceStatusAsync();
        }
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        await ((App)Application.Current).DisableLayoutAsync(this);
        await RefreshServiceStatusAsync();
    }

    private void CommitFocusedTextBox()
    {
        if (Keyboard.FocusedElement is TextBox tb && (tb == XBox || tb == YBox || tb == WBox || tb == HBox))
            Property_Commit(tb, new RoutedEventArgs());
    }

    // ===================================================================== settings
    private void GridCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridCombo.SelectedItem is not ComboBoxItem { Tag: int size }) return;
        Canvas.GridSize = size;
        if (_suppressEvents) return;
        _ = ((App)Application.Current).UpdateSettingsAsync(s => s.GridSize = size);
    }

    private void ShowGrid_Click(object sender, RoutedEventArgs e) => Canvas.ShowGrid = ShowGridCheck.IsChecked == true;

    private async void Autostart_Click(object sender, RoutedEventArgs e)
    {
        bool value = AutostartCheck.IsChecked == true;
        TrayAutostart.Set(value);
        bool ok = await ((App)Application.Current).UpdateSettingsAsync(s => s.StartWithWindows = value);
        SetStatus(ok
            ? (value ? "Autostart aktiviert: das letzte Layout wird beim PC-Start automatisch geladen." : "Autostart deaktiviert.")
            : "Einstellung konnte nicht gespeichert werden (Dienst nicht erreichbar).", !ok);
    }

    private async void LockCursor_Click(object sender, RoutedEventArgs e)
    {
        bool value = LockCursorCheck.IsChecked == true;
        bool ok = await ((App)Application.Current).UpdateSettingsAsync(s => s.LockCursorInGames = value);
        SetStatus(ok
            ? (value ? "In Spielen bleibt die Maus im Spiel. Mit Alt+Tab kommst du heraus." : "Die Maus wird in Spielen nicht mehr festgehalten.")
            : "Einstellung konnte nicht gespeichert werden (Dienst nicht erreichbar).", !ok);
    }

    // ====================================================================== picture
    private DispatcherTimer? _pictureTimer;

    private void ShowPicture(PictureSettings p)
    {
        GammaSlider.Value = p.Gamma;
        BrightnessSlider.Value = p.Brightness;
        ContrastSlider.Value = p.Contrast;
        VibranceSlider.Value = p.Vibrance;
        ShowPictureNumbers();
    }

    private void ShowPictureNumbers()
    {
        GammaText.Text = (GammaSlider.Value / 100).ToString("0.00");
        BrightnessText.Text = BrightnessSlider.Value.ToString("0");
        ContrastText.Text = ContrastSlider.Value.ToString("0");
        VibranceText.Text = VibranceSlider.Value.ToString("0");
    }

    private void Picture_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _suppressEvents) return;
        ShowPictureNumbers();
        // While a slider moves the picture follows about ten times a second.
        if (_pictureTimer == null)
        {
            _pictureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _pictureTimer.Tick += PictureTimer_Tick;
        }
        if (!_pictureTimer.IsEnabled) _pictureTimer.Start();
    }

    private async void PictureTimer_Tick(object? sender, EventArgs e)
    {
        _pictureTimer!.Stop();
        var picture = new PictureSettings
        {
            Gamma = (int)Math.Round(GammaSlider.Value),
            Brightness = (int)Math.Round(BrightnessSlider.Value),
            Contrast = (int)Math.Round(ContrastSlider.Value),
            Vibrance = (int)Math.Round(VibranceSlider.Value),
        };
        bool ok = await ((App)Application.Current).UpdateSettingsAsync(s => s.Picture = picture);
        if (!ok) SetStatus("Einstellung konnte nicht gespeichert werden (Dienst nicht erreichbar).", true);
    }

    private void PictureReset_Click(object sender, RoutedEventArgs e) => ShowPicture(new PictureSettings());

    // ====================================================================== updates
    private UpdateController? _updates;

    public void AttachUpdates(UpdateController updates)
    {
        _updates = updates;
        UpdateCheck.IsChecked = updates.Updater.Enabled;
        UpdateCheck.ToolTip = UpdateTexts.SettingHint;
        updates.Updater.Changed += () => Dispatcher.BeginInvoke(ShowUpdateState);
        ShowUpdateState();
    }

    private void ShowUpdateState()
    {
        if (_updates == null) return;
        UpdateText.Text = UpdateTexts.Status(_updates.Updater);
        UpdateButton.Content = UpdateTexts.Button(_updates.Updater);
        UpdateButton.IsEnabled = _updates.Updater.State is not (UpdateState.Checking or UpdateState.Downloading);
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_updates != null) await _updates.ActAsync();
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        bool value = UpdateCheck.IsChecked == true;
        if (_updates != null) _updates.Updater.Enabled = value;
        bool ok = await ((App)Application.Current).UpdateSettingsAsync(s => s.CheckForUpdates = value);
        SetStatus(ok
            ? (value ? "Updates werden beim Start und alle 30 Minuten gesucht." : "Automatische Update-Suche ausgeschaltet.")
            : "Einstellung konnte nicht gespeichert werden (Dienst nicht erreichbar).", !ok);
    }

    // ======================================================================= status
    private async Task RefreshServiceStatusAsync()
    {
        await _service.RefreshAsync();
        UpdateServiceStatusUi();
    }

    private void UpdateServiceStatusUi()
    {
        var s = _service.LastStatus;
        if (s == null)
        {
            ServiceDot.Fill = (Brush)FindResource("DangerBrush");
            ServiceText.Text = "Dienst nicht erreichbar – bitte ScreenSplitter neu installieren";
            DisableButton.IsEnabled = false;
            return;
        }
        DisableButton.IsEnabled = s.State is ServiceState.Active or ServiceState.PendingConfirmation or ServiceState.Error;
        (string text, string brush) = s.State switch
        {
            ServiceState.Active => ($"Aktiv: {s.ActiveLayoutName}", "OkBrush"),
            ServiceState.PendingConfirmation => ($"Wartet auf Bestätigung ({s.ConfirmSecondsLeft} s)", "WarnBrush"),
            ServiceState.Activating => ("Wird aktiviert…", "WarnBrush"),
            ServiceState.Error => ($"Fehler: {s.Error}", "DangerBrush"),
            _ => (s.DriverAvailable ? "Inaktiv (Treiber bereit)" : "Inaktiv – Treiber nicht gefunden", s.DriverAvailable ? "MutedBrush" : "WarnBrush"),
        };
        ServiceDot.Fill = (Brush)FindResource(brush);
        ServiceText.Text = text;
    }

    private void UpdateAll()
    {
        // Monitor list
        _suppressEvents = true;
        MonitorList.ItemsSource = _layout.Monitors.Select((m, i) => new MonitorItem
        {
            Number = i + 1,
            Brush = new SolidColorBrush(LayoutCanvas.ColorFor(i)),
            Size = $"{m.Width} × {m.Height}",
            Position = $"Position {m.X}, {m.Y}",
            PrimaryVisibility = m.IsPrimary ? Visibility.Visible : Visibility.Collapsed,
        }).ToList();
        MonitorList.SelectedIndex = Canvas.SelectedIndex;
        _suppressEvents = false;
        EmptyListHint.Visibility = _layout.Monitors.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateProperties();

        LayoutNameText.Text = (_layout.Name ?? "Layout") + (_dirty ? " *" : "");

        // Validation summary
        var issues = LayoutValidator.Validate(_layout);
        var first = issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error) ?? issues.FirstOrDefault();
        if (_layout.Monitors.Count == 0) SetStatus("Ziehe mit der Maus ein Rechteck auf den Bildschirm, um einen virtuellen Monitor anzulegen.");
        else if (first != null) SetStatus(first.Message, first.Severity == IssueSeverity.Error);
        else SetStatus($"{_layout.Monitors.Count} Monitor(e) – bereit zum Übernehmen.");
        Canvas.InvalidateVisual();
    }

    private void UpdateProperties()
    {
        int idx = Canvas.SelectedIndex;
        bool has = idx >= 0 && idx < _layout.Monitors.Count;
        PropertiesPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has) return;
        var m = _layout.Monitors[idx];
        _suppressEvents = true;
        if (!XBox.IsKeyboardFocused) XBox.Text = m.X.ToString(CultureInfo.CurrentCulture);
        if (!YBox.IsKeyboardFocused) YBox.Text = m.Y.ToString(CultureInfo.CurrentCulture);
        if (!WBox.IsKeyboardFocused) WBox.Text = m.Width.ToString(CultureInfo.CurrentCulture);
        if (!HBox.IsKeyboardFocused) HBox.Text = m.Height.ToString(CultureInfo.CurrentCulture);
        _suppressEvents = false;
    }

    public void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : "MutedBrush");
    }

    private static int Even(double v) => ((int)Math.Round(v)) & ~1;

    /// <summary>Automated smoke test: applies a preset, selects monitor 2 and renders the window to a PNG.</summary>
    internal void RunRenderTest(string pngPath, UpdateController updates, bool documentation = false)
    {
        if (documentation)
        {
            // Neutral example for README screenshots: no real screen content, no real monitor names.
            var tv = new DisplayInfo
            {
                GdiName = @"\\.\DISPLAY1", FriendlyName = "4K TV", DevicePath = "example",
                Width = 3840, Height = 2160, NativeWidth = 3840, NativeHeight = 2160, RefreshHz = 60, IsPrimary = true,
            };
            Picker.Displays = new[] { tv };
            _suppressEvents = true;
            Picker.SelectedDisplay = tv;
            _suppressEvents = false;
            _layout = new LayoutDefinition { Name = "Wohnzimmer-TV" };
            ApplyTargetDisplay(tv, capture: false);
            Canvas.PreviewImage = null;
        }
        if (_layout.Target.Width <= 0) throw new InvalidOperationException("No display selected.");
        _layout.Monitors = LayoutPresets.All[4].Build(_layout.Target.Width, _layout.Target.Height);
        _layout.Name = documentation ? "Wohnzimmer-TV" : "Render-Test";
        Canvas.SelectedIndex = 1;
        UpdateAll();
        UpdateLayout();
        SaveContentAsPng(pngPath);
        if (documentation) return;
        SideScroll.ScrollToEnd(); // settings and updates
        UpdateLayout();
        SaveContentAsPng(Path.ChangeExtension(pngPath, null) + "-settings.png");

        var sample = new UpdateWindow(updates) { Left = -20000, Top = -20000 };
        sample.TitleText.Text = "ScreenSplitter 9.9.9 ist da";
        sample.DetailText.Text = "Du hast Version 1.0.0. Beim Aktualisieren sind die geteilten Monitore kurz aus und kommen danach von selbst zurück.";
        sample.UpdateButton.Content = "Jetzt aktualisieren";
        sample.Show();
        sample.UpdateLayout();
        SavePng(sample, sample, Path.ChangeExtension(pngPath, null) + "-update.png");
        sample.Close();
    }

    private void SaveContentAsPng(string pngPath) => SavePng(this, (FrameworkElement)Content, pngPath);

    private static void SavePng(Window window, FrameworkElement root, string pngPath)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(pngPath);
        encoder.Save(fs);
        Log.Info($"Render test written to {pngPath}");
    }
}
