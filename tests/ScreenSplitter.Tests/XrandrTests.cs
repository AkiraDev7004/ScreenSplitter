// ============================================================================
//  ScreenSplitter - unit tests for the Linux/X11 command generation
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Linux;
using Xunit;

namespace ScreenSplitter.Tests;

public class XrandrTests
{
    private const string Query = """
        Screen 0: minimum 320 x 200, current 5760 x 2160, maximum 16384 x 16384
        HDMI-1 connected primary 3840x2160+0+0 (normal left inverted right x axis y axis) 1600mm x 900mm
           3840x2160     60.00*+  50.00    30.00
           1920x1080     60.00    59.94
        DP-1 connected 1920x1080+3840+0 (normal left inverted right x axis y axis) 527mm x 296mm
           1920x1080     143.98*+  60.00
        DP-2 disconnected (normal left inverted right x axis y axis)
        DP-3 connected (normal left inverted right x axis y axis)
        """;

    [Fact]
    public void ParsesActiveOutputsOnly()
    {
        var o = XrandrMonitors.ParseOutputs(Query);
        Assert.Equal(2, o.Count);
        Assert.Equal(new XOutput("HDMI-1", true, 0, 0, 3840, 2160, 1600, 900, 60), o[0]);
        Assert.Equal(new XOutput("DP-1", false, 3840, 0, 1920, 1080, 527, 296, 144), o[1]);
    }

    [Fact]
    public void BuildsMonitorCommands_WithOffsetAndPrimary()
    {
        var output = XrandrMonitors.ParseOutputs(Query)[1];
        var layout = new LayoutDefinition { Target = new TargetDisplay { Width = 1920, Height = 1080 }, Monitors = LayoutPresets.All[0].Build(1920, 1080) };
        var c = XrandrMonitors.BuildActivate(layout, output);
        Assert.Equal(new[] { "--setmonitor", "*ScreenSplit-1", "960/264x1080/296+3840+0", "DP-1" }, c[0]);
        Assert.Equal(new[] { "--setmonitor", "ScreenSplit-2", "960/264x1080/296+4800+0", "none" }, c[1]);
    }

    [Fact]
    public void FindsOnlyOwnMonitors()
    {
        var names = XrandrMonitors.ParseOwnMonitors("Monitors: 3\n 0: *ScreenSplit-1 960/264x1080/296+0+0  HDMI-1\n 1: ScreenSplit-2 960/264x1080/296+960+0  \n 2: +DP-1 1920/527x1080/296+1920+0  DP-1\n");
        Assert.Equal(new[] { "ScreenSplit-1", "ScreenSplit-2" }, names);
    }
}
