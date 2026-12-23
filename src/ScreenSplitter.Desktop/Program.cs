// ============================================================================
//  ScreenSplitter for macOS and Linux - entry point
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//    screensplitter             open the editor
//    screensplitter --tray      start in the menu bar and activate the last layout (macOS autostart)
//    screensplitter --restore   activate the last layout and exit (Linux autostart)
//    screensplitter --off       remove the split and exit
//    screensplitter --check     print whether this system is supported and exit
// ============================================================================
using Avalonia;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Desktop.Platform;

namespace ScreenSplitter.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Log.Initialize("App");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("Unobserved exception", e.Exception);

        bool Has(string name) => args.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (Has("--check") || Has("--off") || Has("--restore"))
        {
            using var backend = SplitBackend.Create();
            return RunCommand(backend, Has("--off") ? "off" : Has("--check") ? "check" : "restore");
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();

    private static int RunCommand(ISplitBackend backend, string command)
    {
        if (command == "check")
        {
            var r = backend.Check();
            Console.WriteLine($"{r.Level}{(r.Message.Length > 0 ? ": " + r.Message : "")}");
            foreach (var d in backend.GetDisplays()) Console.WriteLine($"  {d.Name}  {d.Width}x{d.Height}+{d.X}+{d.Y}  {d.RefreshHz} Hz{(d.IsPrimary ? "  primary" : "")}");
            return r.Level == ReadinessLevel.Blocked ? 1 : 0;
        }
        if (command == "off")
        {
            backend.DeactivateAsync().GetAwaiter().GetResult();
            var s = LayoutStore.LoadSettings();
            s.LayoutActive = false;
            LayoutStore.SaveSettings(s);
            return 0;
        }

        if (backend.RequiresRunningApp) { Console.Error.WriteLine("Auf diesem System bitte --tray verwenden."); return 2; }
        var settings = LayoutStore.LoadSettings();
        if (!settings.LayoutActive || LoadLast(settings) is not { } layout) return 0;
        string? error = backend.ActivateAsync(layout).GetAwaiter().GetResult();
        if (error == null) return 0;
        Log.Error("Restore failed: " + error);
        Console.Error.WriteLine(error);
        return 1;
    }

    /// <summary>The layout that was applied last, or null.</summary>
    public static LayoutDefinition? LoadLast(AppSettings settings)
    {
        if (settings.LastLayoutFile == null) return null;
        string path = Path.Combine(LayoutStore.LayoutDirectory, settings.LastLayoutFile);
        try { return File.Exists(path) ? LayoutStore.Load(path) : null; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn("Last layout is not readable: " + ex.Message);
            return null;
        }
    }
}
