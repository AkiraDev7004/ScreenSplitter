// ============================================================================
//  ScreenSplitterCompositor.exe
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Started by the ScreenSplitter service in the active console session
//  (normally as SYSTEM so that the login screen, lock screen and UAC prompts
//  are composited too).
//
//  Modes:
//    --run <plan.txt>        apply the layout and composite until stopped
//    --snapshot <file>       save the current display configuration
//    --restore <file>        restore a saved display configuration
//    --probe                 log adapters/outputs/topology (diagnostics)
//
//  The compositor:
//    * arranges the virtual monitors with SetDisplayConfig exactly as drawn,
//    * covers the physical display with a borderless topmost window and copies
//      the frames of all virtual monitors (DXGI Desktop Duplication) into it,
//    * keeps the mouse out of the physical display area and inside of games,
//    * moves windows that end up on the physical display back to the virtual
//      monitors (Guards.cpp),
//    * follows desktop switches (Winlogon / UAC secure desktop / Default),
//    * exits with ExitEmergency when Ctrl+Alt+Shift+F12 is pressed.
// ============================================================================
#include "Common.h"
#include "Plan.h"
#include "Topology.h"
#include "Renderer.h"
#include "Guards.h"
#include <dwmapi.h>
#include <shellapi.h>
#include <avrt.h>
#include <cstdio>

#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "avrt.lib")

using namespace ss;

namespace
{
    constexpr int kHotkeyId = 0x5353;
    constexpr wchar_t kWindowClass[] = L"ScreenSplitterCompositorWindow";

    bool g_displayChanged = false;
    bool g_emergency = false;

    LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
    {
        switch (msg)
        {
        case WM_MOUSEACTIVATE:
            return MA_NOACTIVATE;
        case WM_DISPLAYCHANGE:
            g_displayChanged = true;
            return 0;
        case WM_HOTKEY:
            if (wp == kHotkeyId)
            {
                SS_WARN(L"Emergency hotkey pressed");
                g_emergency = true;
            }
            return 0;
        case WM_CLOSE:
            return 0; // only the service may stop us
        case WM_ERASEBKGND:
            return 1;
        default:
            return DefWindowProcW(hwnd, msg, wp, lp);
        }
    }

    std::wstring InputDesktopName()
    {
        HDESK desk = OpenInputDesktop(0, FALSE, DESKTOP_READOBJECTS);
        if (!desk) return L"";
        wchar_t name[256] = {};
        DWORD needed = 0;
        GetUserObjectInformationW(desk, UOI_NAME, name, sizeof(name), &needed);
        CloseDesktop(desk);
        return name;
    }

    bool SwitchToInputDesktop()
    {
        HDESK desk = OpenInputDesktop(0, FALSE, GENERIC_ALL);
        if (!desk)
        {
            SS_WARN(L"OpenInputDesktop failed: %lu", GetLastError());
            return false;
        }
        if (!SetThreadDesktop(desk))
        {
            SS_WARN(L"SetThreadDesktop failed: %lu", GetLastError());
            CloseDesktop(desk);
            return false;
        }
        // The previous desktop handle is intentionally leaked (closing the
        // thread's own desktop is not allowed); handles are few and short lived.
        return true;
    }

    HWND CreateCompositorWindow(const RECT& r)
    {
        static bool registered = false;
        if (!registered)
        {
            WNDCLASSEXW wc = { sizeof(wc) };
            wc.lpfnWndProc = WndProc;
            wc.hInstance = GetModuleHandleW(nullptr);
            wc.hCursor = nullptr;
            wc.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH);
            wc.lpszClassName = kWindowClass;
            registered = RegisterClassExW(&wc) != 0 || GetLastError() == ERROR_CLASS_ALREADY_EXISTS;
        }
        HWND hwnd = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP,
                                    kWindowClass, L"ScreenSplitter Compositor", WS_POPUP,
                                    r.left, r.top, r.right - r.left, r.bottom - r.top,
                                    nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
        if (hwnd)
        {
            // Not shown in Alt+Tab / peek; never steals focus.
            BOOL exclude = TRUE;
            DwmSetWindowAttribute(hwnd, DWMWA_EXCLUDED_FROM_PEEK, &exclude, sizeof(exclude));
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        }
        return hwnd;
    }

    // Re-asserts the topmost position only if another window really covers us.
    // Doing it unconditionally forces a z-order change in DWM every second.
    void KeepOnTop(HWND self, const RECT& target)
    {
        for (HWND w = GetWindow(self, GW_HWNDPREV); w; w = GetWindow(w, GW_HWNDPREV))
        {
            RECT r{}, overlap{};
            BOOL cloaked = FALSE;
            if (!IsWindowVisible(w) || !GetWindowRect(w, &r) || !IntersectRect(&overlap, &r, &target)) continue;
            DwmGetWindowAttribute(w, DWMWA_CLOAKED, &cloaked, sizeof(cloaked));
            if (cloaked) continue;
            SetWindowPos(self, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            return;
        }
    }

    ULONGLONG LastWrite(const std::wstring& file)
    {
        WIN32_FILE_ATTRIBUTE_DATA d{};
        if (!GetFileAttributesExW(file.c_str(), GetFileExInfoStandard, &d)) return 0;
        return ((ULONGLONG)d.ftLastWriteTime.dwHighDateTime << 32) | d.ftLastWriteTime.dwLowDateTime;
    }

    // ---------------------------------------------------------------- probe
    int RunProbe()
    {
        LogTopology(L"Probe");
        ComPtr<IDXGIFactory1> factory;
        CreateDXGIFactory1(IID_PPV_ARGS(&factory));
        ComPtr<IDXGIAdapter1> adapter;
        for (UINT i = 0; factory && factory->EnumAdapters1(i, &adapter) != DXGI_ERROR_NOT_FOUND; ++i)
        {
            DXGI_ADAPTER_DESC1 ad{};
            adapter->GetDesc1(&ad);
            SS_INFO(L"Adapter %u: %s LUID %08X:%08X", i, ad.Description, ad.AdapterLuid.HighPart, ad.AdapterLuid.LowPart);
            wprintf(L"Adapter %u: %s LUID %08X:%08X\n", i, ad.Description, ad.AdapterLuid.HighPart, ad.AdapterLuid.LowPart);
            ComPtr<IDXGIOutput> output;
            for (UINT j = 0; adapter->EnumOutputs(j, &output) != DXGI_ERROR_NOT_FOUND; ++j)
            {
                DXGI_OUTPUT_DESC od{};
                output->GetDesc(&od);
                SS_INFO(L"   Output %s (%ld,%ld)-(%ld,%ld)", od.DeviceName, od.DesktopCoordinates.left, od.DesktopCoordinates.top,
                        od.DesktopCoordinates.right, od.DesktopCoordinates.bottom);
                wprintf(L"   Output %s (%ld,%ld)-(%ld,%ld)\n", od.DeviceName, od.DesktopCoordinates.left, od.DesktopCoordinates.top,
                        od.DesktopCoordinates.right, od.DesktopCoordinates.bottom);
                output.Reset();
            }
            adapter.Reset();
        }
        return ExitOk;
    }

    // ------------------------------------------------------------------ run
    int RunCompositor(const std::wstring& planFile)
    {
        Plan plan;
        std::wstring error;
        if (!plan.Load(planFile, error))
        {
            SS_ERROR(L"Plan: %s", error.c_str());
            return ExitConfigError;
        }

        UniqueHandle stopEvent(OpenEventW(SYNCHRONIZE, FALSE, kStopEventName));
        UniqueHandle readyEvent(OpenEventW(EVENT_MODIFY_STATE, FALSE, kReadyEventName));
        UniqueHandle aliveEvent(OpenEventW(EVENT_MODIFY_STATE, FALSE, kAliveEventName));
        if (!stopEvent) SS_WARN(L"Stop event not available - running standalone (stop with the emergency hotkey)");

        // Presentation must not be starved by other programs: high process
        // priority and the MMCSS "DisplayPostProcessing" task for this thread.
        SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS);
        DWORD mmcssIndex = 0;
        HANDLE mmcss = AvSetMmThreadCharacteristicsW(L"DisplayPostProcessing", &mmcssIndex);
        if (!mmcss) SS_WARN(L"MMCSS registration failed: %lu", GetLastError());

        // Topology changes must be made from the input desktop.
        SwitchToInputDesktop();
        std::wstring currentDesktop = InputDesktopName();

        ActiveLayout layout;
        if (!ApplyPlan(plan, layout, error))
        {
            SS_ERROR(L"Applying the layout failed: %s", error.c_str());
            return ExitTopologyFailed;
        }
        if (readyEvent) SetEvent(readyEvent.get());
        SS_INFO(L"Layout active on %s, %zu virtual monitor(s); desktop '%s'",
                layout.TargetGdiName.c_str(), layout.Monitors.size(), currentDesktop.c_str());

        Renderer renderer;
        renderer.SetPicture(plan.Colours);
        HWND window = nullptr;
        bool needInit = true;
        CursorGuard cursor;
        WindowKeeper windows(kWindowClass);
        ULONGLONG lastForegroundCheck = 0;
        ULONGLONG planTime = LastWrite(planFile);
        ULONGLONG lastSecond = 0;
        ULONGLONG lastPlanCheck = 0;
        ULONGLONG lastDesktopCheck = 0;
        ULONGLONG lastPresent = 0;
        // Normal timeouts have ~15.6 ms granularity - far too coarse for 60 fps.
        UniqueHandle pollTimer(CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS));
        int exitCode = ExitOk;
        int initFailures = 0;

        auto teardown = [&]()
        {
            renderer.Shutdown();
            if (window)
            {
                UnregisterHotKey(window, kHotkeyId);
                DestroyWindow(window);
                window = nullptr;
            }
            // Drain pending messages so SetThreadDesktop is allowed.
            MSG msg;
            while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) { TranslateMessage(&msg); DispatchMessageW(&msg); }
        };

        for (;;)
        {
            if (stopEvent && WaitForSingleObject(stopEvent.get(), 0) == WAIT_OBJECT_0)
            {
                SS_INFO(L"Stop requested");
                break;
            }
            if (g_emergency)
            {
                exitCode = ExitEmergency;
                break;
            }

            // ---- follow desktop switches (Default <-> Winlogon / UAC)
            std::wstring desk = currentDesktop;
            if (needInit || GetTickCount64() - lastDesktopCheck >= 50)
            {
                lastDesktopCheck = GetTickCount64();
                desk = InputDesktopName();
            }
            if (desk.empty())
            {
                Sleep(50);
                continue;
            }
            if (_wcsicmp(desk.c_str(), currentDesktop.c_str()) != 0)
            {
                SS_INFO(L"Input desktop changed: '%s' -> '%s'", currentDesktop.c_str(), desk.c_str());
                teardown();
                if (!SwitchToInputDesktop())
                {
                    Sleep(100);
                    continue;
                }
                currentDesktop = desk;
                needInit = true;
            }

            if (g_displayChanged)
            {
                g_displayChanged = false;
                ActiveLayout updated;
                if (ResolveLayout(plan, updated, error))
                {
                    if (!EqualRect(&updated.TargetDesktopRect, &layout.TargetDesktopRect) ||
                        updated.Monitors.size() != layout.Monitors.size())
                    {
                        SS_INFO(L"Display configuration changed - reinitializing");
                        needInit = true;
                    }
                    for (size_t i = 0; i < updated.Monitors.size() && i < layout.Monitors.size(); ++i)
                    {
                        if (!EqualRect(&updated.Monitors[i].DesktopRect, &layout.Monitors[i].DesktopRect) ||
                            updated.Monitors[i].GdiName != layout.Monitors[i].GdiName)
                            needInit = true;
                    }
                    layout = updated;
                }
                else
                {
                    SS_WARN(L"Layout no longer resolvable: %s", error.c_str());
                    needInit = true;
                }
            }

            if (needInit)
            {
                teardown();
                ActiveLayout resolved;
                if (ResolveLayout(plan, resolved, error)) layout = resolved;

                window = CreateCompositorWindow(layout.TargetDesktopRect);
                if (window && renderer.Initialize(layout, window, error))
                {
                    if (!RegisterHotKey(window, kHotkeyId, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_F12))
                        SS_INFO(L"Emergency hotkey already registered by another ScreenSplitter process");
                    needInit = false;
                    initFailures = 0;
                    SS_INFO(L"Compositor initialized on desktop '%s' (%ldx%ld)", currentDesktop.c_str(),
                            layout.TargetDesktopRect.right - layout.TargetDesktopRect.left,
                            layout.TargetDesktopRect.bottom - layout.TargetDesktopRect.top);
                }
                else
                {
                    SS_ERROR(L"Compositor init failed: %s", error.c_str());
                    teardown();
                    if (++initFailures > 30)
                    {
                        exitCode = ExitFatal;
                        break;
                    }
                    Sleep(1000);
                    continue;
                }
            }

            // ---- messages
            MSG msg;
            while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE))
            {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }

            // ---- frame (blocks on vsync when presenting)
            bool presented = false;
            if (!renderer.RenderFrame(&presented))
            {
                needInit = true;
                Sleep(100);
                continue;
            }
            if (presented)
            {
                lastPresent = GetTickCount64();
            }
            else
            {
                // Nothing changed: look again very soon while the desktop is active,
                // less often once it has been idle for a second.
                LARGE_INTEGER due;
                due.QuadPart = GetTickCount64() - lastPresent < 1000 ? -15000 : -60000; // 1.5 ms / 6 ms
                HANDLE waits[1] = { pollTimer.get() };
                const bool armed = pollTimer && SetWaitableTimer(pollTimer.get(), &due, 0, nullptr, nullptr, FALSE);
                MsgWaitForMultipleObjects(armed ? 1 : 0, waits, FALSE, armed ? 50 : 1, QS_ALLINPUT);
            }

            // The UAC prompt and the lock screen belong to Windows alone.
            const bool userDesktop = _wcsicmp(currentDesktop.c_str(), L"Default") == 0;
            cursor.Update(layout, plan.LockCursor && userDesktop);

            ULONGLONG now = GetTickCount64();
            if (userDesktop && now - lastForegroundCheck >= 100)
            {
                lastForegroundCheck = now;
                windows.CheckForeground(layout);
            }
            if (now - lastSecond >= 1000)
            {
                lastSecond = now;
                if (aliveEvent) SetEvent(aliveEvent.get());
                if (userDesktop) windows.Scan(layout);
                KeepOnTop(window, layout.TargetDesktopRect);

            }
            if (now - lastPlanCheck >= 100)
            {
                lastPlanCheck = now;

                // The service rewrites the file when the user changes a setting.
                Plan changed;
                std::wstring ignored;
                const ULONGLONG written = LastWrite(planFile);
                if (written != planTime && changed.Load(planFile, ignored))
                {
                    planTime = written;
                    renderer.SetPicture(changed.Colours);
                    if (plan.LockCursor != changed.LockCursor)
                        SS_INFO(L"Hold the pointer in games: %s", changed.LockCursor ? L"on" : L"off");
                    plan.LockCursor = changed.LockCursor;
                }
            }
        }

        teardown();
        cursor.Release();
        SS_INFO(L"Compositor exiting with code %d", exitCode);
        return exitCode;
    }
}

int wmain(int argc, wchar_t** argv)
{
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    LogInit(L"Compositor");

    if (argc >= 2) SS_INFO(L"ScreenSplitterCompositor 1.4.0 started: %s (PID %lu)", argv[1], GetCurrentProcessId());

    if (argc == 3 && _wcsicmp(argv[1], L"--run") == 0) return RunCompositor(argv[2]);
    if (argc == 3 && _wcsicmp(argv[1], L"--snapshot") == 0) return SaveSnapshot(argv[2]) ? ExitOk : ExitFatal;
    if (argc == 3 && _wcsicmp(argv[1], L"--restore") == 0)
    {
        SwitchToInputDesktop();
        return RestoreSnapshot(argv[2]) ? ExitOk : ExitFatal;
    }
    if (argc == 2 && _wcsicmp(argv[1], L"--probe") == 0) return RunProbe();

    fwprintf(stderr, L"ScreenSplitterCompositor 1.4.0\n"
                     L"  --run <plan.txt> | --snapshot <file> | --restore <file> | --probe\n");
    return ExitUsage;
}
