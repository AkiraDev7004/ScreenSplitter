// ============================================================================
//  ScreenSplitter IddCx driver
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Based on the structure of Microsoft's IddSampleDriver (MIT licensed,
//  https://github.com/microsoft/Windows-driver-samples/tree/main/video/IndirectDisplay).
//
//  The driver exposes up to SS_MAX_MONITORS virtual monitors whose resolutions
//  are set at runtime by the ScreenSplitter service through IOCTLs
//  (see src/Common/ScreenSplitterIoctl.h). It starts with ZERO monitors, so a
//  freshly installed or crashed system always falls back to the real display.
// ============================================================================
#pragma once

#define NOMINMAX
#include <windows.h>
#include <bugcodes.h>
#include <wudfwdm.h>
#include <wdf.h>
#include <iddcx.h>

#include <dxgi1_5.h>
#include <d3d11_2.h>
#include <d3d12.h>
#include <d3d11on12.h>
#include <avrt.h>
#include <wrl.h>
#include <initguid.h>

#include <memory>
#include <vector>
#include <mutex>
#include <atomic>
#include <array>

#include "..\..\Common\ScreenSplitterIoctl.h"

#define SS_DRIVER_VERSION_MAJOR 1
#define SS_DRIVER_VERSION_MINOR 0
#define SS_DRIVER_VERSION_PATCH 0
// Build number, set by build\Package-Driver.ps1 (also used as 4th DriverVer field).
#ifndef SS_DRIVER_BUILD
#define SS_DRIVER_BUILD 0
#endif

namespace ScreenSplitter::Driver
{
    // ------------------------------------------------------------------
    // Debug trace helper (visible with DebugView / WinDbg).
    // ------------------------------------------------------------------
    void Trace(_In_z_ _Printf_format_string_ const wchar_t* fmt, ...);

    // Remembers the last failure so it can be reported via IOCTL_SS_GET_STATUS
    // (debug output of WUDFHost is hard to capture on end-user machines).
    void RecordError(UINT stage, LONG status, UINT slot);

    // D3D11On12 fallback state (see Direct3DDevice::Init)
    extern std::atomic<bool> g_Disable11On12;
    extern std::atomic<LONG> g_LastD3D12Result;
    extern std::atomic<bool> g_Using11On12;

    // ------------------------------------------------------------------
    // Wraps a D3D11 device created on the adapter the OS renders on.
    // ------------------------------------------------------------------
    struct Direct3DDevice
    {
        explicit Direct3DDevice(LUID adapterLuid);
        HRESULT Init();

        LUID AdapterLuid;
        UINT FailedStep = 0;   // diagnostics: 1 factory, 2 adapter, 3+ D3D11 attempts, 10 D3D11On12
        bool Is11On12 = false;
        Microsoft::WRL::ComPtr<ID3D12CommandQueue> Queue12;
        Microsoft::WRL::ComPtr<IDXGIFactory5> DxgiFactory;
        Microsoft::WRL::ComPtr<IDXGIAdapter1> Adapter;
        Microsoft::WRL::ComPtr<ID3D11Device> Device;
        Microsoft::WRL::ComPtr<ID3D11DeviceContext> DeviceContext;
    };

    // ------------------------------------------------------------------
    // Consumes frames of one IddCx swap chain on a dedicated thread.
    // The actual pixels are captured by the compositor through DXGI
    // Desktop Duplication; the driver only has to keep the swap chain
    // flowing (acquire -> finished) with minimal latency.
    // ------------------------------------------------------------------
    class SwapChainProcessor
    {
    public:
        SwapChainProcessor(IDDCX_MONITOR monitor, IDDCX_SWAPCHAIN hSwapChain, std::shared_ptr<Direct3DDevice> device, HANDLE newFrameEvent);
        static constexpr UINT kMaxCursorSize = 128;
        ~SwapChainProcessor();

        SwapChainProcessor(const SwapChainProcessor&) = delete;
        SwapChainProcessor& operator=(const SwapChainProcessor&) = delete;

    private:
        static DWORD CALLBACK RunThread(LPVOID argument);
        void Run();
        void RunCore();

        IDDCX_MONITOR m_Monitor;
        IDDCX_SWAPCHAIN m_hSwapChain;
        HANDLE m_hCursorEvent = nullptr;
        std::shared_ptr<Direct3DDevice> m_Device;
        HANDLE m_hAvailableBufferEvent;
        HANDLE m_hThread = nullptr;
        HANDLE m_hTerminateEvent = nullptr;
    };

    // ------------------------------------------------------------------
    // Per-monitor state (stored in the IDDCX_MONITOR WDF context).
    // ------------------------------------------------------------------
    class MonitorContext
    {
    public:
        MonitorContext(IDDCX_MONITOR monitor, UINT slot);
        ~MonitorContext();

        void AssignSwapChain(IDDCX_SWAPCHAIN swapChain, LUID renderAdapter, HANDLE newFrameEvent);
        void UnassignSwapChain();
        bool IsSwapChainActive() const { return m_SwapChainActive.load(); }
        LUID RenderAdapter() const { return m_RenderAdapter; }
        UINT AssignCount() const { return m_AssignCount.load(); }
        LONG LastResult() const { return m_LastResult.load(); }

        const UINT Slot;

    private:
        IDDCX_MONITOR m_Monitor;
        std::unique_ptr<SwapChainProcessor> m_ProcessingThread;
        std::atomic<bool> m_SwapChainActive{ false };
        LUID m_RenderAdapter{};
        std::atomic<UINT> m_AssignCount{ 0 };
        std::atomic<LONG> m_LastResult{ 0 };
    };

    // ------------------------------------------------------------------
    // Description of one virtual monitor slot.
    // ------------------------------------------------------------------
    struct SlotState
    {
        SS_MONITOR_DESC Desc{};           // requested mode
        IDDCX_MONITOR Monitor = nullptr;  // IddCx object while present
        UINT OsTargetId = 0;
        LUID OsAdapterLuid{};
        bool Present = false;
    };

    // ------------------------------------------------------------------
    // Device/adapter state. One instance per (root enumerated) device.
    // ------------------------------------------------------------------
    class DeviceContext
    {
    public:
        explicit DeviceContext(WDFDEVICE device);
        ~DeviceContext();

        NTSTATUS InitAdapter();
        void OnAdapterInitFinished(NTSTATUS status);

        // IOCTL handlers
        NTSTATUS SetMonitors(const SS_SET_MONITORS_INPUT& input);
        NTSTATUS SetRenderAdapter(const SS_RENDER_ADAPTER_INPUT& input);
        void Heartbeat();
        void FillStatus(SS_STATUS_OUTPUT& out);

        // Watchdog (called from a 1 s periodic WDF timer)
        void OnWatchdogTick();

        // Mode lookup used by the IddCx parse/query callbacks.
        static bool LookupSlotMode(UINT slot, SS_MONITOR_DESC& desc);
        void OnMonitorDestroyed(UINT slot);
        void OnRenderDeviceFailure(LUID failedAdapter);

        static DeviceContext* Instance() { return s_Instance; }

    private:
        NTSTATUS CreateMonitorInSlot(UINT slot, const SS_MONITOR_DESC& desc);
        void RemoveMonitorInSlot(UINT slot);
        void RemoveAllMonitors();

        WDFDEVICE m_WdfDevice;
        IDDCX_ADAPTER m_Adapter = nullptr;
        std::atomic<bool> m_AdapterReady{ false };

        std::mutex m_OpLock;                       // serializes monitor operations
        std::array<SlotState, SS_MAX_MONITORS> m_Slots{};

        std::atomic<bool> m_WatchdogEnabled{ false };
        std::atomic<ULONGLONG> m_LastHeartbeat{ 0 };
        WDFTIMER m_WatchdogTimer = nullptr;

        std::atomic<UINT> m_RenderFailures{ 0 };
        std::atomic<bool> m_SoftwareFallback{ false };

        static DeviceContext* s_Instance;
    };

    // Mode table shared with the IddCx callbacks. Protected by its own lock so
    // callbacks never wait on m_OpLock (IddCx may call back synchronously from
    // IddCxMonitorArrival/Departure).
    struct ModeTable
    {
        SRWLOCK Lock = SRWLOCK_INIT;
        std::array<SS_MONITOR_DESC, SS_MAX_MONITORS> Modes{};
    };
    extern ModeTable g_ModeTable;

    // EDID helpers (Edid.cpp)
    constexpr UINT EdidSize = 128;
    void BuildEdid(UINT slot, const SS_MONITOR_DESC& desc, BYTE (&edid)[EdidSize]);
    bool TryGetSlotFromEdid(const void* data, UINT size, UINT& slot);
}

// WDF context wrappers --------------------------------------------------------
struct DeviceContextWrapper
{
    ScreenSplitter::Driver::DeviceContext* pContext;
    void Cleanup() { delete pContext; pContext = nullptr; }
};
WDF_DECLARE_CONTEXT_TYPE(DeviceContextWrapper);

struct MonitorContextWrapper
{
    ScreenSplitter::Driver::MonitorContext* pContext;
    void Cleanup() { delete pContext; pContext = nullptr; }
};
WDF_DECLARE_CONTEXT_TYPE(MonitorContextWrapper);
