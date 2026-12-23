// ============================================================================
//  ScreenSplitter - unit tests for the Windows service protocol
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Text.Json;
using ScreenSplitter.Core.Ipc;
using ScreenSplitter.Core.Layouts;
using Xunit;

namespace ScreenSplitter.Tests;

public class IpcTests
{
    [Fact]
    public async Task IpcMessages_RoundTripThroughStream()
    {
        var layout = new LayoutDefinition { Target = new TargetDisplay { Width = 1920, Height = 1080 }, Monitors = LayoutPresets.All[0].Build(1920, 1080) };
        var request = new ServiceRequest { Command = ServiceCommands.Apply, ConfirmSeconds = 15, Layout = layout };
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
