// ============================================================================
//  ScreenSplitter - drawing surface of the layout editor (macOS/Linux)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Only converts coordinates and paints; all editing rules live in
//  ScreenSplitter.Core/Layouts/LayoutEditor.cs (unit tested).
// ============================================================================
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Desktop.Views;

public sealed class LayoutCanvas : Control
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xEC, 0x48, 0x99),
        Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x06, 0xB6, 0xD4), Color.FromRgb(0xEF, 0x44, 0x44), Color.FromRgb(0x84, 0xCC, 0x16),
    };
    public static Color ColorFor(int index) => Palette[index % Palette.Length];

    private static readonly IBrush Surface = new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A)).ToImmutable();
    private static readonly IBrush Screen = new SolidColorBrush(Color.FromRgb(0x1C, 0x22, 0x2E)).ToImmutable();
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)).ToImmutable();
    private static readonly IBrush Badge = new SolidColorBrush(Color.FromArgb(0xD0, 0x0F, 0x17, 0x2A)).ToImmutable();
    private const double GrabDistance = 9; // device independent pixels

    private readonly LayoutEditor _editor;

    public LayoutCanvas(LayoutEditor editor)
    {
        _editor = editor;
        Focusable = true;
        ClipToBounds = true;
        MinWidth = 300;
        editor.Changed += InvalidateVisual;
        editor.SelectionChanged += InvalidateVisual;
    }

    // ==================================================================== geometry
    private (double Scale, double X, double Y) View()
    {
        const double pad = 28;
        var t = _editor.Layout.Target;
        double w = Math.Max(1, t.Width), h = Math.Max(1, t.Height);
        double s = Math.Min(Math.Max(1, Bounds.Width - 2 * pad) / w, Math.Max(1, Bounds.Height - 2 * pad) / h);
        return (s, (Bounds.Width - w * s) / 2, (Bounds.Height - h * s) / 2);
    }

    private Point ToPixels(Point p)
    {
        var (s, x, y) = View();
        return new Point((p.X - x) / s, (p.Y - y) / s);
    }

    private double Tolerance => GrabDistance / View().Scale;

    private static bool UseGrid(KeyModifiers m) => !m.HasFlag(KeyModifiers.Alt);

    // ===================================================================== pointer
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = ToPixels(e.GetPosition(this));
        if (e.ClickCount == 2 && _editor.HitMonitor(p.X, p.Y) is >= 0 and var hit)
        {
            _editor.CancelDrag();
            _editor.SetPrimary(hit);
        }
        else
        {
            _editor.PointerDown(p.X, p.Y, Tolerance, UseGrid(e.KeyModifiers));
            e.Pointer.Capture(this);
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = ToPixels(e.GetPosition(this));
        if (_editor.Drag == DragKind.None)
        {
            Cursor = new Cursor(_editor.HitEdge(p.X, p.Y, Tolerance) switch
            {
                DragEdge.Left or DragEdge.Right => StandardCursorType.SizeWestEast,
                DragEdge.Top or DragEdge.Bottom => StandardCursorType.SizeNorthSouth,
                DragEdge.Left | DragEdge.Top => StandardCursorType.TopLeftCorner,
                DragEdge.Right | DragEdge.Bottom => StandardCursorType.BottomRightCorner,
                DragEdge.Right | DragEdge.Top => StandardCursorType.TopRightCorner,
                DragEdge.Left | DragEdge.Bottom => StandardCursorType.BottomLeftCorner,
                _ => _editor.HitMonitor(p.X, p.Y) >= 0 ? StandardCursorType.SizeAll : StandardCursorType.Cross,
            });
            return;
        }
        _editor.PointerMove(p.X, p.Y, Tolerance, UseGrid(e.KeyModifiers));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_editor.Drag == DragKind.None) return;
        // Finish first: releasing the capture raises PointerCaptureLost, which cancels a running drag.
        _editor.PointerUp();
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _editor.CancelDrag();
        InvalidateVisual();
    }

    // ==================================================================== keyboard
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _editor.GridSize > 0 ? _editor.GridSize : 1;
        bool resize = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.Delete or Key.Back: _editor.DeleteSelected(); break;
            case Key.Escape: _editor.CancelDrag(); _editor.SelectedIndex = -1; break;
            case Key.Left: _editor.Nudge(-step, 0, resize); break;
            case Key.Right: _editor.Nudge(step, 0, resize); break;
            case Key.Up: _editor.Nudge(0, -step, resize); break;
            case Key.Down: _editor.Nudge(0, step, resize); break;
            default: return;
        }
        e.Handled = true;
        InvalidateVisual();
    }

    // =================================================================== rendering
    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Surface, new Rect(Bounds.Size));
        var layout = _editor.Layout;
        if (layout.Target.Width <= 0) { Centered(dc, "Kein Bildschirm gefunden", new Rect(Bounds.Size), 16, Muted); return; }

        var (s, ox, oy) = View();
        Rect R(VirtualMonitor m) => new(ox + m.X * s, oy + m.Y * s, m.Width * s, m.Height * s);
        var screen = new Rect(ox, oy, layout.Target.Width * s, layout.Target.Height * s);
        dc.FillRectangle(Screen, screen);

        if (_editor.GridSize > 0 && _editor.GridSize * s >= 6)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
            for (int x = _editor.GridSize; x < layout.Target.Width; x += _editor.GridSize) dc.DrawLine(pen, new Point(ox + x * s, screen.Top), new Point(ox + x * s, screen.Bottom));
            for (int y = _editor.GridSize; y < layout.Target.Height; y += _editor.GridSize) dc.DrawLine(pen, new Point(screen.Left, oy + y * s), new Point(screen.Right, oy + y * s));
        }
        dc.DrawRectangle(new Pen(Muted, 1.5), screen);
        var label = Text($"{layout.Target.FriendlyName}  {layout.Target.Width} × {layout.Target.Height}", 12, Muted);
        dc.DrawText(label, new Point(screen.Left, screen.Top - label.Height - 4));

        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            var m = layout.Monitors[i];
            var r = R(m);
            var c = ColorFor(i);
            bool selected = i == _editor.SelectedIndex;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(selected ? 0x80 : 0x60), c.R, c.G, c.B)), new Pen(new SolidColorBrush(c), selected ? 3 : 2), r);
            if (layout.Monitors.Where((_, j) => j != i).Any(o => o.IntersectsWith(m)))
                dc.DrawRectangle(new Pen(Brushes.Red, 3, DashStyle.Dash), r);

            double size = Math.Clamp(Math.Min(r.Width, r.Height) * 0.35, 12, 96);
            var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), size, Brushes.White, FontWeight.SemiBold);
            var details = Text($"{m.Width} × {m.Height}", Math.Clamp(size * 0.28, 10, 18), Brushes.White);
            bool showDetails = r.Height > number.Height + details.Height + 8 && r.Width > details.Width + 8;
            double top = r.Center.Y - (number.Height + (showDetails ? details.Height : 0)) / 2;
            dc.DrawText(number, new Point(r.Center.X - number.Width / 2, top));
            if (showDetails) dc.DrawText(details, new Point(r.Center.X - details.Width / 2, top + number.Height));

            if (m.IsPrimary)
            {
                var full = Text("★ Hauptbildschirm", 11, Brushes.White);
                var t = full.Width + 24 < r.Width ? full : Text("★", 11, Brushes.White);
                dc.DrawRectangle(Badge, null, new Rect(r.Left + 6, r.Top + 6, t.Width + 12, t.Height + 4), 4, 4);
                dc.DrawText(t, new Point(r.Left + 12, r.Top + 8));
            }
            if (selected)
                foreach (double fx in new[] { 0, 0.5, 1 })
                    foreach (double fy in new[] { 0, 0.5, 1 })
                        if (fx != 0.5 || fy != 0.5)
                            dc.DrawRectangle(Brushes.White, new Pen(Surface, 1.5), new Rect(r.Left + r.Width * fx - 4.5, r.Top + r.Height * fy - 4.5, 9, 9));
        }

        if (_editor.DrawRect is { Width: > 0, Height: > 0 } d)
        {
            var c = ColorFor(layout.Monitors.Count);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B)), new Pen(new SolidColorBrush(c), 2, DashStyle.Dash), R(d));
            Centered(dc, $"{d.Width} × {d.Height}", R(d), 13, Brushes.White);
        }
    }

    private static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private static void Centered(DrawingContext dc, string text, Rect r, double size, IBrush brush)
    {
        var t = Text(text, size, brush);
        dc.DrawText(t, new Point(r.Center.X - t.Width / 2, r.Center.Y - t.Height / 2));
    }
}
