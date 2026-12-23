// ============================================================================
//  ScreenSplitter - operating system specific part of the macOS/Linux app
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Desktop.Platform;

/// <summary>A physical display that can be split. All values in pixels.</summary>
public sealed record DisplayItem(string Id, string Name, int X, int Y, int Width, int Height, int RefreshHz, bool IsPrimary)
{
    public override string ToString() => $"{Name}  ({Width} × {Height})";
}

public enum ReadinessLevel { Ready, Warning, Blocked }

/// <summary>Tells the user whether splitting works on this system and what to do if not.</summary>
public sealed record Readiness(ReadinessLevel Level, string Message, string? ActionLabel = null, Action? Action = null)
{
    public static readonly Readiness Ok = new(ReadinessLevel.Ready, string.Empty);
}

public interface ISplitBackend : IDisposable
{
    /// <summary>True if the virtual monitors only exist while this application runs.</summary>
    bool RequiresRunningApp { get; }

    bool IsActive { get; }

    /// <summary>The active layout ended without the user asking for it (message for the user).</summary>
    event Action<string>? Stopped;

    IReadOnlyList<DisplayItem> GetDisplays();

    Readiness Check();

    /// <summary>Activates a validated layout. Returns null on success or an error message.</summary>
    Task<string?> ActivateAsync(LayoutDefinition layout);

    Task DeactivateAsync();

    bool AutostartEnabled { get; }

    void SetAutostart(bool enabled);
}

public static class SplitBackend
{
    public static ISplitBackend Create() =>
        OperatingSystem.IsMacOS() ? new MacBackend() :
        OperatingSystem.IsLinux() ? new LinuxBackend() :
        new PreviewBackend();
}

/// <summary>Used when the app is started on an unsupported system (development, UI tests).</summary>
public sealed class PreviewBackend : ISplitBackend
{
    public bool RequiresRunningApp => false;
    public bool IsActive => false;
    public event Action<string>? Stopped { add { } remove { } }
    public IReadOnlyList<DisplayItem> GetDisplays() => new[] { new DisplayItem("preview", "4K TV", 0, 0, 3840, 2160, 60, true) };
    public Readiness Check() => new(ReadinessLevel.Blocked, "Diese Version ist für macOS und Linux. Unter Windows bitte das Windows-Setup verwenden.");
    public Task<string?> ActivateAsync(LayoutDefinition layout) => Task.FromResult<string?>(Check().Message);
    public Task DeactivateAsync() => Task.CompletedTask;
    public bool AutostartEnabled => false;
    public void SetAutostart(bool enabled) { }
    public void Dispose() { }
}
