// ============================================================================
//  ScreenSplitter - life cycle of the macOS engine process (with a stand-in)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Desktop.Platform;
using Xunit;

namespace ScreenSplitter.Desktop.Tests;

public sealed class MacBackendTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ss-engine-" + Guid.NewGuid().ToString("N"));
    private readonly MacBackend _backend;
    private string? _stopped;

    public MacBackendTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("FAKE_ENGINE_DIR", _dir);
        LayoutStore.DataDirectoryOverride = _dir;
        _backend = new MacBackend
        {
            EnginePath = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeEngine.exe" : "FakeEngine"),
            PollInterval = TimeSpan.FromMilliseconds(30),
        };
        _backend.Stopped += m => _stopped = m;
    }

    public void Dispose()
    {
        _backend.Dispose();
        LayoutStore.DataDirectoryOverride = null;
        for (int i = 0; i < 20; i++) { try { Directory.Delete(_dir, true); break; } catch (IOException) { Thread.Sleep(100); } }
    }

    private static LayoutDefinition Layout => new()
    {
        Target = new TargetDisplay { DevicePath = "TV-1", Width = 3840, Height = 2160 },
        Monitors = LayoutPresets.All[0].Build(3840, 2160),
    };

    // The stand-in reads and writes the same files at any moment: publish them complete
    // (rename) and never lock them.
    private void Set(string file, string content = "")
    {
        string temp = Path.Combine(_dir, file + ".tmp");
        File.WriteAllText(temp, content);
        File.Move(temp, Path.Combine(_dir, file));
    }

    private void Clear(string file) => File.Delete(Path.Combine(_dir, file));

    private int Starts
    {
        get
        {
            string file = Path.Combine(_dir, "starts");
            if (!File.Exists(file)) return 0;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int lines = 0;
            for (int b; (b = stream.ReadByte()) >= 0;) if (b == '\n') lines++;
            return lines;
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    [Fact]
    public async Task ActivatesAndStopsWithTheApp()
    {
        Assert.Equal("TV", Assert.Single(_backend.GetDisplays()).Name);
        Assert.Null(await _backend.ActivateAsync(Layout));
        Assert.True(_backend.IsActive);
        await _backend.DeactivateAsync();
        Assert.False(_backend.IsActive);
        Assert.Null(_stopped);
        Assert.Equal(1, Starts);
    }

    [Fact]
    public void MissingPermission_BlocksWithAnAction()
    {
        Set("noperm");
        var r = _backend.Check();
        Assert.Equal(ReadinessLevel.Blocked, r.Level);
        Assert.NotNull(r.Action);
    }

    [Fact]
    public async Task ConfusedPictures_AreRetriedAutomatically()
    {
        Set("confuse");
        Assert.Null(await _backend.ActivateAsync(Layout));
        Assert.Equal(2, Starts);
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("nodisplay")]
    public async Task LayoutReturns_AfterUnlockingOrReconnecting(string state)
    {
        Assert.Null(await _backend.ActivateAsync(Layout));
        Set(state);
        await Task.Delay(700);
        Assert.Equal(1, Starts); // waits instead of trying again and again
        Assert.True(_backend.IsActive);
        Clear(state);
        await Until(() => Starts == 2);
        Assert.Null(_stopped);
    }

    [Fact]
    public async Task CanBeSwitchedOff_WhileTheDisplayIsGone()
    {
        Assert.Null(await _backend.ActivateAsync(Layout));
        Set("nodisplay");
        await Task.Delay(500);
        await _backend.DeactivateAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Clear("nodisplay");
        await Task.Delay(700);
        Assert.Equal(1, Starts);
    }

    [Fact]
    public async Task EmergencyShortcut_SwitchesOffForGood()
    {
        Assert.Null(await _backend.ActivateAsync(Layout));
        Set("exit", "4");
        await Until(() => _stopped != null);
        Assert.False(_backend.IsActive);
        Assert.Equal(1, Starts);
    }

    [Fact]
    public async Task Crashes_AreRepairedThreeTimes_ThenItGivesUp()
    {
        Assert.Null(await _backend.ActivateAsync(Layout));
        for (int crash = 1; crash <= 3; crash++)
        {
            Set("exit", "2");
            await Until(() => Starts == crash + 1);
            Assert.Null(_stopped);
            await Until(() => !File.Exists(Path.Combine(_dir, "exit")));
            await Task.Delay(300);
        }
        Set("exit", "2");
        await Until(() => _stopped != null);
        Assert.Equal(4, Starts);
        Assert.False(_backend.IsActive);
    }
}
