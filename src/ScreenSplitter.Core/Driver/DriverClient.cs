// ============================================================================
//  ScreenSplitter - C# client for the IddCx driver IOCTL interface
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Mirrors src/Common/ScreenSplitterIoctl.h. Structures are (de)serialized
//  manually with explicit offsets to avoid any marshalling ambiguity.
// ============================================================================
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ScreenSplitter.Core.Driver;

public sealed record DriverMonitorDesc(int Width, int Height, int RefreshHz);

public sealed record DriverMonitorStatus(
    int Width, int Height, int RefreshHz, uint OsTargetId, uint AdapterLuidLow, int AdapterLuidHigh,
    bool SwapChainActive, uint RenderLuidLow, int RenderLuidHigh, uint AssignCount, int LastResult);

public sealed record DriverStatus(
    string Version, uint BuildStamp, bool AdapterReady, bool WatchdogEnabled,
    uint LastErrorStage, int LastErrorStatus, uint LastErrorDetail, IReadOnlyList<DriverMonitorStatus> Monitors,
    bool SoftwareRendering, bool Using11On12, int D3D12Result, uint HostMemoryLimitMb);

public sealed class DriverClient
{
    public const int ProtocolVersion = 1;
    public const int MaxMonitors = 16;

    // {6B1B5B4E-3C7A-4C8E-9C7B-5A1D2E3F4A01}
    public static readonly Guid InterfaceGuid = new("6b1b5b4e-3c7a-4c8e-9c7b-5a1d2e3f4a01");

    private const uint DeviceType = 0x8C53;
    private static uint CtlCode(uint function, uint access) => (DeviceType << 16) | (access << 14) | (function << 2) | 0 /* METHOD_BUFFERED */;
    private static readonly uint IoctlSetMonitors = CtlCode(0x801, 2);
    private static readonly uint IoctlHeartbeat = CtlCode(0x802, 2);
    private static readonly uint IoctlGetStatus = CtlCode(0x803, 1);
    private static readonly uint IoctlSetRenderAdapter = CtlCode(0x804, 2);

    private const int SetMonitorsSize = 16 + MaxMonitors * 16;   // 272
    private const int MonitorStatusSize = 11 * 4;                // 44
    private const int StatusHeaderSize = 10 * 4;                 // 40

    /// <summary>Returns the device path of the driver interface or null if the driver is not present.</summary>
    public static string? FindDevicePath()
    {
        var guid = InterfaceGuid;
        IntPtr set = Native.SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (set == Native.InvalidHandle) return null;
        try
        {
            var data = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
            if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, 0, ref data)) return null;

            Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
            if (required <= 0) return null;
            IntPtr buffer = Marshal.AllocHGlobal(required);
            try
            {
                Marshal.WriteInt32(buffer, 8); // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W on x64
                if (!Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, required, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buffer + 4);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }
    }

    public static bool IsAvailable => FindDevicePath() != null;

    private static SafeFileHandle Open(bool write)
    {
        string path = FindDevicePath() ?? throw new InvalidOperationException("Der ScreenSplitter-Treiber ist nicht installiert oder nicht gestartet.");
        uint access = write ? Native.GENERIC_READ | Native.GENERIC_WRITE : Native.GENERIC_READ;
        var handle = Native.CreateFileW(path, access, 3 /* share read|write */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Treiber konnte nicht geöffnet werden");
        return handle;
    }

    private static void Ioctl(SafeFileHandle h, uint code, byte[]? input, byte[]? output, out int returned)
    {
        if (!Native.DeviceIoControl(h, code, input, input?.Length ?? 0, output, output?.Length ?? 0, out returned, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    /// <summary>Replaces the set of virtual monitors (empty list removes all).</summary>
    public static void SetMonitors(IReadOnlyList<DriverMonitorDesc> monitors, bool enableWatchdog)
    {
        if (monitors.Count > MaxMonitors) throw new ArgumentOutOfRangeException(nameof(monitors));
        var buf = new byte[SetMonitorsSize];
        BitConverter.TryWriteBytes(buf.AsSpan(0), ProtocolVersion);
        BitConverter.TryWriteBytes(buf.AsSpan(4), monitors.Count);
        BitConverter.TryWriteBytes(buf.AsSpan(8), enableWatchdog ? 1 : 0);
        for (int i = 0; i < monitors.Count; i++)
        {
            int o = 16 + i * 16;
            BitConverter.TryWriteBytes(buf.AsSpan(o), monitors[i].Width);
            BitConverter.TryWriteBytes(buf.AsSpan(o + 4), monitors[i].Height);
            BitConverter.TryWriteBytes(buf.AsSpan(o + 8), monitors[i].RefreshHz);
        }
        using var h = Open(write: true);
        Ioctl(h, IoctlSetMonitors, buf, null, out _);
    }

    public static void Heartbeat()
    {
        using var h = Open(write: true);
        Ioctl(h, IoctlHeartbeat, null, null, out _);
    }

    public static void SetRenderAdapter(long luid)
    {
        var buf = new byte[16];
        BitConverter.TryWriteBytes(buf.AsSpan(0), ProtocolVersion);
        BitConverter.TryWriteBytes(buf.AsSpan(4), (uint)(luid & 0xFFFFFFFF));
        BitConverter.TryWriteBytes(buf.AsSpan(8), (int)(luid >> 32));
        using var h = Open(write: true);
        Ioctl(h, IoctlSetRenderAdapter, buf, null, out _);
    }

    public static DriverStatus GetStatus()
    {
        var buf = new byte[1024];
        using var h = Open(write: false);
        Ioctl(h, IoctlGetStatus, null, buf, out int returned);
        if (returned < StatusHeaderSize) throw new InvalidDataException("Ungültige Statusantwort des Treibers.");

        uint U(int o) => BitConverter.ToUInt32(buf, o);
        int I(int o) => BitConverter.ToInt32(buf, o);

        uint count = Math.Min(U(20), MaxMonitors);
        var monitors = new List<DriverMonitorStatus>();
        for (int i = 0; i < count; i++)
        {
            int o = StatusHeaderSize + i * MonitorStatusSize;
            monitors.Add(new DriverMonitorStatus(I(o), I(o + 4), I(o + 8), U(o + 12), U(o + 16), I(o + 20),
                U(o + 24) != 0, U(o + 28), I(o + 32), U(o + 36), I(o + 40)));
        }
        int buildOffset = StatusHeaderSize + MaxMonitors * MonitorStatusSize;
        uint build = returned >= buildOffset + 4 ? U(buildOffset) : 0;
        bool software = returned >= buildOffset + 8 && U(buildOffset + 4) != 0;
        int d3d12 = returned >= buildOffset + 12 ? I(buildOffset + 8) : 0;
        uint memLimit = returned >= buildOffset + 16 ? U(buildOffset + 12) : 0;
        bool on12 = returned >= buildOffset + 20 && U(buildOffset + 16) != 0;
        return new DriverStatus($"{U(4)}.{U(8)}.{U(12)}", build, U(16) != 0, U(24) != 0, U(28), I(32), U(36), monitors,
            software, on12, d3d12, memLimit);
    }

    private static class Native
    {
        public const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
        public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        public static readonly IntPtr InvalidHandle = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, int index, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int detailSize, out int requiredSize, IntPtr devInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? inBuffer, int inSize, byte[]? outBuffer, int outSize, out int returned, IntPtr overlapped);
    }
}
