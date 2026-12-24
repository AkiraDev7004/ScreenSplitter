// ============================================================================
//  ScreenSplitter for macOS and Linux - "a new version is available" with a button
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.Desktop.Views;

/// <summary>Only says that there is an update. Nothing is loaded before the click on the button.</summary>
public sealed class UpdateWindow : Window
{
    private readonly Updater _updater;
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { Maximum = 100, IsVisible = false };

    public Button Later { get; } = new() { Content = UpdateTexts.Later };
    public Button Start { get; } = new() { Classes = { "accent" } };

    public UpdateWindow(Updater updater, Func<Task> start)
    {
        _updater = updater;
        Title = "ScreenSplitter Update";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowActivated = false; // never takes the focus from a game
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Later.Click += (_, _) => Close();
        Start.Click += async (_, _) => await start();
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children =
            {
                _title, _details, _progress,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { Later, Start } },
            },
        };
        Refresh(null);
    }

    /// <param name="message">Shown instead of the normal text, for example after an error.</param>
    public void Refresh(string? message)
    {
        bool busy = _updater.State == UpdateState.Downloading;
        _title.Text = UpdateTexts.Title(_updater);
        _details.Text = message ?? UpdateTexts.Details(_updater);
        _progress.IsVisible = busy;
        _progress.Value = _updater.Percent;
        Start.Content = UpdateTexts.Action(_updater);
        Start.IsEnabled = Later.IsEnabled = !busy;
    }
}
