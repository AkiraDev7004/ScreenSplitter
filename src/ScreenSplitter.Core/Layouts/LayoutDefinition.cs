// ============================================================================
//  ScreenSplitter - layout model (serialized as JSON)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Text.Json.Serialization;

namespace ScreenSplitter.Core.Layouts;

/// <summary>The physical display a layout is drawn on.</summary>
public sealed class TargetDisplay
{
    /// <summary>Monitor device path (stable identity), may be empty for imported layouts.</summary>
    public string DevicePath { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;

    /// <summary>Resolution of the physical display in pixels. All rectangles use this coordinate system.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    public int RefreshHz { get; set; } = 60;
}

/// <summary>One virtual monitor = one rectangle on the physical display (pixel coordinates).</summary>
public sealed class VirtualMonitor
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsPrimary { get; set; }

    [JsonIgnore] public int Right => X + Width;
    [JsonIgnore] public int Bottom => Y + Height;

    public VirtualMonitor Clone() => new() { X = X, Y = Y, Width = Width, Height = Height, IsPrimary = IsPrimary };

    public bool IntersectsWith(VirtualMonitor other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    /// <summary>True if both rectangles share an edge segment of positive length.</summary>
    public bool TouchesOrOverlaps(VirtualMonitor other)
    {
        bool verticalEdge = (Right == other.X || other.Right == X) && Y < other.Bottom && other.Y < Bottom;
        bool horizontalEdge = (Bottom == other.Y || other.Bottom == Y) && X < other.Right && other.X < Right;
        return verticalEdge || horizontalEdge || IntersectsWith(other);
    }
}

/// <summary>A complete layout. Monitor number N = index N-1 in <see cref="Monitors"/>.</summary>
public sealed class LayoutDefinition
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Name { get; set; } = "Layout";
    public TargetDisplay Target { get; set; } = new();
    public List<VirtualMonitor> Monitors { get; set; } = new();

    public LayoutDefinition Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Name = Name,
        Target = new TargetDisplay
        {
            DevicePath = Target.DevicePath,
            FriendlyName = Target.FriendlyName,
            Width = Target.Width,
            Height = Target.Height,
            RefreshHz = Target.RefreshHz,
        },
        Monitors = Monitors.Select(m => m.Clone()).ToList(),
    };

    /// <summary>Makes sure exactly one monitor is primary (the first one if none is).</summary>
    public void NormalizePrimary()
    {
        if (Monitors.Count == 0) return;
        int idx = Monitors.FindIndex(m => m.IsPrimary);
        if (idx < 0) idx = 0;
        for (int i = 0; i < Monitors.Count; i++) Monitors[i].IsPrimary = i == idx;
    }
}
