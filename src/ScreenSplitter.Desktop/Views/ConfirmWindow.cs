// ============================================================================
//  ScreenSplitter - "keep this layout?" with automatic revert
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ScreenSplitter.Desktop.Views;

public sealed class ConfirmWindow : Window
{
    private bool _keep;

    private ConfirmWindow(int seconds)
    {
        Title = "ScreenSplitter";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var countdown = new TextBlock { Foreground = Brush.Parse("#F59E0B"), TextWrapping = TextWrapping.Wrap };
        void Update() => countdown.Text = $"Ohne Bestätigung wird in {seconds} Sekunden der vorherige Zustand wiederhergestellt.";
        Update();

        var revert = new Button { Content = "Zurücksetzen" };
        revert.Click += (_, _) => Close();
        var keep = new Button { Content = "Änderungen behalten", Classes = { "accent" }, IsDefault = true };
        keep.Click += (_, _) => { _keep = true; Close(); };

        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Layout behalten?", FontSize = 18, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Der Bildschirm ist jetzt geteilt. Wenn alles richtig aussieht, bestätige die Änderung.", TextWrapping = TextWrapping.Wrap },
                countdown,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { revert, keep } },
            },
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { seconds--; Update(); if (seconds <= 0) Close(); };
        Opened += (_, _) => { timer.Start(); keep.Focus(); };
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>True if the user confirmed in time.</summary>
    public static Task<bool> AskAsync(int seconds)
    {
        var window = new ConfirmWindow(seconds);
        var result = new TaskCompletionSource<bool>();
        window.Closed += (_, _) => result.TrySetResult(window._keep);
        window.Show();
        window.Activate();
        return result.Task;
    }
}
