// ============================================================================
//  ScreenSplitter IddCx driver - driver entry, IddCx callbacks, device logic
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Structure derived from Microsoft's IddSampleDriver (MIT License).
// ============================================================================
#include "Driver.h"
#include <cstdio>
#include <cstdarg>

using namespace Microsoft::WRL;
using namespace ScreenSplitter::Driver;

// ---------------------------------------------------------------------------
// Forward declarations of framework callbacks
// ---------------------------------------------------------------------------
extern "C" DRIVER_INITIALIZE DriverEntry;

EVT_WDF_DRIVER_DEVICE_ADD SsDeviceAdd;
EVT_WDF_DEVICE_D0_ENTRY SsDeviceD0Entry;
EVT_WDF_TIMER SsWatchdogTimer;

EVT_IDD_CX_DEVICE_IO_CONTROL SsDeviceIoControl;
EVT_IDD_CX_ADAPTER_INIT_FINISHED SsAdapterInitFinished;
EVT_IDD_CX_ADAPTER_COMMIT_MODES SsAdapterCommitModes;
EVT_IDD_CX_PARSE_MONITOR_DESCRIPTION SsParseMonitorDescription;
EVT_IDD_CX_MONITOR_GET_DEFAULT_DESCRIPTION_MODES SsMonitorGetDefaultModes;
EVT_IDD_CX_MONITOR_QUERY_TARGET_MODES SsMonitorQueryModes;
EVT_IDD_CX_MONITOR_ASSIGN_SWAPCHAIN SsMonitorAssignSwapChain;
EVT_IDD_CX_MONITOR_UNASSIGN_SWAPCHAIN SsMonitorUnassignSwapChain;

namespace ScreenSplitter::Driver
{
    ModeTable g_ModeTable;
    DeviceContext* DeviceContext::s_Instance = nullptr;

    void Trace(_In_z_ _Printf_format_string_ const wchar_t* fmt, ...)
    {
        wchar_t buffer[512];
        int prefix = swprintf_s(buffer, L"[ScreenSplitterIdd] ");
        va_list args;
        va_start(args, fmt);
        vswprintf_s(buffer + prefix, _countof(buffer) - prefix - 2, fmt, args);
        va_end(args);
        wcscat_s(buffer, L"\n");
        OutputDebugStringW(buffer);
    }

    std::atomic<bool> g_Disable11On12{ false };
    std::atomic<LONG> g_LastD3D12Result{ 0 };
    std::atomic<bool> g_Using11On12{ false };

    // Process memory limit of the UMDF host job (diagnostics, MB, 0 = none).
    static UINT32 QueryJobMemoryLimitMb()
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = {};
        if (!QueryInformationJobObject(nullptr, JobObjectExtendedLimitInformation, &info, sizeof(info), nullptr)) return 0;
        SIZE_T limit = 0;
        if (info.BasicLimitInformation.LimitFlags & JOB_OBJECT_LIMIT_PROCESS_MEMORY) limit = info.ProcessMemoryLimit;
        if (info.BasicLimitInformation.LimitFlags & JOB_OBJECT_LIMIT_JOB_MEMORY) limit = limit ? std::min(limit, info.JobMemoryLimit) : info.JobMemoryLimit;
        return (UINT32)(limit / (1024 * 1024));
    }

    static std::atomic<UINT> g_LastErrorStage{ SS_STAGE_NONE };
    static std::atomic<LONG> g_LastErrorStatus{ 0 };
    static std::atomic<UINT> g_LastErrorSlot{ 0 };

    void RecordError(UINT stage, LONG status, UINT slot)
    {
        g_LastErrorStatus = status;
        g_LastErrorSlot = slot;
        g_LastErrorStage = stage;
        Trace(L"Error stage=%u status=0x%08X slot=%u", stage, (unsigned)status, slot);
    }
}

// ---------------------------------------------------------------------------
// Mode helpers
// ---------------------------------------------------------------------------
static IDDCX_MONITOR_MODE CreateMonitorMode(UINT width, UINT height, UINT refresh, IDDCX_MONITOR_MODE_ORIGIN origin)
{
    IDDCX_MONITOR_MODE mode = {};
    mode.Size = sizeof(mode);
    mode.Origin = origin;
    auto& s = mode.MonitorVideoSignalInfo;
    s.totalSize.cx = s.activeSize.cx = width;
    s.totalSize.cy = s.activeSize.cy = height;
    // Monitor modes MUST use vSyncFreqDivider = 0 (target modes use 1),
    // otherwise IddCx rejects the description with STATUS_INVALID_PARAMETER.
    s.AdditionalSignalInfo.vSyncFreqDivider = 0;
    s.AdditionalSignalInfo.videoStandard = 255;
    s.vSyncFreq.Numerator = refresh;
    s.vSyncFreq.Denominator = 1;
    s.hSyncFreq.Numerator = refresh * height;
    s.hSyncFreq.Denominator = 1;
    s.scanLineOrdering = DISPLAYCONFIG_SCANLINE_ORDERING_PROGRESSIVE;
    s.pixelRate = (UINT64)refresh * width * height;
    return mode;
}

static IDDCX_TARGET_MODE CreateTargetMode(UINT width, UINT height, UINT refresh)
{
    IDDCX_TARGET_MODE mode = {};
    mode.Size = sizeof(mode);
    auto& s = mode.TargetVideoSignalInfo.targetVideoSignalInfo;
    s.totalSize.cx = s.activeSize.cx = width;
    s.totalSize.cy = s.activeSize.cy = height;
    s.AdditionalSignalInfo.vSyncFreqDivider = 1;
    s.AdditionalSignalInfo.videoStandard = 255;
    s.vSyncFreq.Numerator = refresh;
    s.vSyncFreq.Denominator = 1;
    s.hSyncFreq.Numerator = refresh * height;
    s.hSyncFreq.Denominator = 1;
    s.scanLineOrdering = DISPLAYCONFIG_SCANLINE_ORDERING_PROGRESSIVE;
    s.pixelRate = (UINT64)refresh * width * height;
    return mode;
}

// ===========================================================================
//  Driver entry & PnP
// ===========================================================================
extern "C" NTSTATUS DriverEntry(PDRIVER_OBJECT pDriverObject, PUNICODE_STRING pRegistryPath)
{
    WDF_DRIVER_CONFIG config;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);

    WDF_DRIVER_CONFIG_INIT(&config, SsDeviceAdd);
    NTSTATUS status = WdfDriverCreate(pDriverObject, pRegistryPath, &attributes, &config, WDF_NO_HANDLE);
    Trace(L"DriverEntry status=0x%08X version %u.%u.%u", status,
          SS_DRIVER_VERSION_MAJOR, SS_DRIVER_VERSION_MINOR, SS_DRIVER_VERSION_PATCH);
    return status;
}

NTSTATUS SsDeviceAdd(WDFDRIVER driver, PWDFDEVICE_INIT pDeviceInit)
{
    UNREFERENCED_PARAMETER(driver);

    WDF_PNPPOWER_EVENT_CALLBACKS pnpCallbacks;
    WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&pnpCallbacks);
    pnpCallbacks.EvtDeviceD0Entry = SsDeviceD0Entry;
    WdfDeviceInitSetPnpPowerEventCallbacks(pDeviceInit, &pnpCallbacks);

    IDD_CX_CLIENT_CONFIG iddConfig;
    IDD_CX_CLIENT_CONFIG_INIT(&iddConfig);
    iddConfig.EvtIddCxDeviceIoControl = SsDeviceIoControl;
    iddConfig.EvtIddCxAdapterInitFinished = SsAdapterInitFinished;
    iddConfig.EvtIddCxParseMonitorDescription = SsParseMonitorDescription;
    iddConfig.EvtIddCxMonitorGetDefaultDescriptionModes = SsMonitorGetDefaultModes;
    iddConfig.EvtIddCxMonitorQueryTargetModes = SsMonitorQueryModes;
    iddConfig.EvtIddCxAdapterCommitModes = SsAdapterCommitModes;
    iddConfig.EvtIddCxMonitorAssignSwapChain = SsMonitorAssignSwapChain;
    iddConfig.EvtIddCxMonitorUnassignSwapChain = SsMonitorUnassignSwapChain;

    NTSTATUS status = IddCxDeviceInitConfig(pDeviceInit, &iddConfig);
    if (!NT_SUCCESS(status))
    {
        Trace(L"IddCxDeviceInitConfig failed 0x%08X", status);
        return status;
    }

    WDF_OBJECT_ATTRIBUTES attr;
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attr, DeviceContextWrapper);
    attr.EvtCleanupCallback = [](WDFOBJECT object)
    {
        auto* wrapper = WdfObjectGet_DeviceContextWrapper(object);
        if (wrapper) wrapper->Cleanup();
    };

    WDFDEVICE device = nullptr;
    status = WdfDeviceCreate(&pDeviceInit, &attr, &device);
    if (!NT_SUCCESS(status))
    {
        Trace(L"WdfDeviceCreate failed 0x%08X", status);
        return status;
    }

    // Device interface used by the service / tools to send IOCTLs.
    status = WdfDeviceCreateDeviceInterface(device, &GUID_DEVINTERFACE_SCREENSPLITTER, nullptr);
    if (!NT_SUCCESS(status))
    {
        Trace(L"WdfDeviceCreateDeviceInterface failed 0x%08X", status);
        return status;
    }

    status = IddCxDeviceInitialize(device);
    if (!NT_SUCCESS(status))
    {
        Trace(L"IddCxDeviceInitialize failed 0x%08X", status);
        return status;
    }

    auto* wrapper = WdfObjectGet_DeviceContextWrapper(device);
    wrapper->pContext = new (std::nothrow) DeviceContext(device);
    if (!wrapper->pContext) return STATUS_INSUFFICIENT_RESOURCES;

    // 1 second periodic watchdog timer (dead-man switch).
    WDF_TIMER_CONFIG timerConfig;
    WDF_TIMER_CONFIG_INIT_PERIODIC(&timerConfig, SsWatchdogTimer, 1000);
    WDF_OBJECT_ATTRIBUTES timerAttr;
    WDF_OBJECT_ATTRIBUTES_INIT(&timerAttr);
    timerAttr.ParentObject = device;
    WDFTIMER timer = nullptr;
    status = WdfTimerCreate(&timerConfig, &timerAttr, &timer);
    if (NT_SUCCESS(status))
    {
        WdfTimerStart(timer, WDF_REL_TIMEOUT_IN_MS(1000));
    }
    else
    {
        Trace(L"WdfTimerCreate failed 0x%08X (watchdog disabled)", status);
        status = STATUS_SUCCESS;
    }

    return status;
}

NTSTATUS SsDeviceD0Entry(WDFDEVICE device, WDF_POWER_DEVICE_STATE previousState)
{
    UNREFERENCED_PARAMETER(previousState);
    auto* wrapper = WdfObjectGet_DeviceContextWrapper(device);
    if (wrapper && wrapper->pContext)
    {
        return wrapper->pContext->InitAdapter();
    }
    return STATUS_SUCCESS;
}

void SsWatchdogTimer(WDFTIMER timer)
{
    UNREFERENCED_PARAMETER(timer);
    if (auto* ctx = DeviceContext::Instance())
    {
        ctx->OnWatchdogTick();
    }
}

// ===========================================================================
//  IOCTL interface
// ===========================================================================
void SsDeviceIoControl(WDFDEVICE device, WDFREQUEST request, size_t outputLength, size_t inputLength, ULONG ioControlCode)
{
    UNREFERENCED_PARAMETER(outputLength);

    auto* wrapper = WdfObjectGet_DeviceContextWrapper(device);
    DeviceContext* ctx = wrapper ? wrapper->pContext : nullptr;
    if (!ctx)
    {
        WdfRequestComplete(request, STATUS_DEVICE_NOT_READY);
        return;
    }

    NTSTATUS status = STATUS_INVALID_DEVICE_REQUEST;
    ULONG_PTR information = 0;

    switch (ioControlCode)
    {
    case IOCTL_SS_SET_MONITORS:
    {
        SS_SET_MONITORS_INPUT* input = nullptr;
        status = WdfRequestRetrieveInputBuffer(request, sizeof(SS_SET_MONITORS_INPUT), (PVOID*)&input, nullptr);
        if (NT_SUCCESS(status))
        {
            status = ctx->SetMonitors(*input);
        }
        else
        {
            RecordError(SS_STAGE_IOCTL_BUFFER, status, (UINT)inputLength);
        }
        break;
    }
    case IOCTL_SS_HEARTBEAT:
        ctx->Heartbeat();
        status = STATUS_SUCCESS;
        break;

    case IOCTL_SS_GET_STATUS:
    {
        SS_STATUS_OUTPUT* output = nullptr;
        status = WdfRequestRetrieveOutputBuffer(request, sizeof(SS_STATUS_OUTPUT), (PVOID*)&output, nullptr);
        if (NT_SUCCESS(status))
        {
            ctx->FillStatus(*output);
            information = sizeof(SS_STATUS_OUTPUT);
        }
        break;
    }
    case IOCTL_SS_SET_RENDER_ADAPTER:
    {
        SS_RENDER_ADAPTER_INPUT* input = nullptr;
        status = WdfRequestRetrieveInputBuffer(request, sizeof(SS_RENDER_ADAPTER_INPUT), (PVOID*)&input, nullptr);
        if (NT_SUCCESS(status))
        {
            status = ctx->SetRenderAdapter(*input);
        }
        break;
    }
    default:
        break;
    }

    WdfRequestCompleteWithInformation(request, status, information);
}

// ===========================================================================
//  IddCx adapter / monitor callbacks
// ===========================================================================
NTSTATUS SsAdapterInitFinished(IDDCX_ADAPTER adapterObject, const IDARG_IN_ADAPTER_INIT_FINISHED* pInArgs)
{
    UNREFERENCED_PARAMETER(adapterObject);
    if (auto* ctx = DeviceContext::Instance())
    {
        ctx->OnAdapterInitFinished(pInArgs->AdapterInitStatus);
    }
    return STATUS_SUCCESS;
}

NTSTATUS SsAdapterCommitModes(IDDCX_ADAPTER adapterObject, const IDARG_IN_COMMITMODES* pInArgs)
{
    UNREFERENCED_PARAMETER(adapterObject);
    UNREFERENCED_PARAMETER(pInArgs);
    // Nothing to program: there is no real hardware behind the monitors.
    return STATUS_SUCCESS;
}

NTSTATUS SsParseMonitorDescription(const IDARG_IN_PARSEMONITORDESCRIPTION* pInArgs, IDARG_OUT_PARSEMONITORDESCRIPTION* pOutArgs)
{
    UINT slot = 0;
    SS_MONITOR_DESC desc{};
    if (!TryGetSlotFromEdid(pInArgs->MonitorDescription.pData, pInArgs->MonitorDescription.DataSize, slot) ||
        !DeviceContext::LookupSlotMode(slot, desc))
    {
        Trace(L"ParseMonitorDescription: unknown EDID");
        RecordError(SS_STAGE_PARSE_EDID, STATUS_INVALID_PARAMETER, slot);
        return STATUS_INVALID_PARAMETER;
    }

    // Exactly one mode: the size of the rectangle drawn in the GUI. A single
    // mode guarantees a pixel exact 1:1 mapping onto the physical screen.
    pOutArgs->MonitorModeBufferOutputCount = 1;
    pOutArgs->PreferredMonitorModeIdx = 0;

    if (pInArgs->MonitorModeBufferInputCount < 1)
    {
        // OS is only asking for the required buffer size.
        return (pInArgs->MonitorModeBufferInputCount > 0) ? STATUS_BUFFER_TOO_SMALL : STATUS_SUCCESS;
    }

    pInArgs->pMonitorModes[0] = CreateMonitorMode(desc.Width, desc.Height, desc.RefreshHz,
                                                  IDDCX_MONITOR_MODE_ORIGIN_MONITORDESCRIPTOR);
    return STATUS_SUCCESS;
}

NTSTATUS SsMonitorGetDefaultModes(IDDCX_MONITOR monitorObject, const IDARG_IN_GETDEFAULTDESCRIPTIONMODES* pInArgs, IDARG_OUT_GETDEFAULTDESCRIPTIONMODES* pOutArgs)
{
    // Only called for monitors without description. Every ScreenSplitter
    // monitor has an EDID, but answer sensibly anyway.
    auto* wrapper = WdfObjectGet_MonitorContextWrapper(monitorObject);
    SS_MONITOR_DESC desc{ 1920, 1080, 60, 0 };
    if (wrapper && wrapper->pContext)
    {
        DeviceContext::LookupSlotMode(wrapper->pContext->Slot, desc);
    }

    pOutArgs->DefaultMonitorModeBufferOutputCount = 1;
    pOutArgs->PreferredMonitorModeIdx = 0;
    if (pInArgs->DefaultMonitorModeBufferInputCount == 0)
    {
        return STATUS_SUCCESS;
    }
    pInArgs->pDefaultMonitorModes[0] = CreateMonitorMode(desc.Width, desc.Height, desc.RefreshHz,
                                                         IDDCX_MONITOR_MODE_ORIGIN_DRIVER);
    return STATUS_SUCCESS;
}

NTSTATUS SsMonitorQueryModes(IDDCX_MONITOR monitorObject, const IDARG_IN_QUERYTARGETMODES* pInArgs, IDARG_OUT_QUERYTARGETMODES* pOutArgs)
{
    SS_MONITOR_DESC desc{};
    bool found = false;

    auto* wrapper = WdfObjectGet_MonitorContextWrapper(monitorObject);
    if (wrapper && wrapper->pContext)
    {
        found = DeviceContext::LookupSlotMode(wrapper->pContext->Slot, desc);
    }
    if (!found)
    {
        UINT slot = 0;
        found = TryGetSlotFromEdid(pInArgs->MonitorDescription.pData, pInArgs->MonitorDescription.DataSize, slot) &&
                DeviceContext::LookupSlotMode(slot, desc);
    }
    if (!found)
    {
        RecordError(SS_STAGE_QUERY_MODES, STATUS_INVALID_PARAMETER, 0);
        return STATUS_INVALID_PARAMETER;
    }

    pOutArgs->TargetModeBufferOutputCount = 1;
    if (pInArgs->TargetModeBufferInputCount >= 1)
    {
        pInArgs->pTargetModes[0] = CreateTargetMode(desc.Width, desc.Height, desc.RefreshHz);
    }
    return STATUS_SUCCESS;
}

NTSTATUS SsMonitorAssignSwapChain(IDDCX_MONITOR monitorObject, const IDARG_IN_SETSWAPCHAIN* pInArgs)
{
    auto* wrapper = WdfObjectGet_MonitorContextWrapper(monitorObject);
    if (!wrapper || !wrapper->pContext) return STATUS_INVALID_PARAMETER;
    wrapper->pContext->AssignSwapChain(pInArgs->hSwapChain, pInArgs->RenderAdapterLuid, pInArgs->hNextSurfaceAvailable);
    return STATUS_SUCCESS;
}

NTSTATUS SsMonitorUnassignSwapChain(IDDCX_MONITOR monitorObject)
{
    auto* wrapper = WdfObjectGet_MonitorContextWrapper(monitorObject);
    if (wrapper && wrapper->pContext)
    {
        wrapper->pContext->UnassignSwapChain();
    }
    return STATUS_SUCCESS;
}

// ===========================================================================
//  Direct3DDevice
// ===========================================================================
Direct3DDevice::Direct3DDevice(LUID adapterLuid) : AdapterLuid(adapterLuid) {}

HRESULT Direct3DDevice::Init()
{
    FailedStep = 1;
    HRESULT hr = CreateDXGIFactory2(0, IID_PPV_ARGS(&DxgiFactory));
    if (FAILED(hr)) return hr;

    FailedStep = 2;
    hr = DxgiFactory->EnumAdapterByLuid(AdapterLuid, IID_PPV_ARGS(&Adapter));
    if (FAILED(hr)) return hr;

    // Several attempts: some GPU drivers reject particular flag / feature
    // level combinations inside the restricted UMDF host process.
    static const D3D_FEATURE_LEVEL levels[] = { D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0,
                                                D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0 };
    struct Attempt { UINT Flags; const D3D_FEATURE_LEVEL* Levels; UINT LevelCount; };
    const Attempt attempts[] = {
        { D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0 },
        { D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_PREVENT_INTERNAL_THREADING_OPTIMIZATIONS, nullptr, 0 },
        { D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, ARRAYSIZE(levels) },
        { 0, nullptr, 0 },
    };
    for (UINT i = 0; i < ARRAYSIZE(attempts); ++i)
    {
        FailedStep = 3 + i;
        Device.Reset();
        DeviceContext.Reset();
        hr = D3D11CreateDevice(Adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr, attempts[i].Flags,
                               attempts[i].Levels, attempts[i].LevelCount, D3D11_SDK_VERSION, &Device, nullptr, &DeviceContext);
        if (SUCCEEDED(hr))
        {
            FailedStep = 0;
            return hr;
        }
        Trace(L"D3D11CreateDevice attempt %u failed 0x%08X", i + 1, hr);
    }

    // Alternative GPU path: Direct3D 12 with the D3D11On12 mapping layer. Some
    // GPU drivers refuse a native D3D11 device inside the UMDF host but accept
    // a D3D12 device. Disabled again if IddCx does not accept such a device.
    if (!g_Disable11On12)
    {
        FailedStep = 10;
        ComPtr<ID3D12Device> d3d12;
        HRESULT hr12 = D3D12CreateDevice(Adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&d3d12));
        g_LastD3D12Result = hr12;
        if (SUCCEEDED(hr12))
        {
            D3D12_COMMAND_QUEUE_DESC qd = {};
            qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
            hr12 = d3d12->CreateCommandQueue(&qd, IID_PPV_ARGS(&Queue12));
            if (SUCCEEDED(hr12))
            {
                IUnknown* queues[] = { Queue12.Get() };
                Device.Reset();
                DeviceContext.Reset();
                hr12 = D3D11On12CreateDevice(d3d12.Get(), D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, queues, 1, 0,
                                             &Device, &DeviceContext, nullptr);
            }
            g_LastD3D12Result = hr12;
            if (SUCCEEDED(hr12))
            {
                Is11On12 = true;
                FailedStep = 0;
                Trace(L"Using D3D11On12 device on the render adapter");
                return hr12;
            }
        }
        Trace(L"D3D12/D3D11On12 path failed 0x%08X", hr12);
    }
    return hr;
}

// ===========================================================================
//  SwapChainProcessor
// ===========================================================================
SwapChainProcessor::SwapChainProcessor(IDDCX_MONITOR monitor, IDDCX_SWAPCHAIN hSwapChain, std::shared_ptr<Direct3DDevice> device, HANDLE newFrameEvent)
    : m_Monitor(monitor), m_hSwapChain(hSwapChain), m_Device(std::move(device)), m_hAvailableBufferEvent(newFrameEvent)
{
    m_hTerminateEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    m_hCursorEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    m_hThread = CreateThread(nullptr, 0, RunThread, this, 0, nullptr);
}

SwapChainProcessor::~SwapChainProcessor()
{
    if (m_hTerminateEvent) SetEvent(m_hTerminateEvent);
    if (m_hThread)
    {
        WaitForSingleObject(m_hThread, INFINITE);
        CloseHandle(m_hThread);
    }
    if (m_hTerminateEvent) CloseHandle(m_hTerminateEvent);
    if (m_hCursorEvent) CloseHandle(m_hCursorEvent);
}

DWORD CALLBACK SwapChainProcessor::RunThread(LPVOID argument)
{
    static_cast<SwapChainProcessor*>(argument)->Run();
    return 0;
}

void SwapChainProcessor::Run()
{
    // Ask MMCSS to prioritize this thread (low latency frame pacing).
    DWORD taskIndex = 0;
    HANDLE avTask = AvSetMmThreadCharacteristicsW(L"Distribution", &taskIndex);

    RunCore();

    // The swap chain object must be deleted when processing stops so the OS
    // can create a new one (e.g. after a device lost).
    WdfObjectDelete((WDFOBJECT)m_hSwapChain);
    m_hSwapChain = nullptr;

    if (avTask) AvRevertMmThreadCharacteristics(avTask);
}

void SwapChainProcessor::RunCore()
{
    ComPtr<IDXGIDevice> dxgiDevice;
    HRESULT hr = m_Device->Device.As(&dxgiDevice);
    if (FAILED(hr))
    {
        if (m_Device->Is11On12) g_Disable11On12 = true;
        return;
    }

    IDARG_IN_SWAPCHAINSETDEVICE setDevice = {};
    setDevice.pDevice = dxgiDevice.Get();
    hr = IddCxSwapChainSetDevice(m_hSwapChain, &setDevice);
    if (FAILED(hr))
    {
        Trace(L"IddCxSwapChainSetDevice failed 0x%08X", hr);
        RecordError(SS_STAGE_SET_DEVICE, hr, m_Device->Is11On12 ? 1u : 0u);
        // IddCx did not accept the D3D11On12 device: never try that path again,
        // the next attempts fall back to software rendering.
        if (m_Device->Is11On12 && hr != DXGI_ERROR_ACCESS_LOST) g_Disable11On12 = true;
        return;
    }
    if (m_Device->Is11On12) g_Using11On12 = true;

    // Declare a hardware cursor: the OS then no longer draws the mouse pointer
    // into the frames. The compositor draws it itself at the live position,
    // which removes a whole pipeline of latency from mouse movement.
    bool hwCursor = false;
    if (m_hCursorEvent)
    {
        IDARG_IN_SETUP_HWCURSOR cursor = {};
        cursor.CursorInfo.Size = sizeof(cursor.CursorInfo);
        cursor.CursorInfo.ColorXorCursorSupport = IDDCX_XOR_CURSOR_SUPPORT_FULL;
        cursor.CursorInfo.AlphaCursorSupport = TRUE;
        cursor.CursorInfo.MaxX = kMaxCursorSize;
        cursor.CursorInfo.MaxY = kMaxCursorSize;
        cursor.hNewCursorDataAvailable = m_hCursorEvent;
        hr = IddCxMonitorSetupHardwareCursor(m_Monitor, &cursor);
        hwCursor = SUCCEEDED(hr);
        if (!hwCursor) Trace(L"IddCxMonitorSetupHardwareCursor failed 0x%08X", hr);
    }
    std::vector<BYTE> cursorShape(hwCursor ? kMaxCursorSize * kMaxCursorSize * 4 : 0);
    DWORD lastShapeId = 0;

    for (;;)
    {
        ComPtr<IDXGIResource> acquiredBuffer;
        IDARG_OUT_RELEASEANDACQUIREBUFFER buffer = {};
        hr = IddCxSwapChainReleaseAndAcquireBuffer(m_hSwapChain, &buffer);

        if (hr == E_PENDING)
        {
            HANDLE waitHandles[] = { m_hAvailableBufferEvent, m_hTerminateEvent, m_hCursorEvent };
            DWORD count = hwCursor ? 3 : 2;
            DWORD wait = WaitForMultipleObjects(count, waitHandles, FALSE, 16);
            if (wait == WAIT_OBJECT_0 + 2)
            {
                // Drain cursor updates (the compositor reads the cursor itself).
                IDARG_IN_QUERY_HWCURSOR in = {};
                in.LastShapeId = lastShapeId;
                in.ShapeBufferSizeInBytes = (UINT)cursorShape.size();
                in.pShapeBuffer = cursorShape.data();
                IDARG_OUT_QUERY_HWCURSOR out = {};
                if (SUCCEEDED(IddCxMonitorQueryHardwareCursor(m_Monitor, &in, &out)) && out.IsCursorShapeUpdated)
                    lastShapeId = out.CursorShapeInfo.ShapeId;
                continue;
            }
            if (wait == WAIT_OBJECT_0 || wait == WAIT_TIMEOUT)
            {
                continue;
            }
            break; // terminate event or error
        }
        else if (SUCCEEDED(hr))
        {
            // Take ownership so the reference is released after this frame.
            acquiredBuffer.Attach(buffer.MetaData.pSurface);

            // Pixels are captured by the compositor via Desktop Duplication.
            acquiredBuffer.Reset();

            hr = IddCxSwapChainFinishedProcessingFrame(m_hSwapChain);
            if (FAILED(hr)) break;

            if (WaitForSingleObject(m_hTerminateEvent, 0) == WAIT_OBJECT_0) break;
        }
        else
        {
            // Swap chain abandoned (mode change, device lost, ...). The OS will
            // assign a new swap chain.
            break;
        }
    }
}

// ===========================================================================
//  MonitorContext
// ===========================================================================
MonitorContext::MonitorContext(IDDCX_MONITOR monitor, UINT slot) : Slot(slot), m_Monitor(monitor) {}

MonitorContext::~MonitorContext()
{
    m_ProcessingThread.reset();
    if (auto* ctx = DeviceContext::Instance())
    {
        ctx->OnMonitorDestroyed(Slot);
    }
}

void MonitorContext::AssignSwapChain(IDDCX_SWAPCHAIN swapChain, LUID renderAdapter, HANDLE newFrameEvent)
{
    m_ProcessingThread.reset();

    m_RenderAdapter = renderAdapter;
    ++m_AssignCount;

    auto device = std::make_shared<Direct3DDevice>(renderAdapter);
    HRESULT hr = device->Init();
    m_LastResult = hr;
    if (FAILED(hr))
    {
        // detail = (failed step << 16) | slot
        RecordError(SS_STAGE_D3D_DEVICE, hr, (device->FailedStep << 16) | Slot);

        // Some GPU drivers refuse to create a D3D device inside the UMDF host
        // process. After repeated failures switch the virtual monitors to the
        // Microsoft software renderer (WARP) so they still work.
        if (auto* ctx = DeviceContext::Instance())
        {
            ctx->OnRenderDeviceFailure(renderAdapter);
        }

        // Deleting the swap chain makes the OS retry with a new one.
        WdfObjectDelete((WDFOBJECT)swapChain);
        m_SwapChainActive = false;
        return;
    }

    m_ProcessingThread.reset(new SwapChainProcessor(m_Monitor, swapChain, device, newFrameEvent));
    m_SwapChainActive = true;
    Trace(L"Slot %u: swap chain assigned", Slot);
}

void MonitorContext::UnassignSwapChain()
{
    m_ProcessingThread.reset();
    m_SwapChainActive = false;
    Trace(L"Slot %u: swap chain unassigned", Slot);
}

// ===========================================================================
//  DeviceContext
// ===========================================================================
DeviceContext::DeviceContext(WDFDEVICE device) : m_WdfDevice(device)
{
    s_Instance = this;
    m_LastHeartbeat = GetTickCount64();
}

DeviceContext::~DeviceContext()
{
    s_Instance = nullptr;
}

NTSTATUS DeviceContext::InitAdapter()
{
    if (m_Adapter != nullptr)
    {
        return STATUS_SUCCESS; // D0 re-entry after power transition
    }

    IDDCX_ADAPTER_CAPS caps = {};
    caps.Size = sizeof(caps);
    caps.Flags = IDDCX_ADAPTER_FLAGS_NONE;
    caps.MaxMonitorsSupported = SS_MAX_MONITORS;

    caps.EndPointDiagnostics.Size = sizeof(caps.EndPointDiagnostics);
    caps.EndPointDiagnostics.GammaSupport = IDDCX_FEATURE_IMPLEMENTATION_NONE;
    caps.EndPointDiagnostics.TransmissionType = IDDCX_TRANSMISSION_TYPE_OTHER;
    caps.EndPointDiagnostics.pEndPointFriendlyName = L"ScreenSplitter Virtual Display";
    caps.EndPointDiagnostics.pEndPointManufacturerName = L"ScreenSplitter";
    caps.EndPointDiagnostics.pEndPointModelName = L"ScreenSplitter IDD";

    IDDCX_ENDPOINT_VERSION version = {};
    version.Size = sizeof(version);
    version.MajorVer = SS_DRIVER_VERSION_MAJOR;
    version.MinorVer = SS_DRIVER_VERSION_MINOR;
    version.Build = SS_DRIVER_VERSION_PATCH;
    caps.EndPointDiagnostics.pFirmwareVersion = &version;
    caps.EndPointDiagnostics.pHardwareVersion = &version;

    WDF_OBJECT_ATTRIBUTES attr;
    WDF_OBJECT_ATTRIBUTES_INIT(&attr);

    IDARG_IN_ADAPTER_INIT adapterInit = {};
    adapterInit.WdfDevice = m_WdfDevice;
    adapterInit.pCaps = &caps;
    adapterInit.ObjectAttributes = &attr;

    IDARG_OUT_ADAPTER_INIT adapterInitOut = {};
    NTSTATUS status = IddCxAdapterInitAsync(&adapterInit, &adapterInitOut);
    if (NT_SUCCESS(status))
    {
        m_Adapter = adapterInitOut.AdapterObject;
    }
    Trace(L"IddCxAdapterInitAsync status=0x%08X", status);
    return status;
}

void DeviceContext::OnAdapterInitFinished(NTSTATUS status)
{
    Trace(L"Adapter init finished status=0x%08X", status);
    if (!NT_SUCCESS(status)) RecordError(SS_STAGE_ADAPTER_INIT, status, 0);
    m_AdapterReady = NT_SUCCESS(status);
}

bool DeviceContext::LookupSlotMode(UINT slot, SS_MONITOR_DESC& desc)
{
    if (slot >= SS_MAX_MONITORS) return false;
    AcquireSRWLockShared(&g_ModeTable.Lock);
    desc = g_ModeTable.Modes[slot];
    ReleaseSRWLockShared(&g_ModeTable.Lock);
    return desc.Width != 0 && desc.Height != 0;
}

static bool IsValidDesc(const SS_MONITOR_DESC& d)
{
    return d.Width >= SS_MIN_DIMENSION && d.Width <= SS_MAX_DIMENSION &&
           d.Height >= SS_MIN_DIMENSION && d.Height <= SS_MAX_DIMENSION &&
           d.RefreshHz >= SS_MIN_REFRESH && d.RefreshHz <= SS_MAX_REFRESH;
}

NTSTATUS DeviceContext::SetMonitors(const SS_SET_MONITORS_INPUT& input)
{
    if (input.ProtocolVersion != SS_PROTOCOL_VERSION)
    {
        RecordError(SS_STAGE_VALIDATE, STATUS_REVISION_MISMATCH, 0);
        return STATUS_REVISION_MISMATCH;
    }
    if (input.MonitorCount > SS_MAX_MONITORS)
    {
        RecordError(SS_STAGE_VALIDATE, STATUS_INVALID_PARAMETER, input.MonitorCount);
        return STATUS_INVALID_PARAMETER;
    }
    for (UINT i = 0; i < input.MonitorCount; ++i)
    {
        if (!IsValidDesc(input.Monitors[i]))
        {
            RecordError(SS_STAGE_VALIDATE, STATUS_INVALID_PARAMETER, i);
            return STATUS_INVALID_PARAMETER;
        }
    }
    if (!m_AdapterReady) return STATUS_DEVICE_NOT_READY;

    std::lock_guard<std::mutex> lock(m_OpLock);

    m_LastHeartbeat = GetTickCount64();
    m_WatchdogEnabled = input.EnableWatchdog != 0 && input.MonitorCount > 0;

    NTSTATUS result = STATUS_SUCCESS;
    for (UINT slot = 0; slot < SS_MAX_MONITORS; ++slot)
    {
        SlotState& s = m_Slots[slot];
        const bool wanted = slot < input.MonitorCount;

        if (s.Present)
        {
            const bool same = wanted &&
                s.Desc.Width == input.Monitors[slot].Width &&
                s.Desc.Height == input.Monitors[slot].Height &&
                s.Desc.RefreshHz == input.Monitors[slot].RefreshHz;
            if (same) continue;           // keep monitor untouched (no flicker)
            RemoveMonitorInSlot(slot);
        }

        if (wanted)
        {
            NTSTATUS st = CreateMonitorInSlot(slot, input.Monitors[slot]);
            if (!NT_SUCCESS(st)) result = st;
        }
    }

    if (!NT_SUCCESS(result))
    {
        // Never leave a half configured state behind.
        RemoveAllMonitors();
        m_WatchdogEnabled = false;
    }
    Trace(L"SetMonitors count=%u watchdog=%u result=0x%08X", input.MonitorCount, input.EnableWatchdog, result);
    return result;
}

NTSTATUS DeviceContext::CreateMonitorInSlot(UINT slot, const SS_MONITOR_DESC& desc)
{
    // Publish the mode before the OS starts asking for it.
    AcquireSRWLockExclusive(&g_ModeTable.Lock);
    g_ModeTable.Modes[slot] = desc;
    ReleaseSRWLockExclusive(&g_ModeTable.Lock);

    BYTE edid[EdidSize];
    BuildEdid(slot, desc, edid);

    WDF_OBJECT_ATTRIBUTES attr;
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attr, MonitorContextWrapper);
    attr.EvtCleanupCallback = [](WDFOBJECT object)
    {
        auto* wrapper = WdfObjectGet_MonitorContextWrapper(object);
        if (wrapper) wrapper->Cleanup();
    };

    IDDCX_MONITOR_INFO info = {};
    info.Size = sizeof(info);
    info.MonitorType = DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL;
    info.ConnectorIndex = slot;
    info.MonitorDescription.Size = sizeof(info.MonitorDescription);
    info.MonitorDescription.Type = IDDCX_MONITOR_DESCRIPTION_TYPE_EDID;
    info.MonitorDescription.DataSize = EdidSize;
    info.MonitorDescription.pData = edid;

    // Stable container id per slot: {5353xxxx-...}
    info.MonitorContainerId = { 0x53535000u + slot, 0x5353, 0x4D4F, { 0x4E, 0x49, 0x54, 0x4F, 0x52, 0x00, 0x00, (BYTE)slot } };

    IDARG_IN_MONITORCREATE create = {};
    create.ObjectAttributes = &attr;
    create.pMonitorInfo = &info;

    IDARG_OUT_MONITORCREATE createOut = {};
    NTSTATUS status = IddCxMonitorCreate(m_Adapter, &create, &createOut);
    if (!NT_SUCCESS(status))
    {
        RecordError(SS_STAGE_MONITOR_CREATE, status, slot);
        return status;
    }

    auto* wrapper = WdfObjectGet_MonitorContextWrapper(createOut.MonitorObject);
    wrapper->pContext = new (std::nothrow) MonitorContext(createOut.MonitorObject, slot);
    if (!wrapper->pContext)
    {
        WdfObjectDelete(createOut.MonitorObject);
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    SlotState& s = m_Slots[slot];
    s.Desc = desc;
    s.Monitor = createOut.MonitorObject;
    s.Present = true;

    IDARG_OUT_MONITORARRIVAL arrival = {};
    status = IddCxMonitorArrival(createOut.MonitorObject, &arrival);
    if (!NT_SUCCESS(status))
    {
        RecordError(SS_STAGE_MONITOR_ARRIVAL, status, slot);
        s.Present = false;
        s.Monitor = nullptr;
        WdfObjectDelete(createOut.MonitorObject);
        return status;
    }

    s.OsTargetId = arrival.OsTargetId;
    s.OsAdapterLuid = arrival.OsAdapterLuid;
    Trace(L"Slot %u: monitor %ux%u@%u arrived, target %u", slot, desc.Width, desc.Height, desc.RefreshHz, arrival.OsTargetId);
    return STATUS_SUCCESS;
}

void DeviceContext::RemoveMonitorInSlot(UINT slot)
{
    SlotState& s = m_Slots[slot];
    if (!s.Present) return;

    IDDCX_MONITOR monitor = s.Monitor;
    s.Present = false;
    s.Monitor = nullptr;

    NTSTATUS status = IddCxMonitorDeparture(monitor);
    Trace(L"Slot %u: departure status=0x%08X", slot, status);

    AcquireSRWLockExclusive(&g_ModeTable.Lock);
    g_ModeTable.Modes[slot] = {};
    ReleaseSRWLockExclusive(&g_ModeTable.Lock);
}

void DeviceContext::RemoveAllMonitors()
{
    for (UINT slot = 0; slot < SS_MAX_MONITORS; ++slot)
    {
        RemoveMonitorInSlot(slot);
    }
}

void DeviceContext::OnMonitorDestroyed(UINT slot)
{
    UNREFERENCED_PARAMETER(slot);
    // The WDF object is gone; SlotState was already cleared in RemoveMonitorInSlot.
}

NTSTATUS DeviceContext::SetRenderAdapter(const SS_RENDER_ADAPTER_INPUT& input)
{
    if (input.ProtocolVersion != SS_PROTOCOL_VERSION) return STATUS_REVISION_MISMATCH;
    if (!m_Adapter) return STATUS_DEVICE_NOT_READY;

    IDARG_IN_ADAPTERSETRENDERADAPTER args = {};
    args.PreferredRenderAdapter.LowPart = input.LowPart;
    args.PreferredRenderAdapter.HighPart = input.HighPart;
    IddCxAdapterSetRenderAdapter(m_Adapter, &args);
    Trace(L"Preferred render adapter set to %08X:%08X", input.HighPart, input.LowPart);
    return STATUS_SUCCESS;
}

void DeviceContext::OnRenderDeviceFailure(LUID failedAdapter)
{
    if (m_SoftwareFallback) return;
    if (++m_RenderFailures < 3 || !m_Adapter) return;

    ComPtr<IDXGIFactory4> factory;
    ComPtr<IDXGIAdapter1> warp;
    if (FAILED(CreateDXGIFactory2(0, IID_PPV_ARGS(&factory))) || FAILED(factory->EnumWarpAdapter(IID_PPV_ARGS(&warp)))) return;

    DXGI_ADAPTER_DESC1 desc{};
    warp->GetDesc1(&desc);
    if (desc.AdapterLuid.LowPart == failedAdapter.LowPart && desc.AdapterLuid.HighPart == failedAdapter.HighPart) return;

    IDARG_IN_ADAPTERSETRENDERADAPTER args = {};
    args.PreferredRenderAdapter = desc.AdapterLuid;
    IddCxAdapterSetRenderAdapter(m_Adapter, &args);
    m_SoftwareFallback = true;
    Trace(L"GPU %08X:%08X refused device creation - falling back to software rendering (WARP %08X:%08X)",
          failedAdapter.HighPart, failedAdapter.LowPart, desc.AdapterLuid.HighPart, desc.AdapterLuid.LowPart);
}

void DeviceContext::Heartbeat()
{
    m_LastHeartbeat = GetTickCount64();
}

void DeviceContext::OnWatchdogTick()
{
    if (!m_WatchdogEnabled) return;

    const ULONGLONG elapsed = GetTickCount64() - m_LastHeartbeat.load();
    if (elapsed < SS_WATCHDOG_TIMEOUT_SECONDS * 1000ULL) return;

    // Don't block the timer callback if an operation is in progress.
    std::unique_lock<std::mutex> lock(m_OpLock, std::try_to_lock);
    if (!lock.owns_lock()) return;

    Trace(L"Watchdog expired after %llu ms - removing all virtual monitors", elapsed);
    RemoveAllMonitors();
    m_WatchdogEnabled = false;
}

void DeviceContext::FillStatus(SS_STATUS_OUTPUT& out)
{
    memset(&out, 0, sizeof(out));
    out.ProtocolVersion = SS_PROTOCOL_VERSION;
    out.DriverVersionMajor = SS_DRIVER_VERSION_MAJOR;
    out.DriverVersionMinor = SS_DRIVER_VERSION_MINOR;
    out.DriverVersionPatch = SS_DRIVER_VERSION_PATCH;
    out.AdapterReady = m_AdapterReady ? 1 : 0;
    out.WatchdogEnabled = m_WatchdogEnabled ? 1 : 0;
    out.LastErrorStage = g_LastErrorStage;
    out.LastErrorStatus = g_LastErrorStatus;
    out.LastErrorSlot = g_LastErrorSlot;
    out.BuildStamp = SS_DRIVER_BUILD;
    out.SoftwareRendering = m_SoftwareFallback ? 1 : 0;
    out.D3D12Result = g_LastD3D12Result;
    out.HostMemoryLimitMb = QueryJobMemoryLimitMb();
    out.Using11On12 = g_Using11On12 ? 1 : 0;

    std::lock_guard<std::mutex> lock(m_OpLock);
    UINT count = 0;
    for (UINT slot = 0; slot < SS_MAX_MONITORS; ++slot)
    {
        const SlotState& s = m_Slots[slot];
        if (!s.Present) continue;
        SS_MONITOR_STATUS& m = out.Monitors[count++];
        m.Width = s.Desc.Width;
        m.Height = s.Desc.Height;
        m.RefreshHz = s.Desc.RefreshHz;
        m.OsTargetId = s.OsTargetId;
        m.AdapterLuidLow = s.OsAdapterLuid.LowPart;
        m.AdapterLuidHigh = s.OsAdapterLuid.HighPart;
        auto* wrapper = WdfObjectGet_MonitorContextWrapper(s.Monitor);
        if (wrapper && wrapper->pContext)
        {
            auto* mc = wrapper->pContext;
            m.SwapChainActive = mc->IsSwapChainActive() ? 1 : 0;
            m.RenderLuidLow = mc->RenderAdapter().LowPart;
            m.RenderLuidHigh = mc->RenderAdapter().HighPart;
            m.AssignCount = mc->AssignCount();
            m.LastResult = mc->LastResult();
        }
    }
    out.MonitorCount = count;
}
