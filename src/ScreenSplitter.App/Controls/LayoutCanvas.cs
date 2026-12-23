// ============================================================================
//  ScreenSplitter - interactive layout editor surface
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Shows a preview of the physical display and lets the user
//    * draw new virtual monitors (drag on empty area)
//    * move them (drag inside) and resize them (8 handles)
//    * snap to a pixel grid and magnetically to edges of other monitors
//  All coordinates of the model are physical pixels of the target display.
// ============================================================================
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.App.Controls;

public sealed class LayoutCanvas : FrameworkElement
{
    // ------------------------------------------------------------------ colors
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0xF5, 0x9E, 0x0B),
        Color.FromRgb(0xEC, 0x48, 0x99), Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x06, 0xB6, 0xD4),
        Color.FromRgb(0xEF, 0x44, 0x44), Color.FromRgb(0x84, 0xCC, 0x16),
    };

    public static Color ColorFor(int index) => Palette[index % Palette.Length];

    private static readonly Brush SurfaceBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A)));
    private static readonly Pen ScreenPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)), 1.5));
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Pen ErrorPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x3B)), 3) { DashStyle = DashStyles.Dash });
    private static readonly Brush HandleBrush = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Pen HandlePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)), 1.5));
    private static readonly Brush ShadeBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x70, 0x00, 0x00, 0x00)));
    private static readonly Typeface UiFont = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface UiFontRegular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    // ------------------------------------------------------------ dependency properties
    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout), typeof(LayoutDefinition), typeof(LayoutCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PreviewImageProperty = DependencyProperty.Register(
        nameof(PreviewImage), typeof(ImageSource), typeof(LayoutCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridSizeProperty = DependencyProperty.Register(
        nameof(GridSize), typeof(int), typeof(LayoutCanvas),
        new FrameworkPropertyMetadata(40, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowGridProperty = DependencyProperty.Register(
        nameof(ShowGrid), typeof(bool), typeof(LayoutCanvas),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(LayoutCanvas),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((LayoutCanvas)d).SelectionChanged?.Invoke(d, EventArgs.Empty)));

    public LayoutDefinition? Layout { get => (LayoutDefinition?)GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }
    public ImageSource? PreviewImage { get => (ImageSource?)GetValue(PreviewImageProperty); set => SetValue(PreviewImageProperty, value); }
    public int GridSize { get => (int)GetValue(GridSizeProperty); set => SetValue(GridSizeProperty, value); }
    public bool ShowGrid { get => (bool)GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

    /// <summary>Raised after every model change made through the canvas (drag finished, delete, ...).</summary>
    public event EventHandler? LayoutChanged;
    /// <summary>Raised continuously while dragging (for live property display).</summary>
    public event EventHandler? LayoutChanging;
    public event EventHandler? SelectionChanged;
    /// <summary>Status/hint messages for the status bar.</summary>
    public event EventHandler<string>? Hint;

    // ------------------------------------------------------------------ drag state
    private enum DragMode { None, Draw, Move, Resize }

    [Flags]
    private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

    private DragMode _mode;
    private Edge _resizeEdges;
    private Point _dragStartPx;        // in target pixels
    private VirtualMonitor? _dragOriginal;
    private VirtualMonitor? _drawRect;
    private bool _completingDrag;
    private const double HandleSize = 9;
    private const double SnapDistanceScreen = 10; // device independent pixels

    public LayoutCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        ContextMenu = BuildContextMenu();
    }

    // =================================================================== geometry
    private int TargetWidth => Math.Max(1, Layout?.Target.Width ?? 1);
    private int TargetHeight => Math.Max(1, Layout?.Target.Height ?? 1);

    private (double Scale, double OffsetX, double OffsetY) Transform()
    {
        const double pad = 24;
        double w = Math.Max(1, ActualWidth - 2 * pad), h = Math.Max(1, ActualHeight - 2 * pad);
        double scale = Math.Min(w / TargetWidth, h / TargetHeight);
        double ox = (ActualWidth - TargetWidth * scale) / 2;
        double oy = (ActualHeight - TargetHeight * scale) / 2;
        return (scale, ox, oy);
    }

    private Rect ToScreen(VirtualMonitor m)
    {
        var (s, ox, oy) = Transform();
        return new Rect(ox + m.X * s, oy + m.Y * s, m.Width * s, m.Height * s);
    }

    private Point ToPixels(Point screen)
    {
        var (s, ox, oy) = Transform();
        return new Point((screen.X - ox) / s, (screen.Y - oy) / s);
    }

    // ================================================================== rendering
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(SurfaceBrush, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var layout = Layout;
        if (layout == null || layout.Target.Width <= 0)
        {
            DrawCenteredText(dc, "Bitte links einen Bildschirm auswählen", new Rect(0, 0, ActualWidth, ActualHeight), 16, Brushes.Gray);
            return;
        }

        var (scale, ox, oy) = Transform();
        var screenRect = new Rect(ox, oy, TargetWidth * scale, TargetHeight * scale);

        // Preview of the real screen, dimmed so the monitors stand out.
        if (PreviewImage != null)
        {
            dc.DrawImage(PreviewImage, screenRect);
            dc.DrawRectangle(ShadeBrush, null, screenRect);
        }
        else
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x22, 0x2E)), null, screenRect);
        }

        // Grid
        if (ShowGrid && GridSize > 0 && GridSize * scale >= 6)
        {
            dc.PushClip(new RectangleGeometry(screenRect));
            for (int x = GridSize; x < TargetWidth; x += GridSize)
            {
                double sx = Math.Round(ox + x * scale) + 0.5;
                dc.DrawLine(GridPen, new Point(sx, screenRect.Top), new Point(sx, screenRect.Bottom));
            }
            for (int y = GridSize; y < TargetHeight; y += GridSize)
            {
                double sy = Math.Round(oy + y * scale) + 0.5;
                dc.DrawLine(GridPen, new Point(screenRect.Left, sy), new Point(screenRect.Right, sy));
            }
            dc.Pop();
        }

        dc.DrawRectangle(null, ScreenPen, screenRect);

        // Monitors
        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            DrawMonitor(dc, layout, i, i == SelectedIndex);
        }

        if (_mode == DragMode.Draw && _drawRect != null && _drawRect.Width > 0 && _drawRect.Height > 0)
        {
            var r = ToScreen(_drawRect);
            var c = ColorFor(layout.Monitors.Count);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B)),
                             new Pen(new SolidColorBrush(c), 2) { DashStyle = DashStyles.Dash }, r);
            DrawCenteredText(dc, $"{_drawRect.Width} × {_drawRect.Height}", r, 13, Brushes.White);
        }

        // Physical resolution label
        var label = $"{layout.Target.FriendlyName}  {layout.Target.Width} × {layout.Target.Height}".Trim();
        var ft = MakeText(label, 12, new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)), UiFontRegular);
        dc.DrawText(ft, new Point(screenRect.Left, Math.Max(2, screenRect.Top - ft.Height - 4)));
    }

    private void DrawMonitor(DrawingContext dc, LayoutDefinition layout, int index, bool selected)
    {
        var m = layout.Monitors[index];
        var r = ToScreen(m);
        var c = ColorFor(index);

        bool overlaps = layout.Monitors.Where((o, j) => j != index).Any(o => o.IntersectsWith(m));
        var fill = new SolidColorBrush(Color.FromArgb(selected ? (byte)0x80 : (byte)0x60, c.R, c.G, c.B));
        var pen = new Pen(new SolidColorBrush(c), selected ? 3 : 2);
        dc.DrawRectangle(fill, pen, r);
        if (overlaps) dc.DrawRectangle(null, ErrorPen, r);

        // Number
        double numberSize = Math.Clamp(Math.Min(r.Width, r.Height) * 0.35, 12, 96);
        var number = MakeText((index + 1).ToString(CultureInfo.InvariantCulture), numberSize, Brushes.White, UiFont);
        var center = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        double totalHeight = number.Height;

        var details = MakeText($"{m.Width} × {m.Height}", Math.Clamp(numberSize * 0.28, 10, 18), Brushes.White, UiFontRegular);
        bool showDetails = r.Height > number.Height + details.Height + 8 && r.Width > details.Width + 8;
        if (showDetails) totalHeight += details.Height;

        double top = center.Y - totalHeight / 2;
        if (r.Width > number.Width && r.Height > number.Height)
            dc.DrawText(number, new Point(center.X - number.Width / 2, top));
        if (showDetails)
            dc.DrawText(details, new Point(center.X - details.Width / 2, top + number.Height));

        // Primary badge
        if (m.IsPrimary)
        {
            var badge = MakeText("★ Hauptbildschirm", 11, Brushes.White, UiFont);
            var badgeRect = new Rect(r.Left + 6, r.Top + 6, badge.Width + 12, badge.Height + 4);
            if (badgeRect.Right < r.Right - 2 && badgeRect.Bottom < r.Bottom - 2)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0F, 0x17, 0x2A)), null, badgeRect, 4, 4);
                dc.DrawText(badge, new Point(badgeRect.Left + 6, badgeRect.Top + 2));
            }
            else
            {
                var star = MakeText("★", 14, Brushes.Gold, UiFont);
                dc.DrawText(star, new Point(r.Left + 4, r.Top + 2));
            }
        }

        if (selected)
        {
            foreach (var h in HandleRects(r).Values)
                dc.DrawRectangle(HandleBrush, HandlePen, h);
        }
    }

    private FormattedText MakeText(string text, double size, Brush brush, Typeface face) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void DrawCenteredText(DrawingContext dc, string text, Rect r, double size, Brush brush)
    {
        var ft = MakeText(text, size, brush, UiFontRegular);
        dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2, r.Top + (r.Height - ft.Height) / 2));
    }

    private static Dictionary<Edge, Rect> HandleRects(Rect r)
    {
        double h = HandleSize, hh = h / 2;
        double cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
        return new Dictionary<Edge, Rect>
        {
            [Edge.Left | Edge.Top] = new(r.Left - hh, r.Top - hh, h, h),
            [Edge.Top] = new(cx - hh, r.Top - hh, h, h),
            [Edge.Right | Edge.Top] = new(r.Right - hh, r.Top - hh, h, h),
            [Edge.Right] = new(r.Right - hh, cy - hh, h, h),
            [Edge.Right | Edge.Bottom] = new(r.Right - hh, r.Bottom - hh, h, h),
            [Edge.Bottom] = new(cx - hh, r.Bottom - hh, h, h),
            [Edge.Left | Edge.Bottom] = new(r.Left - hh, r.Bottom - hh, h, h),
            [Edge.Left] = new(r.Left - hh, cy - hh, h, h),
        };
    }

    // ================================================================ hit testing
    private Edge HitHandle(Point p)
    {
        var layout = Layout;
        if (layout == null || SelectedIndex < 0 || SelectedIndex >= layout.Monitors.Count) return Edge.None;
        var r = ToScreen(layout.Monitors[SelectedIndex]);
        // Free screen space next to the monitor belongs to the next drawing: starting a
        // new rectangle right beside the selected one must not resize that one instead.
        var px = ToPixels(p);
        if (!r.Contains(p) && px.X >= 0 && px.Y >= 0 && px.X < TargetWidth && px.Y < TargetHeight) return Edge.None;
        foreach (var (edge, rect) in HandleRects(r))
        {
            var hit = rect;
            hit.Inflate(4, 4);
            if (hit.Contains(p)) return edge;
        }
        // Edges of the selected rectangle are also grabbable.
        const double t = 5;
        Edge e = Edge.None;
        if (p.Y > r.Top - t && p.Y < r.Bottom + t)
        {
            if (Math.Abs(p.X - r.Left) <= t) e |= Edge.Left;
            else if (Math.Abs(p.X - r.Right) <= t) e |= Edge.Right;
        }
        if (p.X > r.Left - t && p.X < r.Right + t)
        {
            if (Math.Abs(p.Y - r.Top) <= t) e |= Edge.Top;
            else if (Math.Abs(p.Y - r.Bottom) <= t) e |= Edge.Bottom;
        }
        return e;
    }

    private int HitMonitor(Point p)
    {
        var layout = Layout;
        if (layout == null) return -1;
        // Selected first, then topmost (last drawn).
        if (SelectedIndex >= 0 && SelectedIndex < layout.Monitors.Count && ToScreen(layout.Monitors[SelectedIndex]).Contains(p))
            return SelectedIndex;
        for (int i = layout.Monitors.Count - 1; i >= 0; i--)
            if (ToScreen(layout.Monitors[i]).Contains(p)) return i;
        return -1;
    }

    private static Cursor CursorFor(Edge e) => e switch
    {
        Edge.Left or Edge.Right => Cursors.SizeWE,
        Edge.Top or Edge.Bottom => Cursors.SizeNS,
        Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => Cursors.SizeNWSE,
        Edge.Right | Edge.Top or Edge.Left | Edge.Bottom => Cursors.SizeNESW,
        _ => Cursors.Arrow,
    };

    // =================================================================== snapping
    /// <summary>Snaps a coordinate: edges of other monitors/screen first, then grid.</summary>
    private int SnapValue(double v, bool horizontal, int excludeIndex)
    {
        var layout = Layout!;
        var (scale, _, _) = Transform();
        double threshold = SnapDistanceScreen / scale;

        double best = double.NaN, bestDist = threshold;
        void Consider(double candidate)
        {
            double d = Math.Abs(candidate - v);
            if (d <= bestDist) { bestDist = d; best = candidate; }
        }

        Consider(0);
        Consider(horizontal ? layout.Target.Width : layout.Target.Height);
        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            if (i == excludeIndex) continue;
            var m = layout.Monitors[i];
            if (horizontal) { Consider(m.X); Consider(m.Right); }
            else { Consider(m.Y); Consider(m.Bottom); }
        }
        if (!double.IsNaN(best)) return (int)best;

        bool gridActive = GridSize > 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (gridActive) return (int)(Math.Round(v / GridSize) * GridSize);
        return (int)Math.Round(v);
    }

    // ===================================================================== mouse
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var layout = Layout;
        if (layout == null || layout.Target.Width <= 0) return;

        var p = e.GetPosition(this);
        var px = ToPixels(p);

        if (e.ClickCount == 2)
        {
            int hit = HitMonitor(p);
            if (hit >= 0) SetPrimary(hit);
            return;
        }

        var edge = HitHandle(p);
        if (edge != Edge.None)
        {
            _mode = DragMode.Resize;
            _resizeEdges = edge;
        }
        else
        {
            int hit = HitMonitor(p);
            if (hit >= 0)
            {
                SelectedIndex = hit;
                _mode = DragMode.Move;
            }
            else
            {
                if (px.X < 0 || px.Y < 0 || px.X > TargetWidth || px.Y > TargetHeight) return;
                if (layout.Monitors.Count >= LayoutValidator.MaxMonitors)
                {
                    Hint?.Invoke(this, $"Maximal {LayoutValidator.MaxMonitors} Monitore möglich.");
                    return;
                }
                SelectedIndex = -1;
                _mode = DragMode.Draw;
                int sx = Math.Clamp(SnapValue(px.X, true, -1), 0, TargetWidth);
                int sy = Math.Clamp(SnapValue(px.Y, false, -1), 0, TargetHeight);
                _dragStartPx = new Point(sx, sy);
                _drawRect = new VirtualMonitor { X = sx, Y = sy };
            }
        }

        if (_mode is DragMode.Move or DragMode.Resize)
        {
            _dragStartPx = px;
            _dragOriginal = layout.Monitors[SelectedIndex].Clone();
        }
        CaptureMouse();
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var layout = Layout;
        if (layout == null) return;
        var p = e.GetPosition(this);
        var px = ToPixels(p);

        switch (_mode)
        {
            case DragMode.None:
                var edge = HitHandle(p);
                Cursor = edge != Edge.None ? CursorFor(edge) : HitMonitor(p) >= 0 ? Cursors.SizeAll : Cursors.Cross;
                return;

            case DragMode.Draw when _drawRect != null:
            {
                int x = Math.Clamp(SnapValue(px.X, true, -1), 0, TargetWidth);
                int y = Math.Clamp(SnapValue(px.Y, false, -1), 0, TargetHeight);
                int x0 = (int)_dragStartPx.X, y0 = (int)_dragStartPx.Y;
                _drawRect.X = Math.Min(x0, x);
                _drawRect.Y = Math.Min(y0, y);
                _drawRect.Width = Math.Abs(x - x0);
                _drawRect.Height = Math.Abs(y - y0);
                break;
            }

            case DragMode.Move when _dragOriginal != null:
            {
                var m = layout.Monitors[SelectedIndex];
                double nx = _dragOriginal.X + (px.X - _dragStartPx.X);
                double ny = _dragOriginal.Y + (px.Y - _dragStartPx.Y);
                // Snap whichever edge (left or right / top or bottom) is closer to a target.
                int snappedLeft = SnapValue(nx, true, SelectedIndex);
                int snappedRight = SnapValue(nx + m.Width, true, SelectedIndex) - m.Width;
                int snappedTop = SnapValue(ny, false, SelectedIndex);
                int snappedBottom = SnapValue(ny + m.Height, false, SelectedIndex) - m.Height;
                m.X = Math.Abs(snappedRight - nx) < Math.Abs(snappedLeft - nx) ? snappedRight : snappedLeft;
                m.Y = Math.Abs(snappedBottom - ny) < Math.Abs(snappedTop - ny) ? snappedBottom : snappedTop;
                m.X = Math.Clamp(m.X, 0, TargetWidth - m.Width);
                m.Y = Math.Clamp(m.Y, 0, TargetHeight - m.Height);
                LayoutChanging?.Invoke(this, EventArgs.Empty);
                break;
            }

            case DragMode.Resize when _dragOriginal != null:
            {
                var m = layout.Monitors[SelectedIndex];
                var o = _dragOriginal;
                int left = o.X, top = o.Y, right = o.Right, bottom = o.Bottom;
                double dx = px.X - _dragStartPx.X, dy = px.Y - _dragStartPx.Y;
                const int min = LayoutValidator.MinDimension;
                if (_resizeEdges.HasFlag(Edge.Left)) left = Math.Clamp(SnapValue(o.X + dx, true, SelectedIndex), 0, right - min);
                if (_resizeEdges.HasFlag(Edge.Right)) right = Math.Clamp(SnapValue(o.Right + dx, true, SelectedIndex), left + min, TargetWidth);
                if (_resizeEdges.HasFlag(Edge.Top)) top = Math.Clamp(SnapValue(o.Y + dy, false, SelectedIndex), 0, bottom - min);
                if (_resizeEdges.HasFlag(Edge.Bottom)) bottom = Math.Clamp(SnapValue(o.Bottom + dy, false, SelectedIndex), top + min, TargetHeight);
                m.X = left; m.Y = top; m.Width = right - left; m.Height = bottom - top;
                LayoutChanging?.Invoke(this, EventArgs.Empty);
                break;
            }
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mode == DragMode.None) return;

        // Take the drag state BEFORE releasing the capture: ReleaseMouseCapture()
        // raises LostMouseCapture synchronously, which treats the drag as aborted.
        var layout = Layout;
        var mode = _mode;
        var drawRect = _drawRect;
        _mode = DragMode.None;
        _drawRect = null;
        _completingDrag = true;
        try
        {
            ReleaseMouseCapture();
        }
        finally
        {
            _completingDrag = false;
        }

        if (layout != null && mode == DragMode.Draw && drawRect != null)
        {
            var r = drawRect;
            if (r.Width < 16 || r.Height < 16)
            {
                // Simple click on empty area: just deselect.
                InvalidateVisual();
                return;
            }
            if (r.Width < LayoutValidator.MinDimension || r.Height < LayoutValidator.MinDimension)
            {
                // Too small: grow to the minimum size instead of silently dropping it.
                int min = LayoutValidator.MinDimension;
                r.Width = Math.Min(Math.Max(r.Width, min), TargetWidth);
                r.Height = Math.Min(Math.Max(r.Height, min), TargetHeight);
                r.X = Math.Clamp(r.X, 0, TargetWidth - r.Width);
                r.Y = Math.Clamp(r.Y, 0, TargetHeight - r.Height);
                Hint?.Invoke(this, $"Auf die Mindestgröße {min} × {min} Pixel vergrößert.");
            }
            r.IsPrimary = layout.Monitors.Count == 0;
            layout.Monitors.Add(r);
            SelectedIndex = layout.Monitors.Count - 1;
            Hint?.Invoke(this, $"Monitor {layout.Monitors.Count} angelegt ({r.Width} × {r.Height}).");
        }
        _dragOriginal = null;
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_completingDrag) return; // normal end of a drag, handled in OnMouseLeftButtonUp
        if (_mode != DragMode.None && Layout != null && _dragOriginal != null && SelectedIndex >= 0)
        {
            // Drag aborted (e.g. Alt+Tab): restore original geometry.
            var m = Layout.Monitors[SelectedIndex];
            m.X = _dragOriginal.X; m.Y = _dragOriginal.Y; m.Width = _dragOriginal.Width; m.Height = _dragOriginal.Height;
        }
        _mode = DragMode.None;
        _drawRect = null;
        _dragOriginal = null;
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        int hit = HitMonitor(e.GetPosition(this));
        if (hit >= 0) SelectedIndex = hit;
        Focus();
    }

    // ================================================================== keyboard
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var layout = Layout;
        if (layout == null || SelectedIndex < 0 || SelectedIndex >= layout.Monitors.Count) return;
        var m = layout.Monitors[SelectedIndex];
        int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && GridSize > 0 ? GridSize : 1;
        bool resize = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        switch (e.Key)
        {
            case Key.Delete:
            case Key.Back:
                DeleteSelected();
                e.Handled = true;
                return;
            case Key.Left:
                if (resize) m.Width = Math.Max(LayoutValidator.MinDimension, m.Width - step); else m.X = Math.Max(0, m.X - step);
                break;
            case Key.Right:
                if (resize) m.Width = Math.Min(TargetWidth - m.X, m.Width + step); else m.X = Math.Min(TargetWidth - m.Width, m.X + step);
                break;
            case Key.Up:
                if (resize) m.Height = Math.Max(LayoutValidator.MinDimension, m.Height - step); else m.Y = Math.Max(0, m.Y - step);
                break;
            case Key.Down:
                if (resize) m.Height = Math.Min(TargetHeight - m.Y, m.Height + step); else m.Y = Math.Min(TargetHeight - m.Height, m.Y + step);
                break;
            case Key.Escape:
                SelectedIndex = -1;
                e.Handled = true;
                return;
            default:
                return;
        }
        e.Handled = true;
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    // ================================================================ commands
    public void DeleteSelected()
    {
        var layout = Layout;
        if (layout == null || SelectedIndex < 0 || SelectedIndex >= layout.Monitors.Count) return;
        bool wasPrimary = layout.Monitors[SelectedIndex].IsPrimary;
        layout.Monitors.RemoveAt(SelectedIndex);
        if (wasPrimary) layout.NormalizePrimary();
        SelectedIndex = Math.Min(SelectedIndex, layout.Monitors.Count - 1);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void SetPrimary(int index)
    {
        var layout = Layout;
        if (layout == null || index < 0 || index >= layout.Monitors.Count) return;
        for (int i = 0; i < layout.Monitors.Count; i++) layout.Monitors[i].IsPrimary = i == index;
        SelectedIndex = index;
        Hint?.Invoke(this, $"Monitor {index + 1} ist jetzt der Hauptbildschirm.");
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>Grows the selected monitor until it hits other monitors or the screen edge.</summary>
    public void FillFreeSpace(bool horizontal, bool vertical)
    {
        var layout = Layout;
        if (layout == null || SelectedIndex < 0 || SelectedIndex >= layout.Monitors.Count) return;
        var m = layout.Monitors[SelectedIndex];
        var others = layout.Monitors.Where((_, i) => i != SelectedIndex).ToList();
        if (horizontal)
        {
            int left = 0, right = TargetWidth;
            foreach (var o in others.Where(o => o.Y < m.Bottom && m.Y < o.Bottom))
            {
                if (o.Right <= m.X) left = Math.Max(left, o.Right);
                if (o.X >= m.Right) right = Math.Min(right, o.X);
            }
            m.X = left; m.Width = right - left;
        }
        if (vertical)
        {
            int top = 0, bottom = TargetHeight;
            foreach (var o in others.Where(o => o.X < m.Right && m.X < o.Right))
            {
                if (o.Bottom <= m.Y) top = Math.Max(top, o.Bottom);
                if (o.Y >= m.Bottom) bottom = Math.Min(bottom, o.Y);
            }
            m.Y = top; m.Height = bottom - top;
        }
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty };
            mi.Click += (_, _) => action();
            return mi;
        }
        menu.Items.Add(Item("Als Hauptbildschirm festlegen", () => SetPrimary(SelectedIndex), "Doppelklick"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Freie Breite ausfüllen", () => FillFreeSpace(true, false)));
        menu.Items.Add(Item("Freie Höhe ausfüllen", () => FillFreeSpace(false, true)));
        menu.Items.Add(Item("Freien Bereich ausfüllen", () => FillFreeSpace(true, true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Löschen", DeleteSelected, "Entf"));
        menu.Opened += (_, _) =>
        {
            bool has = Layout != null && SelectedIndex >= 0 && SelectedIndex < Layout.Monitors.Count;
            foreach (var item in menu.Items.OfType<MenuItem>()) item.IsEnabled = has;
        };
        return menu;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }
}
