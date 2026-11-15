// ============================================================================
//  ScreenSplitter compositor - logging
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#include "Common.h"
#include <shlobj.h>
#include <cstdio>
#include <cstdarg>
#include <mutex>

namespace ss
{
    static std::mutex g_logLock;
    static std::wstring g_logFile;

    void LogInit(const wchar_t* component)
    {
        PWSTR programData = nullptr;
        if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_ProgramData, 0, nullptr, &programData)))
        {
            std::wstring dir = std::wstring(programData) + L"\\ScreenSplitter";
            CreateDirectoryW(dir.c_str(), nullptr);
            dir += L"\\Logs";
            CreateDirectoryW(dir.c_str(), nullptr);
            g_logFile = dir + L"\\" + component + L".log";
            CoTaskMemFree(programData);

            // Rotate at 2 MB
            WIN32_FILE_ATTRIBUTE_DATA fa{};
            if (GetFileAttributesExW(g_logFile.c_str(), GetFileExInfoStandard, &fa) && fa.nFileSizeLow > 2 * 1024 * 1024)
            {
                MoveFileExW(g_logFile.c_str(), (g_logFile + L".1").c_str(), MOVEFILE_REPLACE_EXISTING);
            }
        }
    }

    void Log(const wchar_t* level, _Printf_format_string_ const wchar_t* fmt, ...)
    {
        wchar_t message[1024];
        va_list args;
        va_start(args, fmt);
        _vsnwprintf_s(message, _TRUNCATE, fmt, args);
        va_end(args);

        SYSTEMTIME st;
        GetLocalTime(&st);
        wchar_t line[1200];
        _snwprintf_s(line, _TRUNCATE, L"%04u-%02u-%02u %02u:%02u:%02u.%03u [%s] [%5lu] %s\r\n",
                     st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds,
                     level, GetCurrentThreadId(), message);
        OutputDebugStringW(line);

        std::lock_guard<std::mutex> lock(g_logLock);
        if (g_logFile.empty()) return;
        HANDLE f = CreateFileW(g_logFile.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
        if (f == INVALID_HANDLE_VALUE) return;
        char utf8[2400];
        int len = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof(utf8), nullptr, nullptr);
        DWORD written = 0;
        if (len > 1) WriteFile(f, utf8, (DWORD)(len - 1), &written, nullptr);
        CloseHandle(f);
    }

    std::wstring HrToString(HRESULT hr)
    {
        wchar_t* msg = nullptr;
        FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
                       nullptr, (DWORD)hr, 0, (LPWSTR)&msg, 0, nullptr);
        wchar_t buf[64];
        swprintf_s(buf, L"0x%08X", (unsigned)hr);
        std::wstring s = buf;
        if (msg)
        {
            s += L" ";
            s += msg;
            LocalFree(msg);
            while (!s.empty() && (s.back() == L'\n' || s.back() == L'\r')) s.pop_back();
        }
        return s;
    }
}
