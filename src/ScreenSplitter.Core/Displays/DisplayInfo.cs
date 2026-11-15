// ============================================================================
//  ScreenSplitter - display description
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
namespace ScreenSplitter.Core.Displays;

/// <summary>An active display as reported by the Windows CCD API.</summary>
public sealed record DisplayInfo
{
    /// <summary>GDI device name, e.g. <c>\\.\DISPLAY1</c>.</summary>
    public required string GdiName { get; init; }

    /// <summary>Monitor friendly name from the EDID, e.g. "LG TV SSCR2".</summary>
    public required string FriendlyName { get; init; }

    /// <summary>Stable monitor device interface path (identifies the monitor across reboots).</summary>
    public required string DevicePath { get; init; }

    /// <summary>Desktop position of the display in virtual screen coordinates.</summary>
    public int X { get; init; }
    public int Y { get; init; }

    /// <summary>Current desktop resolution in pixels.</summary>
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Native (preferred) resolution of the monitor.</summary>
    public int NativeWidth { get; init; }
    public int NativeHeight { get; init; }

    /// <summary>Current refresh rate in Hz (rounded).</summary>
    public int RefreshHz { get; init; }

    public bool IsPrimary { get; init; }

    /// <summary>True for monitors created by the ScreenSplitter driver.</summary>
    public bool IsScreenSplitterMonitor { get; init; }

    /// <summary>Adapter LUID (for selecting the render GPU).</summary>
    public long AdapterLuid { get; init; }
    public uint TargetId { get; init; }
    public uint SourceId { get; init; }

    public string DisplayLabel
    {
        get
        {
            string number = GdiName.Replace(@"\\.\DISPLAY", "", StringComparison.OrdinalIgnoreCase);
            string name = string.IsNullOrWhiteSpace(FriendlyName) ? "Monitor" : FriendlyName;
            return $"{number}: {name} ({Width}×{Height})";
        }
    }

    public override string ToString() => DisplayLabel;
}
