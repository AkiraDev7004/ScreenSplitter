// ============================================================================
//  ScreenSplitter - unit tests for layout model, validation, presets, storage
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Text.Json;
using ScreenSplitter.Core.Ipc;
using ScreenSplitter.Core.Layouts;
using Xunit;

namespace ScreenSplitter.Tests;

public class LayoutTests
{
    private static LayoutDefinition Make(int w, int h, params (int x, int y, int w, int h)[] rects)
    {
        var l = new LayoutDefinition { Target = new TargetDisplay { Width = w, Height = h, DevicePath = "test" } };
        foreach (var r in rects) l.Monitors.Add(new VirtualMonitor { X = r.x, Y = r.y, Width = r.w, Height = r.h });
        l.NormalizePrimary();
        return l;
    }

    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(5120, 1440)]
    public void AllPresets_AreValid_AndCoverTheWholeScreen(int w, int h)
    {
        foreach (var preset in LayoutPresets.All)
        {
            var layout = new LayoutDefinition { Target = new TargetDisplay { Width = w, Height = h }, Monitors = preset.Build(w, h) };
            var issues = LayoutValidator.Validate(layout);
            Assert.False(LayoutValidator.HasErrors(issues), $"{preset.Name}: {string.Join("; ", issues)}");
            Assert.Equal((long)w * h, layout.Monitors.Sum(m => (long)m.Width * m.Height));
            Assert.Single(layout.Monitors, m => m.IsPrimary);
        }
    }

    [Fact]
    public void Overlap_IsAnError()
    {
        var l = Make(1920, 1080, (0, 0, 1000, 1080), (900, 0, 1020, 1080));
        Assert.Contains(LayoutValidator.Validate(l), i => i.Severity == IssueSeverity.Error && i.Message.Contains("überlappen"));
    }

    [Fact]
    public void OutOfBounds_IsAnError()
    {
        var l = Make(1920, 1080, (1000, 0, 1000, 1080));
        Assert.True(LayoutValidator.HasErrors(LayoutValidator.Validate(l)));
    }

    [Fact]
    public void TooSmall_IsAnError()
    {
        var l = Make(1920, 1080, (0, 0, 200, 1080));
        Assert.True(LayoutValidator.HasErrors(LayoutValidator.Validate(l)));
    }

    [Fact]
    public void DisconnectedMonitors_IsOnlyAWarning()
    {
        var l = Make(3840, 2160, (0, 0, 1000, 1000), (2000, 1000, 1000, 1000));
        var issues = LayoutValidator.Validate(l);
        Assert.False(LayoutValidator.HasErrors(issues));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void TouchingEdges_AreDetected()
    {
        var a = new VirtualMonitor { X = 0, Y = 0, Width = 100, Height = 100 };
        var b = new VirtualMonitor { X = 100, Y = 50, Width = 100, Height = 100 };
        var c = new VirtualMonitor { X = 100, Y = 100, Width = 100, Height = 100 }; // corner only
        Assert.True(a.TouchesOrOverlaps(b));
        Assert.False(a.TouchesOrOverlaps(c));
        Assert.False(a.IntersectsWith(b));
    }

    [Fact]
    public void NormalizePrimary_KeepsExactlyOne()
    {
        var l = Make(1920, 1080, (0, 0, 960, 1080), (960, 0, 960, 1080));
        l.Monitors[0].IsPrimary = true;
        l.Monitors[1].IsPrimary = true;
        l.NormalizePrimary();
        Assert.Single(l.Monitors, m => m.IsPrimary);
        Assert.True(l.Monitors[0].IsPrimary);
    }

    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        var l = Make(3840, 2160, (0, 0, 2560, 2160), (2560, 0, 1280, 1080), (2560, 1080, 1280, 1080));
        l.Monitors[0].IsPrimary = false;
        l.Monitors[1].IsPrimary = true;
        l.Name = "Test äöü";
        string file = Path.Combine(Path.GetTempPath(), $"ss-test-{Guid.NewGuid():N}.json");
        try
        {
            LayoutStore.Save(l, file);
            var loaded = LayoutStore.Load(file);
            Assert.Equal(l.Name, loaded.Name);
            Assert.Equal(3, loaded.Monitors.Count);
            Assert.Equal(2560, loaded.Monitors[1].X);
            Assert.True(loaded.Monitors[0].IsPrimary == false && loaded.Monitors[1].IsPrimary);
            Assert.Equal(3840, loaded.Target.Width);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void FutureSchemaVersion_IsRejected()
    {
        string file = Path.Combine(Path.GetTempPath(), $"ss-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, "{ \"schemaVersion\": 99, \"monitors\": [] }");
        try
        {
            Assert.Throws<InvalidDataException>(() => LayoutStore.Load(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void ToFileName_RemovesInvalidCharacters()
    {
        Assert.Equal("a_b_c.json", LayoutStore.ToFileName("a/b:c"));
        Assert.Equal("Layout.json", LayoutStore.ToFileName("   "));
    }

    [Fact]
    public async Task IpcMessages_RoundTripThroughStream()
    {
        var request = new ServiceRequest
        {
            Command = ServiceCommands.Apply,
            ConfirmSeconds = 15,
            Layout = Make(1920, 1080, (0, 0, 960, 1080), (960, 0, 960, 1080)),
        };
        using var ms = new MemoryStream();
        await ServiceProtocol.WriteAsync(ms, request, CancellationToken.None);
        ms.Position = 0;
        var back = await ServiceProtocol.ReadAsync<ServiceRequest>(ms, CancellationToken.None);
        Assert.NotNull(back);
        Assert.Equal(ServiceCommands.Apply, back!.Command);
        Assert.Equal(2, back.Layout!.Monitors.Count);

        var response = new ServiceResponse { Ok = true, State = ServiceState.PendingConfirmation };
        string json = JsonSerializer.Serialize(response, LayoutStore.CompactJsonOptions);
        Assert.Contains("\"PendingConfirmation\"", json);
        Assert.DoesNotContain("\n", json);
    }
}
