// ============================================================================
//  ScreenSplitter - "keep these display settings?" dialog with countdown
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Windows;
using System.Windows.Threading;

namespace ScreenSplitter.App;

public partial class ConfirmWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _secondsLeft;

    /// <summary>True if the user confirmed; false on timeout, revert or close.</summary>
    public bool Confirmed { get; private set; }

    public ConfirmWindow(int seconds)
    {
        InitializeComponent();
        _secondsLeft = seconds;
        UpdateText();
        _timer.Tick += (_, _) =>
        {
            _secondsLeft--;
            UpdateText();
            if (_secondsLeft <= 0)
            {
                _timer.Stop();
                Close();
            }
        };
        Loaded += (_, _) =>
        {
            _timer.Start();
            Activate();
            KeepButton.Focus();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void UpdateText() =>
        CountdownText.Text = $"Ohne Bestätigung wird in {_secondsLeft} Sekunden automatisch der vorherige Zustand wiederhergestellt.";

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void Revert_Click(object sender, RoutedEventArgs e) => Close();
}
