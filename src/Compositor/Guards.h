// ============================================================================
//  ScreenSplitter compositor - keeps windows and the pointer off the hidden
//  physical display and holds the pointer in games
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#pragma once
#include "Common.h"
#include "Placement.h"
#include <unordered_map>
#include <unordered_set>

namespace ss
{
    /// Brings windows back that end up on the physical display. Nothing is activated,
    /// minimized or restored for that, so no animation runs and no program loses the focus.
    class WindowKeeper
    {
    public:
        explicit WindowKeeper(const wchar_t* ownClass) : m_OwnClass(ownClass) {}

        /// All windows (about once per second).
        void Scan(const ActiveLayout& layout);
        /// Only the window in front (often: a window that was just opened or restored).
        void CheckForeground(const ActiveLayout& layout);

    private:
        struct Entry
        {
            int Monitor = -1;        // virtual monitor on which the window was last
            int Moves = 0;           // moves since FirstMove
            ULONGLONG FirstMove = 0;
            ULONGLONG LastMove = 0;
            ULONGLONG NotBefore = 0; // pause for windows that keep going back
            bool Seen = false;
        };

        void Check(HWND hwnd, const ActiveLayout& layout);

        const wchar_t* m_OwnClass;
        std::unordered_map<HWND, Entry> m_Windows;
    };

    /// Keeps the pointer away from the physical display. In games that take hold of the
    /// pointer themselves (hide it while the mouse moves) it cannot leave the game either.
    /// Launchers, browsers and other programs are never locked. Works only with ClipCursor
    /// and never touches the game itself.
    class CursorGuard
    {
    public:
        /// `lockInGames`: setting of the user, and false on the secure desktop.
        void Update(const ActiveLayout& layout, bool lockInGames);
        void Release();

    private:
        bool FindLock(const ActiveLayout& layout, const RECT& clip, RECT& lock);
        bool Grabs(bool hidden, POINT pointer, const RECT& clip, const RECT& box);

        // window in front
        HWND m_Foreground = nullptr;
        DWORD m_ForegroundPid = 0;
        bool m_IsGame = false;
        bool m_Grabs = false;              // this game has taken hold of the pointer
        std::unordered_set<DWORD> m_Grabbers; // the same for games that were in front before
        POINT m_HiddenPos{};
        ULONGLONG m_HiddenMoveStart = 0, m_HiddenMoveLast = 0;
        bool m_Logged = false;
        std::wstring m_Name;

        // clip rectangle set by us for a game
        bool m_Locked = false;
        RECT m_Own{};

        ULONGLONG m_LastBox = 0;
        POINT m_LastGood{};
        bool m_HaveLastGood = false;
    };
}
