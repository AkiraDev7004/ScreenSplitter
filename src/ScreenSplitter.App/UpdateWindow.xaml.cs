// ============================================================================
//  ScreenSplitter - "a new version is available" with a button to update
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Windows;
using ScreenSplitter.App.Services;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.App;

/// <summary>Appears in the lower right corner and never takes the focus.</summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateController _updates;

    public UpdateWindow(UpdateController updates)
    {
        InitializeComponent();
        _updates = updates;
        LaterButton.Content = UpdateTexts.Later;
        SizeChanged += (_, _) => PlaceInCorner();
        Loaded += (_, _) => PlaceInCorner();
        Refresh();
    }

    public void Refresh()
    {
        var u = _updates.Updater;
        bool busy = _updates.Busy;
        TitleText.Text = UpdateTexts.Title(u);
        DetailText.Text = _updates.Message ?? UpdateTexts.Details(u);
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = busy && u.State != UpdateState.Downloading;
        Progress.Value = u.Percent;
        UpdateButton.Content = UpdateTexts.Action(u);
        UpdateButton.IsEnabled = !busy;
        LaterButton.IsEnabled = !busy;
    }

    private void PlaceInCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await _updates.StartAsync();

    private void Later_Click(object sender, RoutedEventArgs e) => Close();
}
