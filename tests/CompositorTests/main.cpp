// ============================================================================
//  ScreenSplitter compositor tests
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//    (no argument)      calculations only, harmless, runs with every build
//    --live <copy.exe>  opens windows and moves the mouse while a layout is active.
//                       For build servers and test machines, never on a PC in use.
//    --free             the same for a program that is no game (pointer never locked in)
//    --latency <x> <y>  time from a change on the main virtual monitor (at x, y of the
//                       display) until it is on the physical display
//    --colour <x> <y> <r> <g> <b>  a window in RGB(64,128,200) arrives there in this colour
//    --window           helper of --live: one normal window of a program that is no game
// ============================================================================
#include "Placement.h"
#include "Plan.h"
#include <cstdio>
#include <algorithm>
#include <cstdlib>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <fstream>
#include <functional>
#include <string>
#include <thread>

using namespace ss;

namespace
{
    int g_failed = 0;

    void Expect(bool ok, const char* what)
    {
        printf("%s %s\n", ok ? "ok  " : "FAIL", what);
        fflush(stdout);
        if (!ok) ++g_failed;
    }

    bool Same(const RECT& r, LONG left, LONG top, LONG right, LONG bottom)
    {
        return r.left == left && r.top == top && r.right == right && r.bottom == bottom;
    }

    // The layout of the bug report: the physical 4K display lies below the virtual monitors.
    ActiveLayout ReportedLayout()
    {
        ActiveLayout l;
        l.TargetDesktopRect = RECT{ -1000, 1320, 2840, 3480 };
        for (const RECT& r : { RECT{ 0, 0, 1760, 1320 }, RECT{ 0, -840, 1760, 0 }, RECT{ -1000, -840, 0, 1320 }, RECT{ 1760, -840, 2840, 1320 } })
        {
            ActiveMonitor m;
            m.DesktopRect = r;
            m.Plan.Primary = l.Monitors.empty();
            l.Monitors.push_back(m);
        }
        return l;
    }

    void TestCalculations()
    {
        const ActiveLayout l = ReportedLayout();
        const RECT target = l.TargetDesktopRect;
        const RECT primary = l.Monitors[0].DesktopRect;
        const RECT primaryWork{ 0, 0, 1760, 1272 };

        // ---- what went wrong: moved without a new size, the video covered everything
        const RECT moved{ 0, 0, 3840, 2160 };
        Expect(IsOnTarget(l, moved), "a 4K window at (0,0) still belongs to the physical display");
        Expect(IsStretched(l, moved), "a 4K window at (0,0) is stretched across the monitors");
        Expect(IsOnTarget(l, target), "a fullscreen window on the physical display is found");

        const RECT video = PlaceWindow(target, WindowKind::Fullscreen, target, primary, primaryWork);
        Expect(Same(video, 0, 0, 1760, 1320), "a fullscreen video fills exactly one monitor");
        Expect(!IsOnTarget(l, video) && !IsStretched(l, video) && BestMonitor(l, video) == 0, "it then stays on this monitor");

        for (const auto& m : l.Monitors)
            Expect(!IsOnTarget(l, m.DesktopRect) && !IsStretched(l, m.DesktopRect), "a fullscreen window on a virtual monitor is left alone");

        // ---- colours in the plan
        wchar_t folder[MAX_PATH]{};
        GetTempPathW(MAX_PATH, folder);
        const std::wstring file = std::wstring(folder) + L"ScreenSplitter-test-plan.txt";
        const auto load = [&](const char* line)
        {
            std::ofstream(file) << "version 1\ntarget test\n" << line << "\nmonitor 0 1 0 1 0 0 100 100 1\n";
            Plan plan;
            std::wstring error;
            Expect(plan.Load(file, error), "a plan can be read");
            return plan.Colours;
        };
        Expect(load("lockcursor 1").Neutral(), "a plan without colours changes nothing");
        const Picture p = load("picture 60 40 180 70");
        Expect(p.Brightness == 60 && p.Contrast == 40 && p.Gamma == 180 && p.Vibrance == 70, "the colours are read");
        const Picture wrong = load("picture -5 400 0 999");
        Expect(wrong.Brightness == 0 && wrong.Contrast == 100 && wrong.Gamma == 30 && wrong.Vibrance == 100, "wrong colours are limited");
        Expect(load("picture 60").Neutral(), "an incomplete line changes nothing");
        DeleteFileW(file.c_str());

        // ---- maximized and normal windows
        const RECT maximized = PlaceWindow(RECT{ -1008, 1312, 2848, 3440 }, WindowKind::Maximized, RECT{ -1000, 1320, 2840, 3432 }, primary, primaryWork);
        Expect(Same(maximized, -8, -8, 1768, 1280), "a maximized window keeps its frame outside of the work area");
        Expect(!IsOnTarget(l, maximized), "a maximized window leaves the physical display");
        for (const RECT& w : { RECT{ -900, 1400, 100, 2000 }, RECT{ -1000, 1320, 2840, 3400 }, RECT{ 2700, 3300, 3700, 4300 }, RECT{ -1500, 1400, -500, 2000 } })
        {
            const RECT r = PlaceWindow(w, WindowKind::Normal, target, primary, primaryWork);
            Expect(Contains(primaryWork, r) && Area(r) > 0 && !IsOnTarget(l, r), "a normal window fits into its new monitor");
        }
        Expect(Same(PlaceWindow(RECT{ -900, 1400, 100, 2000 }, WindowKind::Normal, target, primary, primaryWork), 100, 80, 1100, 680), "position and size are kept if possible");

        // ---- pointer
        const RECT box = VirtualBounds(l);
        Expect(Same(box, -1000, -840, 2840, 1320), "bounds of all virtual monitors");
        const RECT everything{ -1000, -840, 2840, 3480 };
        Expect(Same(LimitClip(everything, box), -1000, -840, 2840, 1320), "without a game the pointer may go to all virtual monitors");
        Expect(Same(LimitClip(everything, primary), 0, 0, 1760, 1320), "in a game the pointer stays on its monitor");
        Expect(Same(LimitClip(box, primary), 0, 0, 1760, 1320), "our own large rectangle becomes the one of the game");
        const RECT game{ 200, 100, 1000, 700 };
        Expect(EqualRect(&game, &(const RECT&)LimitClip(game, box)) != 0, "a smaller rectangle set by a game stays");
        Expect(Same(LimitClip(RECT{ 0, 0, 1760, 1328 }, box), 0, 0, 1760, 1320), "a game rectangle that sticks out is cut, not replaced");
        Expect(Same(LimitClip(RECT{ 880, 660, 881, 661 }, primary), 880, 660, 881, 661), "a pointer held on one point stays there");
    }

    // ------------------------------------------------------------------- live
    struct TestWindow
    {
        HWND Hwnd = nullptr;
        bool Sticky = false;     // behaves like a browser in fullscreen
        bool HidePointer = false;
        int Moves = 0;
        int Restores = 0;
        int Activations = 0;
    } g_window;

    RECT MonitorRect(HWND hwnd)
    {
        MONITORINFO mi{ sizeof(mi) };
        GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), &mi);
        return mi.rcMonitor;
    }

    LRESULT CALLBACK Proc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
    {
        switch (msg)
        {
        case WM_SETCURSOR:
            SetCursor(g_window.HidePointer ? nullptr : LoadCursorW(nullptr, IDC_ARROW));
            return TRUE;
        case WM_WINDOWPOSCHANGED:
            ++g_window.Moves;
            if (g_window.Sticky) PostMessageW(hwnd, WM_APP, 0, 0);
            break;
        case WM_APP:
        {
            // Browsers fill the monitor to which the window belongs for Windows.
            RECT now{};
            GetWindowRect(hwnd, &now);
            const RECT want = MonitorRect(hwnd);
            if (g_window.Sticky && !EqualRect(&now, &want))
                SetWindowPos(hwnd, nullptr, want.left, want.top, want.right - want.left, want.bottom - want.top, SWP_NOZORDER | SWP_NOACTIVATE);
            return 0;
        }
        case WM_SIZE:
            if (wp == SIZE_RESTORED) ++g_window.Restores;
            break;
        case WM_ACTIVATE:
            if (LOWORD(wp) != WA_INACTIVE) ++g_window.Activations;
            break;
        case WM_CLOSE:
            PostQuitMessage(0);
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    void Pump(DWORD ms, const std::function<bool()>& until = nullptr)
    {
        const ULONGLONG end = GetTickCount64() + ms;
        do
        {
            MSG msg;
            while (GetTickCount64() < end && PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) { TranslateMessage(&msg); DispatchMessageW(&msg); }
            if (until && until()) return;
            MsgWaitForMultipleObjects(0, nullptr, FALSE, 5, QS_ALLINPUT);
        } while (GetTickCount64() < end);
    }

    // The windows of Steam have the class of a game library.
    const wchar_t* ClassNameForTest()
    {
        wchar_t path[1024] = {};
        GetModuleFileNameW(nullptr, path, 1024);
        return wcsstr(path, L"steamwebhelper") ? L"SDL_app" : L"ScreenSplitterTestWindow";
    }

    HWND Open(DWORD style, const RECT& r, const wchar_t* title)
    {
        WNDCLASSW wc{};
        wc.lpfnWndProc = Proc;
        wc.hInstance = GetModuleHandleW(nullptr);
        wc.hbrBackground = (HBRUSH)GetStockObject(WHITE_BRUSH);
        wc.lpszClassName = ClassNameForTest();
        RegisterClassW(&wc);
        g_window = {};
        g_window.Hwnd = CreateWindowExW(0, wc.lpszClassName, title, style | WS_VISIBLE, r.left, r.top, r.right - r.left, r.bottom - r.top,
                                        nullptr, nullptr, wc.hInstance, nullptr);
        SetForegroundWindow(g_window.Hwnd);
        Pump(50);
        return g_window.Hwnd;
    }

    void Close()
    {
        DestroyWindow(g_window.Hwnd);
        Pump(50);
    }

    POINT Pointer() { POINT p{}; GetCursorPos(&p); return p; }

    void PutPointer(const RECT& r) { SetCursorPos((r.left + r.right) / 2, (r.top + r.bottom) / 2); Pump(30); }

    // Fast movement of a real mouse.
    void Flick(LONG dx, LONG dy)
    {
        for (int i = 0; i < 30; ++i)
        {
            INPUT in{};
            in.type = INPUT_MOUSE;
            in.mi.dwFlags = MOUSEEVENTF_MOVE;
            in.mi.dx = dx;
            in.mi.dy = dy;
            SendInput(1, &in, sizeof(in));
            Pump(8);
        }
    }

    bool StaysInside(const RECT& r)
    {
        for (const POINT& d : { POINT{ 300, 0 }, POINT{ -300, 0 }, POINT{ 0, 300 }, POINT{ 0, -300 } })
        {
            PutPointer(r);
            Flick(d.x, d.y);
            const POINT p = Pointer();
            if (!PtInRect(&r, p))
            {
                printf("     pointer escaped to (%ld,%ld)\n", p.x, p.y);
                return false;
            }
        }
        return true;
    }

    int RunLive(const wchar_t* otherProgram)
    {
        HWND compositor = FindWindowW(L"ScreenSplitterCompositorWindow", nullptr);
        RECT target{};
        Expect(compositor && GetWindowRect(compositor, &target), "a layout is active");
        if (g_failed) return 1;
        std::vector<RECT> monitors;
        struct Context { std::vector<RECT>* List; RECT Target; } ctx{ &monitors, target };
        EnumDisplayMonitors(nullptr, nullptr, [](HMONITOR, HDC, LPRECT r, LPARAM lp) -> BOOL
        {
            auto* c = reinterpret_cast<Context*>(lp);
            if (!EqualRect(r, &c->Target)) c->List->push_back(*r);
            return TRUE;
        }, reinterpret_cast<LPARAM>(&ctx));
        printf("     physical (%ld,%ld)-(%ld,%ld)\n", target.left, target.top, target.right, target.bottom);
        for (const RECT& m : monitors) printf("     virtual  (%ld,%ld)-(%ld,%ld)\n", m.left, m.top, m.right, m.bottom);
        Expect(monitors.size() >= 2, "there are at least two virtual monitors");
        if (g_failed) return 1;
        const RECT second = monitors[1];

        auto isOneMonitor = [&](const RECT& r) { for (const RECT& m : monitors) if (EqualRect(&m, &r)) return true; return false; };
        auto windowRect = [] { RECT r{}; GetWindowRect(g_window.Hwnd, &r); return r; };

        // ---- 1. fullscreen video that lands on the physical display
        Open(WS_POPUP, target, L"video");
        g_window.Sticky = true;
        Pump(2500);
        Expect(isOneMonitor(windowRect()), "a fullscreen video fills one virtual monitor");
        g_window.Moves = 0;
        Pump(4000);
        printf("     position changes in 4 s: %d\n", g_window.Moves);
        Expect(g_window.Moves == 0, "and does not jump around afterwards");

        // ---- 2. it returns to the monitor on which it was
        SetWindowPos(g_window.Hwnd, nullptr, second.left, second.top, second.right - second.left, second.bottom - second.top, SWP_NOZORDER);
        Pump(1500);
        g_window.Sticky = false;
        SetWindowPos(g_window.Hwnd, nullptr, target.left, target.top, target.right - target.left, target.bottom - target.top, SWP_NOZORDER);
        Pump(1500);
        const RECT back = windowRect();
        Expect(EqualRect(&back, &second) != 0, "a window goes back to the monitor on which it was last");

        // ---- 3. minimize and restore
        ShowWindow(g_window.Hwnd, SW_MINIMIZE);
        Pump(2500);
        Expect(IsIconic(g_window.Hwnd) != 0, "a minimized video stays minimized");
        ShowWindow(g_window.Hwnd, SW_RESTORE);
        Pump(1500);
        Expect(isOneMonitor(windowRect()), "a restored video fills one virtual monitor");
        Close();

        // ---- 4. maximized window: no restore animation, no stolen focus
        Open(WS_OVERLAPPEDWINDOW | WS_MAXIMIZE, RECT{ target.left + 50, target.top + 50, target.left + 450, target.top + 350 }, L"maximized");
        g_window.Restores = g_window.Activations = 0;
        Pump(2500);
        RECT r = windowRect();
        POINT center{ (r.left + r.right) / 2, (r.top + r.bottom) / 2 };
        Expect(!PtInRect(&target, center) && IsZoomed(g_window.Hwnd), "a maximized window moves and stays maximized");
        Expect(g_window.Restores == 0 && g_window.Activations == 0, "without restoring or activating it");
        Close();

        // ---- a program that is loading does not react for a while
        Open(WS_POPUP, target, L"loading");
        Sleep(2000);
        Pump(20);
        SetWindowPos(g_window.Hwnd, nullptr, target.left, target.top, target.right - target.left, target.bottom - target.top, SWP_NOZORDER);
        Pump(2000);
        Expect(isOneMonitor(windowRect()), "a program that did not react while loading is brought back too");
        Close();

        // ---- 5. games. This program was started from a folder of games.
        const RECT middle{ second.left + 60, second.top + 60, second.left + 60 + (second.right - second.left) / 2, second.top + 60 + (second.bottom - second.top) / 2 };
        Open(WS_POPUP, second, L"game");
        PutPointer(second);
        INPUT click[2]{};
        click[0].type = click[1].type = INPUT_MOUSE;
        click[0].mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
        click[1].mi.dwFlags = MOUSEEVENTF_LEFTUP;
        SendInput(2, click, sizeof(INPUT));
        Pump(300);
        Expect(GetForegroundWindow() == g_window.Hwnd, "the game has the focus");
        Expect(!StaysInside(second), "a game that has not taken hold of the pointer yet does not lock it in");
        PutPointer(second);
        g_window.HidePointer = true;
        Flick(1, 0);
        Expect(StaysInside(second), "fullscreen game with a hidden pointer: the pointer stays inside");
        g_window.HidePointer = false;
        PutPointer(second);
        Flick(1, 0);
        Expect(StaysInside(second), "also in its menu, with a visible pointer");
        ClipCursor(nullptr);
        Pump(100);
        Expect(StaysInside(second), "also after the game gave up its own rectangle");
        Close();

        Open(WS_POPUP, middle, L"windowed game");
        PutPointer(middle);
        SendInput(2, click, sizeof(INPUT));
        g_window.HidePointer = true;
        Flick(1, 0);
        Expect(StaysInside(middle), "game in a window with a hidden pointer: the pointer stays inside");
        g_window.HidePointer = false;
        PutPointer(middle);
        Flick(1, 0);
        Expect(!StaysInside(middle), "with a visible pointer (menu) it can leave the window");

        // ---- 6. the focus goes to another program
        SetWindowPos(g_window.Hwnd, nullptr, second.left, second.top, second.right - second.left, second.bottom - second.top, SWP_NOZORDER);
        Pump(300);
        Expect(StaysInside(second), "the game is fullscreen again and holds the pointer");
        std::wstring command = L"\"" + std::wstring(otherProgram) + L"\" --window";
        STARTUPINFOW si{ sizeof(si) };
        PROCESS_INFORMATION pi{};
        AllowSetForegroundWindow(ASFW_ANY);
        if (CreateProcessW(nullptr, command.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
        {
            Pump(5000, [&] { DWORD pid = 0; GetWindowThreadProcessId(GetForegroundWindow(), &pid); return pid == pi.dwProcessId; });
            Pump(300);
            Expect(GetForegroundWindow() != g_window.Hwnd, "another program has the focus");
            Expect(!StaysInside(second), "then the pointer is free at once");
            TerminateProcess(pi.hProcess, 0);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
        else Expect(false, "start the second program");
        PutPointer(second);
        bool reached = false;
        for (const POINT& d : { POINT{ 0, 300 }, POINT{ 300, 0 }, POINT{ 300, 300 }, POINT{ -300, 300 } })
        {
            PutPointer(second);
            Flick(d.x, d.y);
            reached |= PtInRect(&target, Pointer()) != 0;
        }
        Expect(!reached, "but it never reaches the physical display");
        Close();
        return g_failed ? 1 : 0;
    }
}

// How long does a change on a virtual monitor take until it is on the physical display?
namespace
{
    LONGLONG Ticks() { LARGE_INTEGER t; QueryPerformanceCounter(&t); return t.QuadPart; }

    // One pixel of the physical display, read with Desktop Duplication.
    struct PixelWatch
    {
        ComPtr<ID3D11Device> Device;
        ComPtr<ID3D11DeviceContext> Context;
        ComPtr<IDXGIOutputDuplication> Duplication;
        ComPtr<ID3D11Texture2D> Pixel;

        bool Open(const RECT& display)
        {
            ComPtr<IDXGIFactory1> factory;
            CreateDXGIFactory1(IID_PPV_ARGS(&factory));
            ComPtr<IDXGIAdapter1> adapter;
            for (UINT i = 0; factory->EnumAdapters1(i, &adapter) == S_OK; ++i, adapter.Reset())
            {
                ComPtr<IDXGIOutput> output;
                for (UINT j = 0; adapter->EnumOutputs(j, &output) == S_OK; ++j, output.Reset())
                {
                    DXGI_OUTPUT_DESC d{};
                    output->GetDesc(&d);
                    ComPtr<IDXGIOutput1> output1;
                    if (!EqualRect(&d.DesktopCoordinates, &display) || FAILED(output.As(&output1))) continue;
                    if (FAILED(D3D11CreateDevice(adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &Device, nullptr, &Context))) return false;
                    D3D11_TEXTURE2D_DESC t{ 1, 1, 1, 1, DXGI_FORMAT_B8G8R8A8_UNORM, { 1, 0 }, D3D11_USAGE_STAGING, 0, D3D11_CPU_ACCESS_READ, 0 };
                    return SUCCEEDED(output1->DuplicateOutput(Device.Get(), &Duplication)) && SUCCEEDED(Device->CreateTexture2D(&t, nullptr, &Pixel));
                }
            }
            return false;
        }

        // The colour of the pixel once it has the wanted value, otherwise the last one seen.
        COLORREF Colour(UINT x, UINT y, COLORREF wanted)
        {
            const auto near1 = [](int a, int b) { return std::abs(a - b) <= 2; };
            COLORREF seen = 0;
            for (const ULONGLONG end = GetTickCount64() + 4000; GetTickCount64() < end;)
            {
                DXGI_OUTDUPL_FRAME_INFO info{};
                ComPtr<IDXGIResource> resource;
                ComPtr<ID3D11Texture2D> picture;
                Pump(10);
                if (FAILED(Duplication->AcquireNextFrame(20, &info, &resource))) continue;
                D3D11_MAPPED_SUBRESOURCE m{};
                if (SUCCEEDED(resource.As(&picture)))
                {
                    D3D11_BOX box{ x, y, 0, x + 1, y + 1, 1 };
                    Context->CopySubresourceRegion(Pixel.Get(), 0, 0, 0, 0, picture.Get(), 0, &box);
                    if (SUCCEEDED(Context->Map(Pixel.Get(), 0, D3D11_MAP_READ, 0, &m)))
                    {
                        const BYTE* b = static_cast<const BYTE*>(m.pData);
                        seen = RGB(b[2], b[1], b[0]);
                        Context->Unmap(Pixel.Get(), 0);
                    }
                }
                Duplication->ReleaseFrame();
                if (near1(GetRValue(seen), GetRValue(wanted)) && near1(GetGValue(seen), GetGValue(wanted)) && near1(GetBValue(seen), GetBValue(wanted))) return wanted;
            }
            return seen;
        }

        // Time of the picture in which the pixel has the wanted brightness, 0 after a second.
        LONGLONG WaitFor(bool bright, UINT x, UINT y)
        {
            for (const ULONGLONG end = GetTickCount64() + 1000; GetTickCount64() < end;)
            {
                DXGI_OUTDUPL_FRAME_INFO info{};
                ComPtr<IDXGIResource> resource;
                if (FAILED(Duplication->AcquireNextFrame(20, &info, &resource))) continue;
                bool found = false;
                ComPtr<ID3D11Texture2D> picture;
                if (info.LastPresentTime.QuadPart && SUCCEEDED(resource.As(&picture)))
                {
                    D3D11_BOX box{ x, y, 0, x + 1, y + 1, 1 };
                    Context->CopySubresourceRegion(Pixel.Get(), 0, 0, 0, 0, picture.Get(), 0, &box);
                    D3D11_MAPPED_SUBRESOURCE m{};
                    if (SUCCEEDED(Context->Map(Pixel.Get(), 0, D3D11_MAP_READ, 0, &m)))
                    {
                        found = (static_cast<const BYTE*>(m.pData)[0] > 127) == bright;
                        Context->Unmap(Pixel.Get(), 0);
                    }
                }
                Duplication->ReleaseFrame();
                if (found) return info.LastPresentTime.QuadPart;
            }
            return 0;
        }
    };

    // Other movement on the second monitor, so that the compositor is busy like in daily use.
    void RunLatency(int planX, int planY, bool busy)
    {
        RECT target{};
        HWND compositor = FindWindowW(L"ScreenSplitterCompositorWindow", nullptr);
        Expect(compositor && GetWindowRect(compositor, &target), "a layout is active");
        MONITORINFO mi{ sizeof(mi) };
        GetMonitorInfoW(MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY), &mi);
        const RECT box{ mi.rcMonitor.left + 40, mi.rcMonitor.top + 40, mi.rcMonitor.left + 240, mi.rcMonitor.top + 240 };
        Open(WS_POPUP, box, L"latency");
        SetWindowPos(g_window.Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        HWND other = busy ? CreateWindowExW(WS_EX_TOPMOST | WS_EX_NOACTIVATE, ClassNameForTest(), L"busy", WS_POPUP | WS_VISIBLE, box.left + 400, box.top, 300, 200,
                                            nullptr, nullptr, GetModuleHandleW(nullptr), nullptr) : nullptr;
        volatile bool stop = false;
        std::thread painter([&]
        {
            for (int i = 0; other && !stop; ++i)
            {
                HDC dc = GetDC(other);
                RECT r{ 0, 0, 300, 200 };
                HBRUSH b = CreateSolidBrush(RGB(i * 7 % 255, 80, 80));
                FillRect(dc, &r, b);
                DeleteObject(b);
                ReleaseDC(other, dc);
                Sleep(7);
            }
        });
        PixelWatch watch;
        Expect(watch.Open(target), "the physical display can be read");
        LARGE_INTEGER f;
        QueryPerformanceFrequency(&f);
        std::vector<double> ms;
        srand(1);
        for (int i = 0; !g_failed && i < 121; ++i)
        {
            const bool bright = (i & 1) == 0;
            Pump(60 + rand() % 60);
            HDC dc = GetDC(g_window.Hwnd);
            RECT r{ 0, 0, 200, 200 };
            const LONGLONG start = Ticks();
            FillRect(dc, &r, (HBRUSH)GetStockObject(bright ? WHITE_BRUSH : BLACK_BRUSH));
            GdiFlush();
            ReleaseDC(g_window.Hwnd, dc);
            const LONGLONG seen = watch.WaitFor(bright, (UINT)(planX + 140), (UINT)(planY + 140));
            if (i > 0 && seen) ms.push_back((seen - start) * 1000.0 / f.QuadPart);
        }
        stop = true;
        painter.join();
        std::sort(ms.begin(), ms.end());
        double sum = 0;
        for (double m : ms) sum += m;
        Expect(ms.size() > 100, "nearly every change arrives");
        if (!ms.empty())
            printf("LATENCY %s  average %.1f ms  median %.1f  p90 %.1f  max %.1f  (%zu changes)\n", busy ? "busy " : "quiet", sum / ms.size(), ms[ms.size() / 2],
                   ms[ms.size() * 9 / 10], ms.back(), ms.size());
        if (other) DestroyWindow(other);
        Close();
    }
}

// Is the colour correction of the compositor visible on the physical display?
namespace
{
    void RunColour(int planX, int planY, COLORREF wanted)
    {
        RECT target{};
        HWND compositor = FindWindowW(L"ScreenSplitterCompositorWindow", nullptr);
        Expect(compositor && GetWindowRect(compositor, &target), "a layout is active");
        MONITORINFO mi{ sizeof(mi) };
        GetMonitorInfoW(MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY), &mi);
        Open(WS_POPUP, RECT{ mi.rcMonitor.left + 40, mi.rcMonitor.top + 40, mi.rcMonitor.left + 240, mi.rcMonitor.top + 240 }, L"colour");
        SetWindowPos(g_window.Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        Pump(300);
        HDC dc = GetDC(g_window.Hwnd);
        const RECT r{ 0, 0, 200, 200 };
        HBRUSH brush = CreateSolidBrush(RGB(64, 128, 200));
        FillRect(dc, &r, brush);
        GdiFlush();
        DeleteObject(brush);
        ReleaseDC(g_window.Hwnd, dc);
        PixelWatch watch;
        Expect(watch.Open(target), "the physical display can be read");
        if (!g_failed)
        {
            const COLORREF seen = watch.Colour((UINT)(planX + 140), (UINT)(planY + 140), wanted);
            printf("     wanted %d %d %d, on the display %d %d %d\n", GetRValue(wanted), GetGValue(wanted), GetBValue(wanted), GetRValue(seen), GetGValue(seen), GetBValue(seen));
            Expect(seen == wanted, "the colour on the display is right");
        }
        Close();
    }
}

// Started as a copy that is no game (name of Steam's window program).
namespace
{
    void RunFree()
    {
        const HWND compositor = FindWindowW(L"ScreenSplitterCompositorWindow", nullptr);
        MONITORINFO mi{ sizeof(mi) };
        GetMonitorInfoW(MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY), &mi);
        const RECT main = mi.rcMonitor;
        Expect(compositor != nullptr, "a layout is active");
        const RECT window{ main.left + 100, main.top + 60, main.left + 500, main.top + 260 };
        INPUT click[2]{};
        click[0].type = click[1].type = INPUT_MOUSE;
        click[0].mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
        click[1].mi.dwFlags = MOUSEEVENTF_LEFTUP;
        for (const bool fullscreen : { false, true })
        {
            const RECT& r = fullscreen ? main : window;
            Open(WS_POPUP, r, L"launcher");
            PutPointer(r);
            SendInput(2, click, sizeof(INPUT));
            Pump(200);
            Expect(GetForegroundWindow() == g_window.Hwnd, "the program has the focus");
            g_window.HidePointer = true;
            Flick(1, 0);
            Expect(!StaysInside(r), fullscreen ? "Steam, browsers: the pointer can leave a fullscreen window" : "Steam, browsers: the pointer can leave the window");
            Close();
        }
    }
}

int wmain(int argc, wchar_t** argv)
{
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    if (argc >= 2 && _wcsicmp(argv[1], L"--window") == 0)
    {
        Open(WS_OVERLAPPEDWINDOW, RECT{ 20, 20, 320, 220 }, L"other program");
        Pump(60000);
        return 0;
    }
    if (argc >= 3 && _wcsicmp(argv[1], L"--live") == 0) RunLive(argv[2]);
    else if (argc >= 2 && _wcsicmp(argv[1], L"--free") == 0) RunFree();
    else if (argc >= 4 && _wcsicmp(argv[1], L"--latency") == 0) { RunLatency(_wtoi(argv[2]), _wtoi(argv[3]), false); RunLatency(_wtoi(argv[2]), _wtoi(argv[3]), true); }
    else if (argc >= 7 && _wcsicmp(argv[1], L"--colour") == 0) RunColour(_wtoi(argv[2]), _wtoi(argv[3]), RGB(_wtoi(argv[4]), _wtoi(argv[5]), _wtoi(argv[6])));
    else TestCalculations();
    printf(g_failed ? "%d test(s) failed\n" : "all tests passed\n", g_failed);
    return g_failed ? 1 : 0;
}
