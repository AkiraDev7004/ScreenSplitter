// ============================================================================
//  ScreenSplitter - UI independent layout editor logic
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Drawing, moving, resizing and snapping of monitor rectangles, expressed in
//  physical pixels of the target display. The user interface only converts
//  pointer positions and paints the result, so the behaviour is covered by unit
//  tests without any window system.
// ============================================================================
namespace ScreenSplitter.Core.Layouts;

[Flags]
public enum DragEdge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

public enum DragKind { None, Draw, Move, Resize }

public sealed class LayoutEditor
{
    private double _startX, _startY;
    private VirtualMonitor? _original;
    private DragEdge _edges;
    private int _selected = -1;

    public LayoutDefinition Layout { get; private set; } = new();
    public DragKind Drag { get; private set; }

    /// <summary>Rectangle that is currently being drawn (not part of the layout yet).</summary>
    public VirtualMonitor? DrawRect { get; private set; }

    /// <summary>Grid size in pixels, 0 = off.</summary>
    public int GridSize { get; set; } = 40;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = value >= 0 && value < Layout.Monitors.Count ? value : -1;
            if (v == _selected) return;
            _selected = v;
            SelectionChanged?.Invoke();
        }
    }

    public VirtualMonitor? Selected => _selected >= 0 && _selected < Layout.Monitors.Count ? Layout.Monitors[_selected] : null;

    /// <summary>The layout was changed (drag finished, monitor deleted, ...).</summary>
    public event Action? Changed;
    public event Action? SelectionChanged;
    public event Action<string>? Hint;

    private int W => Math.Max(1, Layout.Target.Width);
    private int H => Math.Max(1, Layout.Target.Height);
    private const int Min = LayoutValidator.MinDimension;

    public void Load(LayoutDefinition layout)
    {
        Layout = layout;
        Drag = DragKind.None;
        DrawRect = null;
        _original = null;
        _selected = -1;
        SelectionChanged?.Invoke();
    }

    // ================================================================ hit testing
    /// <summary>Edge or corner of the selected monitor below the pointer.</summary>
    public DragEdge HitEdge(double x, double y, double tolerance)
    {
        var m = Selected;
        if (m == null) return DragEdge.None;
        if (x < m.X - tolerance || x > m.Right + tolerance || y < m.Y - tolerance || y > m.Bottom + tolerance) return DragEdge.None;
        // Free screen space next to the monitor belongs to the next drawing: starting a
        // new rectangle right beside the selected one must not resize that one instead.
        bool inside = x >= m.X && x < m.Right && y >= m.Y && y < m.Bottom;
        if (!inside && x >= 0 && y >= 0 && x < W && y < H) return DragEdge.None;
        var e = DragEdge.None;
        if (Math.Abs(x - m.X) <= tolerance) e |= DragEdge.Left;
        else if (Math.Abs(x - m.Right) <= tolerance) e |= DragEdge.Right;
        if (Math.Abs(y - m.Y) <= tolerance) e |= DragEdge.Top;
        else if (Math.Abs(y - m.Bottom) <= tolerance) e |= DragEdge.Bottom;
        return e;
    }

    /// <summary>Index of the monitor below the pointer (selected first, then topmost) or -1.</summary>
    public int HitMonitor(double x, double y)
    {
        bool Contains(VirtualMonitor m) => x >= m.X && x < m.Right && y >= m.Y && y < m.Bottom;
        if (Selected is { } s && Contains(s)) return _selected;
        for (int i = Layout.Monitors.Count - 1; i >= 0; i--)
            if (Contains(Layout.Monitors[i])) return i;
        return -1;
    }

    // ==================================================================== dragging
    /// <param name="tolerance">Grab/snap distance in target pixels.</param>
    public void PointerDown(double x, double y, double tolerance, bool useGrid = true)
    {
        if (Layout.Target.Width <= 0) return;
        _startX = x;
        _startY = y;

        _edges = HitEdge(x, y, tolerance);
        if (_edges != DragEdge.None)
        {
            Drag = DragKind.Resize;
            _original = Selected!.Clone();
            return;
        }

        int hit = HitMonitor(x, y);
        if (hit >= 0)
        {
            SelectedIndex = hit;
            Drag = DragKind.Move;
            _original = Selected!.Clone();
            return;
        }

        if (x < 0 || y < 0 || x > W || y > H) return;
        if (Layout.Monitors.Count >= LayoutValidator.MaxMonitors)
        {
            Hint?.Invoke($"Maximal {LayoutValidator.MaxMonitors} Monitore möglich.");
            return;
        }
        SelectedIndex = -1;
        Drag = DragKind.Draw;
        _startX = Snap(x, true, tolerance, useGrid);
        _startY = Snap(y, false, tolerance, useGrid);
        DrawRect = new VirtualMonitor { X = (int)_startX, Y = (int)_startY };
    }

    public void PointerMove(double x, double y, double tolerance, bool useGrid = true)
    {
        switch (Drag)
        {
            case DragKind.Draw when DrawRect != null:
            {
                int sx = Snap(x, true, tolerance, useGrid), sy = Snap(y, false, tolerance, useGrid);
                DrawRect.X = Math.Min((int)_startX, sx);
                DrawRect.Y = Math.Min((int)_startY, sy);
                DrawRect.Width = Math.Abs(sx - (int)_startX);
                DrawRect.Height = Math.Abs(sy - (int)_startY);
                break;
            }
            case DragKind.Move when _original != null && Selected is { } m:
            {
                m.X = SnapMove(_original.X + x - _startX, m.Width, true, tolerance, useGrid);
                m.Y = SnapMove(_original.Y + y - _startY, m.Height, false, tolerance, useGrid);
                break;
            }
            case DragKind.Resize when _original != null && Selected is { } m:
            {
                double dx = x - _startX, dy = y - _startY;
                int left = _original.X, top = _original.Y, right = _original.Right, bottom = _original.Bottom;
                if (_edges.HasFlag(DragEdge.Left)) left = Clamp(Snap(left + dx, true, tolerance, useGrid), 0, right - Min);
                if (_edges.HasFlag(DragEdge.Right)) right = Clamp(Snap(right + dx, true, tolerance, useGrid), left + Min, W);
                if (_edges.HasFlag(DragEdge.Top)) top = Clamp(Snap(top + dy, false, tolerance, useGrid), 0, bottom - Min);
                if (_edges.HasFlag(DragEdge.Bottom)) bottom = Clamp(Snap(bottom + dy, false, tolerance, useGrid), top + Min, H);
                m.X = left; m.Y = top; m.Width = right - left; m.Height = bottom - top;
                break;
            }
        }
    }

    /// <summary>Finishes the drag and keeps its result.</summary>
    public void PointerUp()
    {
        var kind = Drag;
        var rect = DrawRect;
        var original = _original;
        Drag = DragKind.None;
        DrawRect = null;
        _original = null;

        if (kind == DragKind.Draw && rect != null)
        {
            if (rect.Width < 16 || rect.Height < 16) return; // plain click: only deselect
            if (rect.Width < Min || rect.Height < Min)
            {
                rect.Width = Math.Min(Math.Max(rect.Width, Min), W);
                rect.Height = Math.Min(Math.Max(rect.Height, Min), H);
                rect.X = Clamp(rect.X, 0, W - rect.Width);
                rect.Y = Clamp(rect.Y, 0, H - rect.Height);
                Hint?.Invoke($"Auf die Mindestgröße {Min} × {Min} Pixel vergrößert.");
            }
            rect.IsPrimary = Layout.Monitors.Count == 0;
            Layout.Monitors.Add(rect);
            SelectedIndex = Layout.Monitors.Count - 1;
            Changed?.Invoke();
        }
        else if (kind is DragKind.Move or DragKind.Resize && original != null && Selected is { } m &&
                 (m.X != original.X || m.Y != original.Y || m.Width != original.Width || m.Height != original.Height))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Aborts the drag and restores the previous geometry.</summary>
    public void CancelDrag()
    {
        if (Drag is DragKind.Move or DragKind.Resize && _original != null && Selected is { } m)
        {
            m.X = _original.X; m.Y = _original.Y; m.Width = _original.Width; m.Height = _original.Height;
        }
        Drag = DragKind.None;
        DrawRect = null;
        _original = null;
    }

    // ==================================================================== commands
    public void SetPrimary(int index)
    {
        if (index < 0 || index >= Layout.Monitors.Count) return;
        for (int i = 0; i < Layout.Monitors.Count; i++) Layout.Monitors[i].IsPrimary = i == index;
        SelectedIndex = index;
        Changed?.Invoke();
    }

    public void DeleteSelected()
    {
        if (Selected == null) return;
        int index = _selected;
        Layout.Monitors.RemoveAt(index);
        Layout.NormalizePrimary();
        _selected = -1;
        SelectedIndex = Math.Min(index, Layout.Monitors.Count - 1);
        if (_selected < 0) SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SetGeometry(int x, int y, int width, int height)
    {
        if (Selected is not { } m) return;
        m.Width = Clamp(width, Math.Min(Min, W), W);
        m.Height = Clamp(height, Math.Min(Min, H), H);
        m.X = Clamp(x, 0, W - m.Width);
        m.Y = Clamp(y, 0, H - m.Height);
        Changed?.Invoke();
    }

    /// <summary>Moves (or with <paramref name="resize"/> resizes) the selected monitor by whole pixels.</summary>
    public void Nudge(int dx, int dy, bool resize)
    {
        if (Selected is not { } m) return;
        if (resize) SetGeometry(m.X, m.Y, Math.Min(m.Width + dx, W - m.X), Math.Min(m.Height + dy, H - m.Y));
        else SetGeometry(m.X + dx, m.Y + dy, m.Width, m.Height);
    }

    /// <summary>Grows the selected monitor until it touches its neighbours or the screen edge.</summary>
    public void FillFreeSpace()
    {
        if (Selected is not { } m) return;
        var others = Layout.Monitors.Where(o => !ReferenceEquals(o, m)).ToList();
        int left = 0, right = W, top = 0, bottom = H;
        foreach (var o in others.Where(o => o.Y < m.Bottom && m.Y < o.Bottom))
        {
            if (o.Right <= m.X) left = Math.Max(left, o.Right);
            if (o.X >= m.Right) right = Math.Min(right, o.X);
        }
        m.X = left; m.Width = right - left;
        foreach (var o in others.Where(o => o.X < m.Right && m.X < o.Right))
        {
            if (o.Bottom <= m.Y) top = Math.Max(top, o.Bottom);
            if (o.Y >= m.Bottom) bottom = Math.Min(bottom, o.Y);
        }
        m.Y = top; m.Height = bottom - top;
        Changed?.Invoke();
    }

    /// <summary>Uses another display as target; existing monitors are scaled proportionally.</summary>
    /// <returns>True if monitors had to be scaled.</returns>
    public bool SetTarget(string devicePath, string name, int width, int height, int refreshHz)
    {
        var t = Layout.Target;
        bool scale = t.Width > 0 && t.Height > 0 && (t.Width != width || t.Height != height) && Layout.Monitors.Count > 0;
        if (scale)
        {
            double fx = width / (double)t.Width, fy = height / (double)t.Height;
            foreach (var m in Layout.Monitors)
            {
                int x0 = Even(m.X * fx), y0 = Even(m.Y * fy);
                int x1 = m.Right == t.Width ? width : Even(m.Right * fx);
                int y1 = m.Bottom == t.Height ? height : Even(m.Bottom * fy);
                m.X = x0; m.Y = y0; m.Width = x1 - x0; m.Height = y1 - y0;
            }
        }
        t.DevicePath = devicePath;
        t.FriendlyName = name;
        t.Width = width;
        t.Height = height;
        t.RefreshHz = refreshHz;
        return scale;
    }

    // ==================================================================== snapping
    /// <summary>Snaps to edges of other monitors / the screen first, then to the grid.</summary>
    private int Snap(double v, bool horizontal, double tolerance, bool useGrid)
    {
        int size = horizontal ? W : H;
        int? edge = NearestEdge(v, horizontal, tolerance);
        if (edge != null) return edge.Value;
        if (useGrid && GridSize > 0) v = Math.Round(v / GridSize) * GridSize;
        return Clamp((int)Math.Round(v), 0, size);
    }

    private int SnapMove(double start, int length, bool horizontal, double tolerance, bool useGrid)
    {
        int size = horizontal ? W : H;
        int? a = NearestEdge(start, horizontal, tolerance), b = NearestEdge(start + length, horizontal, tolerance);
        double result;
        if (a != null && (b == null || Math.Abs(a.Value - start) <= Math.Abs(b.Value - start - length))) result = a.Value;
        else if (b != null) result = b.Value - length;
        else result = useGrid && GridSize > 0 ? Math.Round(start / GridSize) * GridSize : Math.Round(start);
        return Clamp((int)result, 0, size - length);
    }

    private int? NearestEdge(double v, bool horizontal, double tolerance)
    {
        int? best = null;
        double distance = tolerance;
        void Consider(int candidate)
        {
            double d = Math.Abs(candidate - v);
            if (d <= distance) { distance = d; best = candidate; }
        }
        Consider(0);
        Consider(horizontal ? W : H);
        for (int i = 0; i < Layout.Monitors.Count; i++)
        {
            if (i == _selected) continue;
            var m = Layout.Monitors[i];
            Consider(horizontal ? m.X : m.Y);
            Consider(horizontal ? m.Right : m.Bottom);
        }
        return best;
    }

    private static int Clamp(int v, int min, int max) => max < min ? min : Math.Clamp(v, min, max);
    private static int Even(double v) => (int)Math.Round(v) & ~1;
}
