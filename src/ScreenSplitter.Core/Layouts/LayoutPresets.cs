// ============================================================================
//  ScreenSplitter - predefined layouts
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
namespace ScreenSplitter.Core.Layouts;

public sealed record LayoutPreset(string Name, Func<int, int, List<VirtualMonitor>> Build);

public static class LayoutPresets
{
    public static IReadOnlyList<LayoutPreset> All { get; } = new[]
    {
        new LayoutPreset("2 nebeneinander", (w, h) => Columns(w, h, 2)),
        new LayoutPreset("3 nebeneinander", (w, h) => Columns(w, h, 3)),
        new LayoutPreset("2 übereinander", (w, h) => Rows(w, h, 2)),
        new LayoutPreset("2 × 2 Raster", (w, h) => Grid(w, h, 2, 2)),
        new LayoutPreset("Groß links + 2 rechts", BigLeftTwoRight),
        new LayoutPreset("Groß Mitte + 2 Seiten", BigCenter),
    };

    private static List<VirtualMonitor> Columns(int w, int h, int n)
    {
        var list = new List<VirtualMonitor>();
        for (int i = 0; i < n; i++)
        {
            int x0 = Even(w * i / n), x1 = i == n - 1 ? w : Even(w * (i + 1) / n);
            list.Add(new VirtualMonitor { X = x0, Y = 0, Width = x1 - x0, Height = h, IsPrimary = i == 0 });
        }
        return list;
    }

    private static List<VirtualMonitor> Rows(int w, int h, int n)
    {
        var list = new List<VirtualMonitor>();
        for (int i = 0; i < n; i++)
        {
            int y0 = Even(h * i / n), y1 = i == n - 1 ? h : Even(h * (i + 1) / n);
            list.Add(new VirtualMonitor { X = 0, Y = y0, Width = w, Height = y1 - y0, IsPrimary = i == 0 });
        }
        return list;
    }

    private static List<VirtualMonitor> Grid(int w, int h, int cols, int rows)
    {
        var list = new List<VirtualMonitor>();
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            int x0 = Even(w * c / cols), x1 = c == cols - 1 ? w : Even(w * (c + 1) / cols);
            int y0 = Even(h * r / rows), y1 = r == rows - 1 ? h : Even(h * (r + 1) / rows);
            list.Add(new VirtualMonitor { X = x0, Y = y0, Width = x1 - x0, Height = y1 - y0, IsPrimary = list.Count == 0 });
        }
        return list;
    }

    private static List<VirtualMonitor> BigLeftTwoRight(int w, int h)
    {
        int split = Even(w * 2 / 3), half = Even(h / 2);
        return new()
        {
            new() { X = 0, Y = 0, Width = split, Height = h, IsPrimary = true },
            new() { X = split, Y = 0, Width = w - split, Height = half },
            new() { X = split, Y = half, Width = w - split, Height = h - half },
        };
    }

    private static List<VirtualMonitor> BigCenter(int w, int h)
    {
        int side = Even(w / 4);
        return new()
        {
            new() { X = side, Y = 0, Width = w - 2 * side, Height = h, IsPrimary = true },
            new() { X = 0, Y = 0, Width = side, Height = h },
            new() { X = w - side, Y = 0, Width = side, Height = h },
        };
    }

    private static int Even(int v) => v & ~1;
}
