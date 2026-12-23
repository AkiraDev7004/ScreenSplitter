// ============================================================================
//  ScreenSplitter - unit tests for drawing, moving, resizing and snapping
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using ScreenSplitter.Core.Layouts;
using Xunit;

namespace ScreenSplitter.Tests;

public class EditorTests
{
    private const double Tol = 12;

    private static LayoutEditor Make(params (int x, int y, int w, int h)[] rects)
    {
        var l = new LayoutDefinition { Target = new TargetDisplay { Width = 3840, Height = 2160, DevicePath = "tv" } };
        foreach (var r in rects) l.Monitors.Add(new VirtualMonitor { X = r.x, Y = r.y, Width = r.w, Height = r.h });
        l.NormalizePrimary();
        var e = new LayoutEditor();
        e.Load(l);
        return e;
    }

    private static void DragTo(LayoutEditor e, double x0, double y0, double x1, double y1, bool grid = true)
    {
        e.PointerDown(x0, y0, Tol, grid);
        e.PointerMove((x0 + x1) / 2, (y0 + y1) / 2, Tol, grid);
        e.PointerMove(x1, y1, Tol, grid);
        e.PointerUp();
    }

    private static (int, int, int, int) Rect(VirtualMonitor m) => (m.X, m.Y, m.Width, m.Height);

    [Fact]
    public void DrawnRectangle_StaysAfterReleasingTheMouse()
    {
        var e = Make();
        int changes = 0;
        e.Changed += () => changes++;
        DragTo(e, 3, 5, 1998, 1203);
        Assert.Equal((0, 0, 2000, 1200), Rect(Assert.Single(e.Layout.Monitors)));
        Assert.True(e.Layout.Monitors[0].IsPrimary);
        Assert.Equal(0, e.SelectedIndex);
        Assert.Equal(1, changes);
        Assert.Equal(DragKind.None, e.Drag);
    }

    [Fact]
    public void DrawingRightBesideTheSelectedMonitor_CreatesANewOne()
    {
        var e = Make();
        DragTo(e, 2, 2, 1919, 2158);
        DragTo(e, 1922, 3, 3838, 2158);
        Assert.Equal(new[] { (0, 0, 1920, 2160), (1920, 0, 1920, 2160) }, e.Layout.Monitors.Select(Rect));
    }

    [Fact]
    public void DrawingBackwards_Works()
    {
        var e = Make();
        DragTo(e, 2000, 1200, 800, 400);
        Assert.Equal((800, 400, 1200, 800), Rect(e.Layout.Monitors[0]));
    }

    [Fact]
    public void TooSmallRectangle_GrowsInsteadOfDisappearing()
    {
        var e = Make();
        DragTo(e, 3700, 2000, 3800, 2100);
        var m = Assert.Single(e.Layout.Monitors);
        Assert.Equal((320, 320), (m.Width, m.Height));
        Assert.True(m.Right <= 3840 && m.Bottom <= 2160);
    }

    [Fact]
    public void Click_OnEmptyArea_OnlyDeselects()
    {
        var e = Make((0, 0, 1000, 1000));
        e.SelectedIndex = 0;
        DragTo(e, 3000, 2000, 3001, 2001);
        Assert.Single(e.Layout.Monitors);
        Assert.Equal(-1, e.SelectedIndex);
    }

    [Fact]
    public void Move_KeepsResult_AndStaysInsideTheScreen()
    {
        var e = Make((0, 0, 1000, 1000));
        DragTo(e, 500, 500, 700, 620);
        Assert.Equal((200, 120, 1000, 1000), Rect(e.Layout.Monitors[0]));
        DragTo(e, 700, 620, 9000, 9000);
        Assert.Equal((2840, 1160, 1000, 1000), Rect(e.Layout.Monitors[0]));
    }

    [Fact]
    public void Move_SnapsToNeighbourEdge_BeforeGrid()
    {
        var e = Make((0, 0, 1003, 1000), (2000, 0, 1000, 1000));
        DragTo(e, 2500, 500, 1510, 500);
        Assert.Equal(1003, e.Layout.Monitors[1].X);
    }

    [Fact]
    public void Resize_RightEdge_RespectsMinimumAndScreen()
    {
        var e = Make((0, 0, 1000, 1000));
        e.SelectedIndex = 0;
        DragTo(e, 998, 500, 1390, 500);
        Assert.Equal((0, 0, 1400, 1000), Rect(e.Layout.Monitors[0]));
        DragTo(e, 1398, 500, 10, 500);
        Assert.Equal(320, e.Layout.Monitors[0].Width);
    }

    [Fact]
    public void CancelDrag_RestoresGeometry()
    {
        var e = Make((0, 0, 1000, 1000));
        e.PointerDown(500, 500, Tol);
        e.PointerMove(900, 900, Tol);
        e.CancelDrag();
        Assert.Equal((0, 0, 1000, 1000), Rect(e.Layout.Monitors[0]));
    }

    [Fact]
    public void Delete_PrimaryMonitor_AssignsNewPrimary()
    {
        var e = Make((0, 0, 1000, 1000), (1000, 0, 1000, 1000));
        e.SelectedIndex = 0;
        e.DeleteSelected();
        Assert.True(Assert.Single(e.Layout.Monitors).IsPrimary);
        Assert.Equal(0, e.SelectedIndex);
    }

    [Fact]
    public void FillFreeSpace_StopsAtNeighbours()
    {
        var e = Make((0, 0, 1000, 2160), (1400, 400, 400, 400), (3000, 0, 840, 2160));
        e.SelectedIndex = 1;
        e.FillFreeSpace();
        Assert.Equal((1000, 0, 2000, 2160), Rect(e.Layout.Monitors[1]));
    }

    [Fact]
    public void OtherResolution_ScalesAndStillCoversTheScreen()
    {
        var e = Make();
        e.Layout.Monitors.AddRange(LayoutPresets.All[4].Build(3840, 2160));
        Assert.True(e.SetTarget("other", "Monitor", 2560, 1440, 60));
        Assert.False(LayoutValidator.HasErrors(LayoutValidator.Validate(e.Layout)));
        Assert.Equal(2560L * 1440, e.Layout.Monitors.Sum(m => (long)m.Width * m.Height));
    }

    [Fact]
    public void RandomDragging_NeverProducesInvalidGeometry()
    {
        var rnd = new Random(42);
        var e = Make();
        for (int i = 0; i < 5000; i++)
        {
            DragTo(e, rnd.Next(-50, 3900), rnd.Next(-50, 2200), rnd.Next(-500, 4400), rnd.Next(-500, 2700), rnd.Next(2) == 0);
            if (e.Layout.Monitors.Count > 12) { e.SelectedIndex = rnd.Next(e.Layout.Monitors.Count); e.DeleteSelected(); }
            foreach (var m in e.Layout.Monitors)
                Assert.True(m.X >= 0 && m.Y >= 0 && m.Right <= 3840 && m.Bottom <= 2160 && m.Width >= 320 && m.Height >= 320, $"{i}: {Rect(m)}");
        }
    }
}
