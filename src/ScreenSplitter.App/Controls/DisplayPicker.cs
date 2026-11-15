// ============================================================================
//  ScreenSplitter - miniature view of all physical displays (click to select)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScreenSplitter.Core.Displays;

namespace ScreenSplitter.App.Controls;

public sealed class DisplayPicker : FrameworkElement
{
    public static readonly DependencyProperty DisplaysProperty = DependencyProperty.Register(
        nameof(Displays), typeof(IReadOnlyList<DisplayInfo>), typeof(DisplayPicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedDisplayProperty = DependencyProperty.Register(
        nameof(SelectedDisplay), typeof(DisplayInfo), typeof(DisplayPicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((DisplayPicker)d).SelectionChanged?.Invoke(d, EventArgs.Empty)));

    public IReadOnlyList<DisplayInfo>? Displays { get => (IReadOnlyList<DisplayInfo>?)GetValue(DisplaysProperty); set => SetValue(DisplaysProperty, value); }
    public DisplayInfo? SelectedDisplay { get => (DisplayInfo?)GetValue(SelectedDisplayProperty); set => SetValue(SelectedDisplayProperty, value); }

    public event EventHandler? SelectionChanged;

    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private int _hover = -1;

    public DisplayPicker()
    {
        Cursor = Cursors.Hand;
        ToolTipService.SetInitialShowDelay(this, 200);
    }

    private List<(DisplayInfo Display, Rect Rect)> LayoutRects()
    {
        var list = new List<(DisplayInfo, Rect)>();
        var displays = Displays;
        if (displays == null || displays.Count == 0) return list;

        int minX = displays.Min(d => d.X), minY = displays.Min(d => d.Y);
        int maxX = displays.Max(d => d.X + d.Width), maxY = displays.Max(d => d.Y + d.Height);
        const double pad = 8;
        double scale = Math.Min((ActualWidth - 2 * pad) / Math.Max(1, maxX - minX), (ActualHeight - 2 * pad) / Math.Max(1, maxY - minY));
        double ox = (ActualWidth - (maxX - minX) * scale) / 2, oy = (ActualHeight - (maxY - minY) * scale) / 2;
        foreach (var d in displays)
        {
            var r = new Rect(ox + (d.X - minX) * scale, oy + (d.Y - minY) * scale, d.Width * scale, d.Height * scale);
            r.Inflate(-2, -2);
            list.Add((d, r));
        }
        return list;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var rects = LayoutRects();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < rects.Count; i++)
        {
            var (d, r) = rects[i];
            bool selected = SelectedDisplay != null && SelectedDisplay.DevicePath == d.DevicePath && SelectedDisplay.GdiName == d.GdiName;
            bool virtualMonitor = d.IsScreenSplitterMonitor;
            var fill = selected ? Color.FromRgb(0x25, 0x63, 0xEB) : i == _hover ? Color.FromRgb(0x33, 0x41, 0x55) : Color.FromRgb(0x1E, 0x29, 0x3B);
            if (virtualMonitor) fill = Color.FromRgb(0x2A, 0x2A, 0x2A);
            var pen = new Pen(new SolidColorBrush(selected ? Color.FromRgb(0x93, 0xC5, 0xFD) : Color.FromRgb(0x47, 0x55, 0x69)), selected ? 2 : 1);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), pen, r, 3, 3);

            string num = d.GdiName.Replace(@"\\.\DISPLAY", "", StringComparison.OrdinalIgnoreCase);
            var ft = new FormattedText(num, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face,
                Math.Clamp(Math.Min(r.Width, r.Height) * 0.4, 9, 22), virtualMonitor ? Brushes.Gray : Brushes.White, dpi);
            dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2, r.Top + (r.Height - ft.Height) / 2));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var rects = LayoutRects();
        int hover = rects.FindIndex(x => x.Rect.Contains(p));
        if (hover != _hover)
        {
            _hover = hover;
            ToolTip = hover >= 0 ? rects[hover].Display.DisplayLabel + (rects[hover].Display.IsScreenSplitterMonitor ? " (virtuell)" : "") : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        var hit = LayoutRects().FirstOrDefault(x => x.Rect.Contains(p));
        if (hit.Display != null && !hit.Display.IsScreenSplitterMonitor) SelectedDisplay = hit.Display;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }
}
