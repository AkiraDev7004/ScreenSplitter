// ============================================================================
//  ScreenSplitter - shared driver interface definitions
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  This header is shared between the IddCx driver (C++), the DriverTool (C++)
//  and mirrored in C# (ScreenSplitter.Core/Driver/DriverInterface.cs).
//  Any change here MUST be reflected there as well.
// ============================================================================
#pragma once

#include <winioctl.h>

// {6B1B5B4E-3C7A-4C8E-9C7B-5A1D2E3F4A01}
// Device interface GUID exposed by the ScreenSplitter IddCx driver.
DEFINE_GUID(GUID_DEVINTERFACE_SCREENSPLITTER,
    0x6b1b5b4e, 0x3c7a, 0x4c8e, 0x9c, 0x7b, 0x5a, 0x1d, 0x2e, 0x3f, 0x4a, 0x01);

// Hardware ID of the root-enumerated device (must match the INF).
#define SCREENSPLITTER_HARDWARE_ID L"Root\\ScreenSplitterIdd"

// Protocol version. Bumped on incompatible changes.
#define SS_PROTOCOL_VERSION 1

// Hard limits enforced by the driver.
#define SS_MAX_MONITORS      16
#define SS_MIN_DIMENSION     320
#define SS_MAX_DIMENSION     8192   // EDID DTD limit is 4095, larger modes are added via mode list
#define SS_MIN_REFRESH       24
#define SS_MAX_REFRESH       240

// Seconds without a heartbeat after which the driver removes all monitors
// (dead-man switch: if the service crashes the real display comes back).
#define SS_WATCHDOG_TIMEOUT_SECONDS 6

#define SS_DEVICE_TYPE 0x8C53u  // vendor device type range (>= 0x8000); unsigned to avoid int overflow

// Input: SS_SET_MONITORS_INPUT. Replaces the full set of virtual monitors.
// MonitorCount == 0 removes all monitors.
#define IOCTL_SS_SET_MONITORS CTL_CODE(SS_DEVICE_TYPE, 0x801, METHOD_BUFFERED, FILE_WRITE_ACCESS)
// No input. Resets the watchdog timer.
#define IOCTL_SS_HEARTBEAT    CTL_CODE(SS_DEVICE_TYPE, 0x802, METHOD_BUFFERED, FILE_WRITE_ACCESS)
// Output: SS_STATUS_OUTPUT.
#define IOCTL_SS_GET_STATUS   CTL_CODE(SS_DEVICE_TYPE, 0x803, METHOD_BUFFERED, FILE_READ_ACCESS)
// Input: SS_RENDER_ADAPTER_INPUT. Selects the GPU the OS should render on.
#define IOCTL_SS_SET_RENDER_ADAPTER CTL_CODE(SS_DEVICE_TYPE, 0x804, METHOD_BUFFERED, FILE_WRITE_ACCESS)

#pragma pack(push, 4)

typedef struct _SS_MONITOR_DESC
{
    UINT32 Width;        // pixels
    UINT32 Height;       // pixels
    UINT32 RefreshHz;    // e.g. 60
    UINT32 Reserved;
} SS_MONITOR_DESC;

typedef struct _SS_SET_MONITORS_INPUT
{
    UINT32 ProtocolVersion;   // SS_PROTOCOL_VERSION
    UINT32 MonitorCount;      // 0..SS_MAX_MONITORS
    UINT32 EnableWatchdog;    // 1 = remove monitors when heartbeats stop
    UINT32 Reserved;
    SS_MONITOR_DESC Monitors[SS_MAX_MONITORS];
} SS_SET_MONITORS_INPUT;

typedef struct _SS_RENDER_ADAPTER_INPUT
{
    UINT32 ProtocolVersion;
    UINT32 LowPart;
    INT32  HighPart;
    UINT32 Reserved;
} SS_RENDER_ADAPTER_INPUT;

typedef struct _SS_MONITOR_STATUS
{
    UINT32 Width;
    UINT32 Height;
    UINT32 RefreshHz;
    UINT32 OsTargetId;        // target id reported by IddCxMonitorArrival
    UINT32 AdapterLuidLow;
    INT32  AdapterLuidHigh;
    UINT32 SwapChainActive;   // 1 while the OS renders to this monitor
    UINT32 RenderLuidLow;     // GPU the OS renders this monitor on
    INT32  RenderLuidHigh;
    UINT32 AssignCount;       // number of swap chain assignments (diagnostics)
    INT32  LastResult;        // HRESULT of the last swap chain setup
} SS_MONITOR_STATUS;

typedef struct _SS_STATUS_OUTPUT
{
    UINT32 ProtocolVersion;
    UINT32 DriverVersionMajor;
    UINT32 DriverVersionMinor;
    UINT32 DriverVersionPatch;
    UINT32 AdapterReady;      // 1 once IddCx adapter init finished
    UINT32 MonitorCount;
    UINT32 WatchdogEnabled;
    UINT32 LastErrorStage;    // SS_STAGE_* of the last failure (0 = none)
    INT32  LastErrorStatus;   // NTSTATUS / HRESULT of the last failure
    UINT32 LastErrorSlot;     // monitor slot of the last failure
    SS_MONITOR_STATUS Monitors[SS_MAX_MONITORS];
    UINT32 BuildStamp;        // 4th DriverVer field of the running driver
    UINT32 SoftwareRendering; // 1 = GPU refused, virtual monitors rendered by WARP
    INT32  D3D12Result;       // HRESULT of the last D3D12/D3D11On12 attempt (0 = not tried)
    UINT32 HostMemoryLimitMb; // memory limit of the driver host job in MB (0 = none)
    UINT32 Using11On12;       // 1 = a swap chain currently runs on a D3D11On12 device
} SS_STATUS_OUTPUT;

// Diagnostic stages reported in SS_STATUS_OUTPUT::LastErrorStage
#define SS_STAGE_NONE             0
#define SS_STAGE_MONITOR_CREATE   1
#define SS_STAGE_MONITOR_ARRIVAL  2
#define SS_STAGE_PARSE_EDID       3
#define SS_STAGE_QUERY_MODES      4
#define SS_STAGE_D3D_DEVICE       5
#define SS_STAGE_SET_DEVICE       6
#define SS_STAGE_ADAPTER_INIT     7
#define SS_STAGE_VALIDATE         8
#define SS_STAGE_IOCTL_BUFFER     9

#pragma pack(pop)
