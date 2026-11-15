// ============================================================================
//  ScreenSplitter - enumerates active displays via QueryDisplayConfig
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.ComponentModel;
using System.Runtime.InteropServices;
using ScreenSplitter.Core.Interop;
using static ScreenSplitter.Core.Interop.DisplayConfigNative;

namespace ScreenSplitter.Core.Displays;

public static class DisplayEnumerator
{
    /// <summary>Monitor device paths of ScreenSplitter monitors contain the EDID id "SSP5353".</summary>
    public const string ScreenSplitterEdidId = "SSP5353";

    /// <summary>Returns all currently active displays (physical and virtual).</summary>
    public static IReadOnlyList<DisplayInfo> GetActiveDisplays()
    {
        var (paths, modes) = QueryActive();
        var result = new List<DisplayInfo>();

        foreach (var path in paths)
        {
            if ((path.Flags & PathActive) == 0) continue;
            if (path.SourceInfo.ModeInfoIdx == PathModeIdxInvalid || path.SourceInfo.ModeInfoIdx >= modes.Length) continue;

            var sourceMode = modes[path.SourceInfo.ModeInfoIdx].Info.SourceMode;
            var target = GetTargetName(path.TargetInfo.AdapterId, path.TargetInfo.Id);
            var preferred = GetPreferredMode(path.TargetInfo.AdapterId, path.TargetInfo.Id);
            string gdi = GetSourceGdiName(path.SourceInfo.AdapterId, path.SourceInfo.Id);

            int refresh = 60;
            var rr = path.TargetInfo.RefreshRate;
            if (rr.Denominator != 0) refresh = (int)Math.Round(rr.Numerator / (double)rr.Denominator);

            result.Add(new DisplayInfo
            {
                GdiName = gdi,
                FriendlyName = target.MonitorFriendlyDeviceName ?? string.Empty,
                DevicePath = target.MonitorDevicePath ?? string.Empty,
                X = sourceMode.Position.X,
                Y = sourceMode.Position.Y,
                Width = (int)sourceMode.Width,
                Height = (int)sourceMode.Height,
                NativeWidth = preferred.Width > 0 ? (int)preferred.Width : (int)sourceMode.Width,
                NativeHeight = preferred.Height > 0 ? (int)preferred.Height : (int)sourceMode.Height,
                RefreshHz = refresh,
                IsPrimary = sourceMode.Position.X == 0 && sourceMode.Position.Y == 0,
                IsScreenSplitterMonitor = (target.MonitorDevicePath ?? string.Empty)
                    .Contains(ScreenSplitterEdidId, StringComparison.OrdinalIgnoreCase),
                AdapterLuid = path.TargetInfo.AdapterId.Value,
                TargetId = path.TargetInfo.Id,
                SourceId = path.SourceInfo.Id,
            });
        }

        return result.OrderBy(d => d.X).ThenBy(d => d.Y).ToList();
    }

    /// <summary>Physical (non ScreenSplitter) displays only.</summary>
    public static IReadOnlyList<DisplayInfo> GetPhysicalDisplays() =>
        GetActiveDisplays().Where(d => !d.IsScreenSplitterMonitor).ToList();

    internal static (PathInfo[] Paths, ModeInfo[] Modes) QueryActive(QueryDisplayFlags flags = QueryDisplayFlags.OnlyActivePaths)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            int err = GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount);
            if (err != ERROR_SUCCESS) throw new Win32Exception(err, "GetDisplayConfigBufferSizes failed");

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            err = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == ERROR_INSUFFICIENT_BUFFER) continue; // topology changed in between
            if (err != ERROR_SUCCESS) throw new Win32Exception(err, "QueryDisplayConfig failed");

            Array.Resize(ref paths, (int)pathCount);
            Array.Resize(ref modes, (int)modeCount);
            return (paths, modes);
        }
        throw new InvalidOperationException("QueryDisplayConfig: display topology keeps changing.");
    }

    internal static TargetDeviceName GetTargetName(LUID adapter, uint targetId)
    {
        var request = new TargetDeviceName
        {
            Header = new DeviceInfoHeader
            {
                Type = DeviceInfoType.GetTargetName,
                Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
                AdapterId = adapter,
                Id = targetId,
            },
        };
        return DisplayConfigGetDeviceInfo(ref request) == ERROR_SUCCESS ? request : default;
    }

    internal static string GetSourceGdiName(LUID adapter, uint sourceId)
    {
        var request = new SourceDeviceName
        {
            Header = new DeviceInfoHeader
            {
                Type = DeviceInfoType.GetSourceName,
                Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                AdapterId = adapter,
                Id = sourceId,
            },
        };
        return DisplayConfigGetDeviceInfo(ref request) == ERROR_SUCCESS ? request.ViewGdiDeviceName : string.Empty;
    }

    internal static TargetPreferredMode GetPreferredMode(LUID adapter, uint targetId)
    {
        var request = new TargetPreferredMode
        {
            Header = new DeviceInfoHeader
            {
                Type = DeviceInfoType.GetTargetPreferredMode,
                Size = (uint)Marshal.SizeOf<TargetPreferredMode>(),
                AdapterId = adapter,
                Id = targetId,
            },
        };
        return DisplayConfigGetDeviceInfo(ref request) == ERROR_SUCCESS ? request : default;
    }
}
