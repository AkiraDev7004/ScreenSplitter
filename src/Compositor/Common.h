// ============================================================================
//  ScreenSplitter compositor - common helpers (logging, RAII)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#pragma once

#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wrl/client.h>
#include <string>
#include <vector>

namespace ss
{
    using Microsoft::WRL::ComPtr;

    // Exit codes (evaluated by the service).
    enum ExitCode : int
    {
        ExitOk = 0,
        ExitUsage = 1,
        ExitConfigError = 2,
        ExitEmergency = 3,       // emergency hotkey pressed: service must disable the layout
        ExitTopologyFailed = 4,
        ExitFatal = 5,
    };

    // Named kernel objects shared with the service.
    constexpr const wchar_t* kStopEventName = L"Global\\ScreenSplitter.Compositor.Stop";
    constexpr const wchar_t* kReadyEventName = L"Global\\ScreenSplitter.Compositor.Ready";
    constexpr const wchar_t* kAliveEventName = L"Global\\ScreenSplitter.Compositor.Alive";

    void LogInit(const wchar_t* component);
    void Log(const wchar_t* level, _Printf_format_string_ const wchar_t* fmt, ...);

#define SS_INFO(...)  ::ss::Log(L"INFO ", __VA_ARGS__)
#define SS_WARN(...)  ::ss::Log(L"WARN ", __VA_ARGS__)
#define SS_ERROR(...) ::ss::Log(L"ERROR", __VA_ARGS__)

    struct UniqueHandle
    {
        HANDLE h = nullptr;
        UniqueHandle() = default;
        explicit UniqueHandle(HANDLE handle) : h(handle == INVALID_HANDLE_VALUE ? nullptr : handle) {}
        ~UniqueHandle() { reset(); }
        UniqueHandle(const UniqueHandle&) = delete;
        UniqueHandle& operator=(const UniqueHandle&) = delete;
        UniqueHandle(UniqueHandle&& o) noexcept : h(o.h) { o.h = nullptr; }
        UniqueHandle& operator=(UniqueHandle&& o) noexcept { if (this != &o) { reset(); h = o.h; o.h = nullptr; } return *this; }
        void reset(HANDLE n = nullptr) { if (h) CloseHandle(h); h = n; }
        HANDLE get() const { return h; }
        explicit operator bool() const { return h != nullptr; }
    };

    std::wstring HrToString(HRESULT hr);
}
