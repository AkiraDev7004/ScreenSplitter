// ============================================================================
//  ScreenSplitter - UI tests of the macOS/Linux window (headless)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using System.Net.Http;
using System.Security.Cryptography;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Updates;
using ScreenSplitter.Desktop;
using ScreenSplitter.Desktop.Platform;
using ScreenSplitter.Desktop.Views;
using Xunit;

namespace ScreenSplitter.Desktop.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal sealed class FakeBackend : ISplitBackend
{
    public string? Error;
    public LayoutDefinition? Active;
    public bool RequiresRunningApp => true;
    public bool IsActive => Active != null;
    public event Action<string>? Stopped;
    public void Crash(string message) { Active = null; Stopped?.Invoke(message); }
    public IReadOnlyList<DisplayItem> GetDisplays() => new[] { new DisplayItem("tv", "4K TV", 0, 0, 3840, 2160, 60, true) };
    public Readiness Check() => Readiness.Ok;
    public Task<string?> ActivateAsync(LayoutDefinition l) { if (Error == null) Active = l.Clone(); return Task.FromResult(Error); }
    public Task DeactivateAsync() { Active = null; return Task.CompletedTask; }
    public bool AutostartEnabled => false;
    public void SetAutostart(bool enabled) { }
    public void Dispose() { }
}

public sealed class WindowTests : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
    private readonly string _data = Path.Combine(Path.GetTempPath(), "ss-ui-" + Guid.NewGuid().ToString("N"));

    public WindowTests() => LayoutStore.DataDirectoryOverride = _data;

    public void Dispose()
    {
        _session.Dispose();
        LayoutStore.DataDirectoryOverride = null;
        if (Directory.Exists(_data)) Directory.Delete(_data, true);
    }

    private Task Run(Func<MainWindow, FakeBackend, Task> test) => _session.Dispatch(async () =>
    {
        var backend = new FakeBackend();
        var window = new MainWindow(backend);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await test(window, backend);
        window.Close();
        return true;
    }, CancellationToken.None);

    /// <summary>Window position of a pixel of the 3840x2160 target.</summary>
    private static Point At(MainWindow w, double x, double y)
    {
        var c = w.Canvas;
        double s = Math.Min((c.Bounds.Width - 56) / 3840, (c.Bounds.Height - 56) / 2160);
        var p = new Point((c.Bounds.Width - 3840 * s) / 2 + x * s, (c.Bounds.Height - 2160 * s) / 2 + y * s);
        return c.TranslatePoint(p, w)!.Value;
    }

    private static void Drag(MainWindow w, Point from, Point to)
    {
        w.MouseMove(from);
        w.MouseDown(from, MouseButton.Left);
        w.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        w.MouseMove(to);
        w.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task DrawingWithTheMouse_CreatesMonitorsThatStay() => Run((w, _) =>
    {
        Drag(w, At(w, 2, 2), At(w, 1919, 2158));
        Drag(w, At(w, 1922, 2), At(w, 3838, 2158));
        Assert.Equal(2, w.Editor.Layout.Monitors.Count);
        Assert.False(LayoutValidator.HasErrors(LayoutValidator.Validate(w.Editor.Layout)));
        Assert.Equal(3840L * 2160, w.Editor.Layout.Monitors.Sum(m => (long)m.Width * m.Height));
        return Task.CompletedTask;
    });

    [Fact]
    public Task MovingWithTheMouse_IsKeptAfterRelease() => Run((w, _) =>
    {
        Drag(w, At(w, 2, 2), At(w, 1000, 1000));
        Drag(w, At(w, 500, 500), At(w, 1700, 900));
        var m = Assert.Single(w.Editor.Layout.Monitors);
        Assert.InRange(m.X, 1150, 1250);
        Assert.InRange(m.Y, 350, 450);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Apply_ActivatesAndRemembersTheLayout() => Run(async (w, b) =>
    {
        Drag(w, At(w, 2, 2), At(w, 3838, 2158));
        Assert.True(await w.ApplyAsync(confirm: false));
        Assert.Single(b.Active!.Monitors);
        var s = LayoutStore.LoadSettings();
        Assert.True(s.LayoutActive);
        Assert.NotNull(Program.LoadLast(s));

        await w.DeactivateAsync();
        Assert.False(b.IsActive);
        Assert.False(LayoutStore.LoadSettings().LayoutActive);
    });

    [Fact]
    public Task FailedActivation_LeavesNothingActive() => Run(async (w, b) =>
    {
        b.Error = "kaputt";
        Drag(w, At(w, 2, 2), At(w, 3838, 2158));
        Assert.False(await w.ApplyAsync(confirm: false));
        Assert.False(LayoutStore.LoadSettings().LayoutActive);
    });

    [Fact]
    public Task EmptyLayout_IsNotActivated() => Run(async (w, b) =>
    {
        Assert.False(await w.ApplyAsync(confirm: false));
        Assert.Null(b.Active);
    });

    [Fact]
    public Task EngineCrash_ClearsTheActiveState() => Run(async (w, b) =>
    {
        Drag(w, At(w, 2, 2), At(w, 3838, 2158));
        await w.ApplyAsync(confirm: false);
        b.Crash("abgestürzt");
        Dispatcher.UIThread.RunJobs();
        Assert.False(LayoutStore.LoadSettings().LayoutActive);
    });

    private sealed class NewVersion(byte[] manifest) : HttpMessageHandler
    {
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.RequestUri!.ToString().EndsWith("/update.json")) { Downloads++; throw new HttpRequestException("offline"); }
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(manifest) });
        }
    }

    [Fact]
    public Task NewVersion_IsOnlyAnnounced_AndLoadedAfterTheClick() => Run(async (w, _) =>
    {
        using var key = RSA.Create(2048);
        var server = new NewVersion(new UpdateManifest(UpdateManifest.ProductName, "9.0.0", new[] { new UpdateFile("test", "ScreenSplitter-9.tar.gz", 10, new string('A', 64)) }).Sign(key));
        using var updater = new Updater(server) { CurrentVersion = new Version(1, 0, 0), Platform = "test", CanInstall = true, Folder = Path.Combine(_data, "u"), PublicKey = Convert.ToBase64String(key.ExportRSAPublicKey()) };
        w.AttachUpdates(updater, () => { });
        await updater.CheckNowAsync();
        Dispatcher.UIThread.RunJobs();
        var message = w.UpdateMessage;
        Assert.NotNull(message);
        Assert.Equal("Jetzt aktualisieren", message.Start.Content);
        Assert.Equal(0, server.Downloads);

        message.Start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        for (int i = 0; i < 100 && updater.DownloadError == null; i++) { await Task.Delay(20); Dispatcher.UIThread.RunJobs(); }
        Assert.Equal(1, server.Downloads);
        Assert.NotNull(updater.DownloadError);
        Dispatcher.UIThread.RunJobs();
        Assert.True(message.Start.IsEnabled); // can be tried again

        // "Später": the message is gone and does not come back by itself.
        message.Later.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        await updater.CheckNowAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(w.UpdateMessage);
    });

    /// <summary>Also writes the README screenshot if SCREENSPLITTER_SCREENSHOT is set.</summary>
    [Fact]
    public Task Window_RendersTheEditor() => Run((w, _) =>
    {
        w.Editor.Layout.Name = "Wohnzimmer-TV";
        w.Editor.Layout.Monitors.AddRange(LayoutPresets.All[4].Build(3840, 2160));
        w.Editor.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SCREENSPLITTER_SCREENSHOT") is { Length: > 0 } path) frame!.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        return Task.CompletedTask;
    });
}
