// ============================================================================
//  ScreenSplitter compositor - keeps windows and the pointer off the hidden
//  physical display and holds the pointer in games
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#include "Guards.h"
#include <dwmapi.h>
#include <sddl.h>
#include <cwctype>

#pragma comment(lib, "advapi32.lib")

namespace ss
{
    namespace
    {
        std::wstring ClassName(HWND hwnd)
        {
            wchar_t cls[128] = {};
            GetClassNameW(hwnd, cls, 128);
            return cls;
        }

        bool IsShellClass(const std::wstring& cls)
        {
            return cls == L"Shell_TrayWnd" || cls == L"Shell_SecondaryTrayWnd" || cls == L"Progman" || cls == L"WorkerW";
        }

        bool WorkArea(const RECT& monitorRect, RECT& work)
        {
            HMONITOR monitor = MonitorFromRect(&monitorRect, MONITOR_DEFAULTTONULL);
            MONITORINFO mi{ sizeof(mi) };
            if (!monitor || !GetMonitorInfoW(monitor, &mi)) return false;
            work = mi.rcWork;
            return true;
        }

        std::wstring Lower(std::wstring s)
        {
            for (auto& c : s) c = (wchar_t)std::towlower(c);
            return s;
        }

        std::wstring FileName(const std::wstring& path) { return path.substr(path.find_last_of(L'\\') + 1); }

        std::wstring ProcessPath(DWORD pid)
        {
            // The weakest right there is; also enough for games with anti-cheat.
            UniqueHandle process(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
            wchar_t path[1024] = {};
            DWORD size = 1024;
            return process && QueryFullProcessImageNameW(process.get(), 0, path, &size) ? Lower(path) : L"";
        }

        // The compositor normally runs as SYSTEM, the list of games belongs to the user:
        // the owner of the taskbar is the user of this session.
        HKEY OpenUserKey(const wchar_t* subKey)
        {
            DWORD pid = 0;
            HKEY key = nullptr;
            if (HWND shell = GetShellWindow()) GetWindowThreadProcessId(shell, &pid);
            UniqueHandle process(pid ? OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid) : nullptr);
            HANDLE rawToken = nullptr;
            if (!process || !OpenProcessToken(process.get(), TOKEN_QUERY, &rawToken)) return nullptr;
            UniqueHandle token(rawToken);
            alignas(TOKEN_USER) BYTE buffer[256] = {};
            DWORD size = 0;
            LPWSTR sid = nullptr;
            if (!GetTokenInformation(token.get(), TokenUser, buffer, sizeof(buffer), &size) ||
                !ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buffer)->User.Sid, &sid)) return nullptr;
            const std::wstring path = std::wstring(sid) + L"\\" + subKey;
            LocalFree(sid);
            return RegOpenKeyExW(HKEY_USERS, path.c_str(), 0, KEY_READ, &key) == ERROR_SUCCESS ? key : nullptr;
        }

        // Windows itself keeps a list of the games of a user (Game Bar, game mode).
        bool IsInGameList(const std::wstring& exePath)
        {
            HKEY children = OpenUserKey(L"System\\GameConfigStore\\Children");
            if (!children) return false;
            const std::wstring exe = FileName(exePath);
            bool found = false;
            wchar_t name[256];
            for (DWORD i = 0; !found; ++i)
            {
                DWORD len = 256;
                if (RegEnumKeyExW(children, i, name, &len, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) break;
                wchar_t value[1024] = {};
                DWORD size = sizeof(value);
                // Compare the file name only: folders of games change with every update.
                found = RegGetValueW(children, name, L"MatchedExeFullPath", RRF_RT_REG_SZ, nullptr, value, &size) == ERROR_SUCCESS &&
                        Lower(FileName(value)) == exe;
            }
            RegCloseKey(children);
            return found;
        }

        bool IsGame(const std::wstring& exePath, const std::wstring& cls)
        {
            const std::wstring exe = FileName(exePath);
            for (const wchar_t* program : { L"firefox.exe", L"chrome.exe", L"msedge.exe", L"opera.exe", L"brave.exe", L"vivaldi.exe",
                                            L"steam.exe", L"steamwebhelper.exe", L"epicgameslauncher.exe", L"epicwebhelper.exe" })
                if (exe == program) return false;
            // Not SDL_app: the window of Steam itself has this class too.
            for (const wchar_t* engine : { L"UnityWndClass", L"UnrealWindow", L"GLFW30", L"LWJGL", L"Valve001", L"grcWindow" })
                if (cls == engine) return true;
            for (const wchar_t* folder : { L"\\steamapps\\common\\", L"\\epic games\\", L"\\riot games\\", L"\\xboxgames\\", L"\\ea games\\",
                                           L"\\gog galaxy\\games\\", L"\\ubisoft game launcher\\games\\" })
                if (exePath.find(folder) != std::wstring::npos) return true;
            return !exePath.empty() && IsInGameList(exePath);
        }

        bool PointInRect(const RECT& r, POINT p) { return p.x >= r.left && p.x < r.right && p.y >= r.top && p.y < r.bottom; }
    }

    // ---------------------------------------------------------------- windows
    void WindowKeeper::Scan(const ActiveLayout& layout)
    {
        if (layout.Monitors.empty()) return;
        for (auto& w : m_Windows) w.second.Seen = false;
        struct Context { WindowKeeper* Self; const ActiveLayout* Layout; } ctx{ this, &layout };
        EnumWindows([](HWND hwnd, LPARAM lp) -> BOOL
        {
            auto* c = reinterpret_cast<Context*>(lp);
            c->Self->Check(hwnd, *c->Layout);
            return TRUE;
        }, reinterpret_cast<LPARAM>(&ctx));
        for (auto it = m_Windows.begin(); it != m_Windows.end();)
            it = it->second.Seen ? std::next(it) : m_Windows.erase(it);
    }

    void WindowKeeper::CheckForeground(const ActiveLayout& layout)
    {
        if (layout.Monitors.empty()) return;
        if (HWND hwnd = GetForegroundWindow()) Check(GetAncestor(hwnd, GA_ROOT), layout);
    }

    void WindowKeeper::Check(HWND hwnd, const ActiveLayout& layout)
    {
        // Minimized windows keep the monitor on which they were.
        const auto known = m_Windows.find(hwnd);
        if (known != m_Windows.end()) known->second.Seen = true;
        if (!hwnd || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return;

        RECT wr{};
        if (!GetWindowRect(hwnd, &wr) || Area(wr) == 0) return;
        const LONG_PTR style = GetWindowLongPtrW(hwnd, GWL_STYLE);
        const bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        const bool stretched = !hasCaption && IsStretched(layout, wr);
        const HMONITOR target = MonitorFromRect(&layout.TargetDesktopRect, MONITOR_DEFAULTTONULL);
        const bool onTarget = IsOnTarget(layout, wr) && MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL) == target;
        if (!onTarget && !stretched)
        {
            const int monitor = BestMonitor(layout, wr);
            if (monitor >= 0)
            {
                Entry& e = known != m_Windows.end() ? known->second : m_Windows[hwnd];
                e.Monitor = monitor;
                e.Seen = true;
            }
            return;
        }

        // ---- the window has to move; now the more expensive checks
        if (GetAncestor(hwnd, GA_ROOT) != hwnd || (GetWindowLongPtrW(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW)) return;
        const std::wstring cls = ClassName(hwnd);
        if (IsShellClass(cls) || cls == m_OwnClass) return;
        BOOL cloaked = FALSE;
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &cloaked, sizeof(cloaked));
        if (cloaked) return;
        // Overlays for screenshots cover everything on purpose.
        const RECT bounds = VirtualBounds(layout);
        if (Contains(wr, bounds) && !stretched) return;
        GUITHREADINFO gui{ sizeof(gui) };
        if (GetGUIThreadInfo(GetWindowThreadProcessId(hwnd, nullptr), &gui) && (gui.flags & GUI_INMOVESIZE)) return;

        Entry& e = m_Windows[hwnd];
        e.Seen = true;
        const ULONGLONG now = GetTickCount64();
        // A program that is loading reacts late to a move: give it time, do not count it again.
        if (now < e.NotBefore || now - e.LastMove < 900) return;
        e.LastMove = now;
        if (now - e.FirstMove > 10000) { e.FirstMove = now; e.Moves = 0; }
        if (++e.Moves > 4)
        {
            // Never fight with a program: that would be an endless animation.
            e.NotBefore = now + 10000;
            SS_WARN(L"Window '%s' keeps going back to the physical display - pausing", cls.c_str());
            return;
        }

        size_t to = 0;
        for (size_t i = 0; i < layout.Monitors.size(); ++i) if (layout.Monitors[i].Plan.Primary) to = i;
        if (e.Monitor >= 0 && e.Monitor < (int)layout.Monitors.size()) to = (size_t)e.Monitor;
        const RECT& monitor = layout.Monitors[to].DesktopRect;
        RECT oldWork = layout.TargetDesktopRect, newWork = monitor;
        WorkArea(layout.TargetDesktopRect, oldWork);
        WorkArea(monitor, newWork);

        WindowKind kind = WindowKind::Normal;
        if (stretched || (!hasCaption && AlmostEqual(wr, layout.TargetDesktopRect))) kind = WindowKind::Fullscreen;
        else if (IsZoomed(hwnd)) kind = WindowKind::Maximized;

        // The size is always set. A window that stays larger than its new monitor can still
        // belong to the physical display for Windows, and a video that is played fullscreen
        // jumps back there again and again.
        const RECT r = PlaceWindow(wr, kind, oldWork, monitor, newWork);
        SetWindowPos(hwnd, nullptr, r.left, r.top, r.right - r.left, r.bottom - r.top,
                     SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS); // async: never wait for a hung program
        SS_INFO(L"Moved %s window '%s' (%ld,%ld)-(%ld,%ld) -> monitor %zu (%ld,%ld)-(%ld,%ld)",
                kind == WindowKind::Fullscreen ? L"fullscreen" : kind == WindowKind::Maximized ? L"maximized" : L"normal", cls.c_str(),
                wr.left, wr.top, wr.right, wr.bottom, to, r.left, r.top, r.right, r.bottom);
    }

    // ----------------------------------------------------------------- cursor
    // True once the game really takes hold of the pointer. A pointer that is only hidden is
    // not enough: many programs hide it while typing and show it with the first movement.
    bool CursorGuard::Grabs(bool hidden, POINT pointer, const RECT& clip, const RECT& box)
    {
        if (m_Grabs) return true;
        const ULONGLONG now = GetTickCount64();
        if (!hidden) { m_HiddenMoveStart = 0; m_HiddenPos = pointer; return false; }

        // 1. hidden and held in a rectangle that is not ours
        bool grabs = Contains(box, clip) && !EqualRect(&clip, &box) && !(m_Locked && EqualRect(&clip, &m_Own));
        // 2. stays hidden although the mouse keeps moving
        if (pointer.x != m_HiddenPos.x || pointer.y != m_HiddenPos.y)
        {
            m_HiddenPos = pointer;
            if (m_HiddenMoveStart == 0 || now - m_HiddenMoveLast > 500) m_HiddenMoveStart = now;
            m_HiddenMoveLast = now;
            if (now - m_HiddenMoveStart >= 100) grabs = true;
        }
        if (!grabs) return false;
        m_Grabs = true;
        if (m_Grabbers.size() > 200) m_Grabbers.clear();
        m_Grabbers.insert(m_ForegroundPid);
        SS_INFO(L"'%s' takes hold of the pointer", m_Name.c_str());
        return true;
    }

    bool CursorGuard::FindLock(const ActiveLayout& layout, const RECT& clip, RECT& lock)
    {
        HWND hwnd = GetForegroundWindow();
        if (hwnd) hwnd = GetAncestor(hwnd, GA_ROOT);
        if (!hwnd || IsIconic(hwnd) || !IsWindowVisible(hwnd)) return false;

        DWORD pid = 0;
        GetWindowThreadProcessId(hwnd, &pid);
        if (hwnd != m_Foreground || pid != m_ForegroundPid)
        {
            m_Foreground = hwnd;
            m_ForegroundPid = pid;
            m_Logged = false;
            const std::wstring cls = ClassName(hwnd);
            const std::wstring path = IsShellClass(cls) ? L"" : ProcessPath(pid);
            m_IsGame = !path.empty() && IsGame(path, cls);
            m_Name = FileName(path) + L" / " + cls;
            m_Grabs = m_IsGame && m_Grabbers.count(pid) != 0;
            m_HiddenMoveStart = 0;
        }
        if (!m_IsGame) return false;

        HMONITOR monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL);
        MONITORINFO mi{ sizeof(mi) };
        RECT client{};
        if (!monitor || !GetMonitorInfoW(monitor, &mi) || EqualRect(&mi.rcMonitor, &layout.TargetDesktopRect) ||
            !GetClientRect(hwnd, &client) || Area(client) == 0) return false;
        MapWindowPoints(hwnd, nullptr, reinterpret_cast<POINT*>(&client), 2);

        CURSORINFO ci{ sizeof(ci) };
        // ShowCursor(FALSE) clears the flags, SetCursor(nullptr) only the handle.
        // CURSOR_SUPPRESSED (touch) does not count.
        const bool known = GetCursorInfo(&ci) != FALSE;
        const bool hidden = known && (ci.flags == 0 || (ci.flags == CURSOR_SHOWING && !ci.hCursor));
        // A maximized window that draws its own title bar can cover a monitor without a
        // taskbar completely, but it is no fullscreen window.
        const bool maximized = IsZoomed(hwnd) && (GetWindowLongPtrW(hwnd, GWL_STYLE) & WS_CAPTION) == WS_CAPTION;
        const bool fullscreen = !maximized && (Contains(client, mi.rcMonitor) || AlmostEqual(client, mi.rcMonitor));

        if (!known || !Grabs(hidden, ci.ptScreenPos, clip, VirtualBounds(layout))) return false;

        // Fullscreen: from then on the whole time, also in the menus of the game.
        // Window: only while looking around, so that other windows stay reachable.
        if (fullscreen) lock = mi.rcMonitor;
        else if (hidden) lock = client;
        else return false;

        if (layout.TargetIsOnlyPhysicalDisplay) lock = LimitClip(lock, VirtualBounds(layout));
        return true;
    }

    void CursorGuard::Update(const ActiveLayout& layout, bool lockInGames)
    {
        if (layout.Monitors.empty()) return;
        const RECT box = VirtualBounds(layout);
        RECT current{};
        if (!GetClipCursor(&current)) return;

        RECT lock{};
        if (lockInGames && FindLock(layout, current, lock))
        {
            // Smaller rectangles set by the game itself stay; our own old one does not count.
            const bool ours = m_Locked && EqualRect(&current, &m_Own);
            const RECT want = ours ? lock : LimitClip(current, lock);
            if (!EqualRect(&want, &current) && ClipCursor(&want))
            {
                m_Own = want;
                m_Locked = true;
                if (!m_Logged)
                {
                    m_Logged = true;
                    SS_INFO(L"Pointer stays in '%s' (%ld,%ld)-(%ld,%ld)", m_Name.c_str(), want.left, want.top, want.right, want.bottom);
                }
            }
            return;
        }
        if (m_Locked)
        {
            m_Locked = false;
            m_LastBox = 0;
            if (EqualRect(&current, &m_Own))
            {
                ClipCursor(layout.TargetIsOnlyPhysicalDisplay ? &box : nullptr);
                return;
            }
        }

        if (layout.TargetIsOnlyPhysicalDisplay)
        {
            // Only the physical display + virtual monitors exist: confine the pointer to
            // the virtual monitors. Smaller rectangles of games and drag operations stay:
            // overriding them makes the mouse stutter and lets it escape from games.
            if (GetTickCount64() - m_LastBox < 250) return;
            m_LastBox = GetTickCount64();
            const RECT want = LimitClip(current, box);
            if (!EqualRect(&want, &current)) ClipCursor(&want);
            return;
        }

        // Other physical monitors exist: keep the pointer out of the split display.
        POINT p{};
        if (!GetCursorPos(&p)) return;
        if (PointInRect(layout.TargetDesktopRect, p))
        {
            const RECT& r = layout.Monitors[0].DesktopRect;
            const POINT to = m_HaveLastGood ? m_LastGood : POINT{ (r.left + r.right) / 2, (r.top + r.bottom) / 2 };
            SetCursorPos(to.x, to.y);
        }
        else
        {
            m_LastGood = p;
            m_HaveLastGood = true;
        }
    }

    void CursorGuard::Release()
    {
        ClipCursor(nullptr);
        m_Locked = false;
    }
}
