// ============================================================================
//  sstool.exe - ScreenSplitter driver installation & diagnostics tool
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Usage:
//    sstool install <path\ScreenSplitterIdd.inf>   create root device + install driver
//    sstool uninstall                              remove device(s) + driver package
//    sstool status                                 query driver status
//    sstool set <W>x<H>[@Hz] [...]                 create monitors (no watchdog, for tests)
//    sstool clear                                  remove all virtual monitors
//    sstool isinstalled                            exit code 0 if the device exists
//
//  Exit codes: 0 = success, 1 = error, 2 = usage, 3 = reboot required.
// ============================================================================
#define NOMINMAX
#include <windows.h>
#include <setupapi.h>
#include <newdev.h>
#include <cfgmgr32.h>
#include <devguid.h>
#include <initguid.h>
#include <cstdio>
#include <cwchar>
#include <string>
#include <vector>

#include "..\Common\ScreenSplitterIoctl.h"

#pragma comment(lib, "setupapi.lib")
#pragma comment(lib, "newdev.lib")
#pragma comment(lib, "cfgmgr32.lib")

namespace
{
    constexpr int kExitOk = 0, kExitError = 1, kExitUsage = 2, kExitReboot = 3;

    void PrintLastError(const wchar_t* what, DWORD error = GetLastError())
    {
        wchar_t* msg = nullptr;
        FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
                       nullptr, error, 0, (LPWSTR)&msg, 0, nullptr);
        fwprintf(stderr, L"ERROR: %s failed (0x%08lX): %s\n", what, error, msg ? msg : L"");
        if (msg) LocalFree(msg);
    }

    // Multi-sz hardware id: "Root\ScreenSplitterIdd\0\0"
    std::vector<wchar_t> HardwareIdMultiSz()
    {
        std::wstring id = SCREENSPLITTER_HARDWARE_ID;
        std::vector<wchar_t> buf(id.begin(), id.end());
        buf.push_back(L'\0');
        buf.push_back(L'\0');
        return buf;
    }

    bool DeviceHasOurHardwareId(HDEVINFO set, SP_DEVINFO_DATA& data)
    {
        wchar_t buffer[1024] = {};
        DWORD type = 0;
        if (!SetupDiGetDeviceRegistryPropertyW(set, &data, SPDRP_HARDWAREID, &type, (PBYTE)buffer, sizeof(buffer) - 4, nullptr))
            return false;
        for (const wchar_t* p = buffer; *p; p += wcslen(p) + 1)
        {
            if (_wcsicmp(p, SCREENSPLITTER_HARDWARE_ID) == 0) return true;
        }
        return false;
    }

    // Calls fn for every present or non-present device with our hardware id.
    template <typename Fn>
    int ForEachOurDevice(Fn fn)
    {
        // All classes: a device whose driver installation failed has no class yet.
        HDEVINFO set = SetupDiGetClassDevsW(nullptr, nullptr, nullptr, DIGCF_ALLCLASSES);
        if (set == INVALID_HANDLE_VALUE) return 0;
        int count = 0;
        SP_DEVINFO_DATA data = { sizeof(data) };
        for (DWORD i = 0; SetupDiEnumDeviceInfo(set, i, &data); ++i)
        {
            if (DeviceHasOurHardwareId(set, data))
            {
                ++count;
                fn(set, data);
            }
        }
        SetupDiDestroyDeviceInfoList(set);
        return count;
    }

    bool IsDeviceInstalled()
    {
        return ForEachOurDevice([](HDEVINFO, SP_DEVINFO_DATA&) {}) > 0;
    }

    bool CreateRootDevice()
    {
        HDEVINFO set = SetupDiCreateDeviceInfoList(&GUID_DEVCLASS_DISPLAY, nullptr);
        if (set == INVALID_HANDLE_VALUE)
        {
            PrintLastError(L"SetupDiCreateDeviceInfoList");
            return false;
        }

        bool ok = false;
        SP_DEVINFO_DATA data = { sizeof(data) };
        auto hwid = HardwareIdMultiSz();
        if (!SetupDiCreateDeviceInfoW(set, L"Display", &GUID_DEVCLASS_DISPLAY, L"ScreenSplitter Virtual Display Adapter",
                                      nullptr, DICD_GENERATE_ID, &data))
        {
            PrintLastError(L"SetupDiCreateDeviceInfo");
        }
        else if (!SetupDiSetDeviceRegistryPropertyW(set, &data, SPDRP_HARDWAREID, (const BYTE*)hwid.data(),
                                                    (DWORD)(hwid.size() * sizeof(wchar_t))))
        {
            PrintLastError(L"SetupDiSetDeviceRegistryProperty");
        }
        else if (!SetupDiCallClassInstaller(DIF_REGISTERDEVICE, set, &data))
        {
            PrintLastError(L"SetupDiCallClassInstaller(DIF_REGISTERDEVICE)");
        }
        else
        {
            ok = true;
        }
        SetupDiDestroyDeviceInfoList(set);
        return ok;
    }

    int Install(const wchar_t* infArg)
    {
        wchar_t infPath[MAX_PATH];
        if (!GetFullPathNameW(infArg, MAX_PATH, infPath, nullptr) || GetFileAttributesW(infPath) == INVALID_FILE_ATTRIBUTES)
        {
            fwprintf(stderr, L"ERROR: INF not found: %s\n", infArg);
            return kExitError;
        }

        if (!IsDeviceInstalled())
        {
            wprintf(L"Creating root device %s ...\n", SCREENSPLITTER_HARDWARE_ID);
            if (!CreateRootDevice()) return kExitError;
        }
        else
        {
            wprintf(L"Root device already exists, updating driver ...\n");
        }

        BOOL reboot = FALSE;
        if (!UpdateDriverForPlugAndPlayDevicesW(nullptr, SCREENSPLITTER_HARDWARE_ID, infPath, INSTALLFLAG_FORCE, &reboot))
        {
            DWORD err = GetLastError();
            PrintLastError(L"UpdateDriverForPlugAndPlayDevices", err);
            if (err == ERROR_AUTHENTICODE_TRUST_NOT_ESTABLISHED || err == TRUST_E_NOSIGNATURE ||
                err == ERROR_AUTHENTICODE_PUBLISHER_NOT_TRUSTED || err == (DWORD)CERT_E_UNTRUSTEDROOT)
            {
                fwprintf(stderr, L"HINT: The driver certificate is not trusted. Import ScreenSplitter.cer into\n"
                                 L"      'Trusted Root Certification Authorities' and 'Trusted Publishers'\n"
                                 L"      (scripts\\Install-Driver.ps1 does this) or enable test signing.\n");
            }
            return kExitError;
        }

        wprintf(L"Driver installed successfully.%s\n", reboot ? L" A reboot is required." : L"");
        return reboot ? kExitReboot : kExitOk;
    }

    int Uninstall()
    {
        std::vector<std::wstring> infNames;
        bool reboot = false;

        int found = ForEachOurDevice([&](HDEVINFO set, SP_DEVINFO_DATA& data)
        {
            // Remember the driver package (oemNN.inf) so it can be removed from the store.
            HKEY key = SetupDiOpenDevRegKey(set, &data, DICS_FLAG_GLOBAL, 0, DIREG_DRV, KEY_READ);
            if (key != INVALID_HANDLE_VALUE)
            {
                wchar_t inf[MAX_PATH] = {};
                DWORD size = sizeof(inf) - sizeof(wchar_t);
                if (RegQueryValueExW(key, L"InfPath", nullptr, nullptr, (LPBYTE)inf, &size) == ERROR_SUCCESS && inf[0])
                {
                    infNames.emplace_back(inf);
                }
                RegCloseKey(key);
            }

            BOOL needReboot = FALSE;
            if (DiUninstallDevice(nullptr, set, &data, 0, &needReboot))
            {
                wprintf(L"Device removed.\n");
                if (needReboot) reboot = true;
            }
            else
            {
                PrintLastError(L"DiUninstallDevice");
            }
        });

        if (found == 0) wprintf(L"No ScreenSplitter device found.\n");

        // Also look for staged packages that are not bound to a device anymore.
        wchar_t windir[MAX_PATH];
        GetWindowsDirectoryW(windir, MAX_PATH);
        std::wstring pattern = std::wstring(windir) + L"\\INF\\oem*.inf";
        WIN32_FIND_DATAW fd;
        HANDLE h = FindFirstFileW(pattern.c_str(), &fd);
        if (h != INVALID_HANDLE_VALUE)
        {
            do
            {
                std::wstring full = std::wstring(windir) + L"\\INF\\" + fd.cFileName;
                // Staged copies keep the original [Version] CatalogFile entry.
                wchar_t catalog[256] = {};
                GetPrivateProfileStringW(L"Version", L"CatalogFile", L"", catalog, 256, full.c_str());
                if (_wcsicmp(catalog, L"ScreenSplitterIdd.cat") == 0)
                {
                    bool known = false;
                    for (auto& n : infNames) if (_wcsicmp(n.c_str(), fd.cFileName) == 0) known = true;
                    if (!known) infNames.emplace_back(fd.cFileName);
                }
            } while (FindNextFileW(h, &fd));
            FindClose(h);
        }

        for (const auto& inf : infNames)
        {
            if (SetupUninstallOEMInfW(inf.c_str(), SUOI_FORCEDELETE, nullptr))
                wprintf(L"Driver package %s removed from driver store.\n", inf.c_str());
            else
                PrintLastError((L"SetupUninstallOEMInf " + inf).c_str());
        }

        return reboot ? kExitReboot : kExitOk;
    }

    HANDLE OpenDriver(DWORD access)
    {
        HDEVINFO set = SetupDiGetClassDevsW(&GUID_DEVINTERFACE_SCREENSPLITTER, nullptr, nullptr, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == INVALID_HANDLE_VALUE) return INVALID_HANDLE_VALUE;

        HANDLE handle = INVALID_HANDLE_VALUE;
        SP_DEVICE_INTERFACE_DATA ifData = { sizeof(ifData) };
        if (SetupDiEnumDeviceInterfaces(set, nullptr, &GUID_DEVINTERFACE_SCREENSPLITTER, 0, &ifData))
        {
            DWORD required = 0;
            SetupDiGetDeviceInterfaceDetailW(set, &ifData, nullptr, 0, &required, nullptr);
            std::vector<BYTE> buffer(required);
            auto* detail = reinterpret_cast<SP_DEVICE_INTERFACE_DETAIL_DATA_W*>(buffer.data());
            detail->cbSize = sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W);
            if (SetupDiGetDeviceInterfaceDetailW(set, &ifData, detail, required, nullptr, nullptr))
            {
                handle = CreateFileW(detail->DevicePath, access, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
            }
        }
        SetupDiDestroyDeviceInfoList(set);
        if (handle == INVALID_HANDLE_VALUE && GetLastError() == ERROR_SUCCESS)
        {
            // No device interface present: driver not installed or not started.
            SetLastError(ERROR_DEVICE_NOT_CONNECTED);
        }
        return handle;
    }

    int Status()
    {
        HANDLE h = OpenDriver(GENERIC_READ);
        if (h == INVALID_HANDLE_VALUE)
        {
            PrintLastError(L"Opening the ScreenSplitter driver");
            return kExitError;
        }
        SS_STATUS_OUTPUT out = {};
        DWORD bytes = 0;
        BOOL ok = DeviceIoControl(h, IOCTL_SS_GET_STATUS, nullptr, 0, &out, sizeof(out), &bytes, nullptr);
        CloseHandle(h);
        if (!ok)
        {
            PrintLastError(L"IOCTL_SS_GET_STATUS");
            return kExitError;
        }
        wprintf(L"Driver version : %u.%u.%u build %u (protocol %u)\n", out.DriverVersionMajor, out.DriverVersionMinor,
                out.DriverVersionPatch, out.BuildStamp, out.ProtocolVersion);
        wprintf(L"Adapter ready  : %s\n", out.AdapterReady ? L"yes" : L"no");
        wprintf(L"Watchdog       : %s\n", out.WatchdogEnabled ? L"enabled" : L"disabled");
        wprintf(L"Rendering      : %s\n", out.SoftwareRendering ? L"software (WARP fallback - GPU refused device creation)"
                                         : out.Using11On12 ? L"GPU (D3D11On12)" : L"GPU");
        if (out.D3D12Result != 0) wprintf(L"D3D12 attempt  : 0x%08X\n", (unsigned)out.D3D12Result);
        wprintf(L"Host mem limit : %s\n", out.HostMemoryLimitMb ? (std::to_wstring(out.HostMemoryLimitMb) + L" MB").c_str() : L"none");
        if (out.LastErrorStage != SS_STAGE_NONE)
        {
            static const wchar_t* stages[] = { L"none", L"IddCxMonitorCreate", L"IddCxMonitorArrival", L"ParseMonitorDescription",
                                               L"QueryTargetModes", L"D3D device", L"IddCxSwapChainSetDevice", L"Adapter init",
                                               L"Input validation", L"IOCTL buffer" };
            const wchar_t* stage = out.LastErrorStage < ARRAYSIZE(stages) ? stages[out.LastErrorStage] : L"?";
            wprintf(L"Last error     : %s status=0x%08X detail=%u\n", stage, (unsigned)out.LastErrorStatus, out.LastErrorSlot);
        }
        wprintf(L"Monitors       : %u\n", out.MonitorCount);
        for (UINT i = 0; i < out.MonitorCount && i < SS_MAX_MONITORS; ++i)
        {
            const auto& m = out.Monitors[i];
            wprintf(L"  #%u  %ux%u@%u  target=%u  adapter=%08X:%08X  swapchain=%s  render=%08X:%08X  assigns=%u  hr=0x%08X\n",
                    i + 1, m.Width, m.Height, m.RefreshHz, m.OsTargetId, m.AdapterLuidHigh, m.AdapterLuidLow,
                    m.SwapChainActive ? L"active" : L"idle", m.RenderLuidHigh, m.RenderLuidLow, m.AssignCount, (unsigned)m.LastResult);
        }
        return kExitOk;
    }

    int SetMonitors(int argc, wchar_t** argv)
    {
        SS_SET_MONITORS_INPUT in = {};
        in.ProtocolVersion = SS_PROTOCOL_VERSION;
        in.EnableWatchdog = 0;
        for (int i = 0; i < argc; ++i)
        {
            if (in.MonitorCount >= SS_MAX_MONITORS)
            {
                fwprintf(stderr, L"ERROR: at most %d monitors\n", SS_MAX_MONITORS);
                return kExitUsage;
            }
            UINT w = 0, h = 0, hz = 60;
            if (swscanf_s(argv[i], L"%ux%u@%u", &w, &h, &hz) < 2)
            {
                fwprintf(stderr, L"ERROR: invalid mode '%s' (expected WxH or WxH@Hz)\n", argv[i]);
                return kExitUsage;
            }
            in.Monitors[in.MonitorCount++] = { w, h, hz, 0 };
        }

        HANDLE h = OpenDriver(GENERIC_READ | GENERIC_WRITE);
        if (h == INVALID_HANDLE_VALUE)
        {
            PrintLastError(L"Opening the ScreenSplitter driver (run as administrator)");
            return kExitError;
        }
        DWORD bytes = 0;
        BOOL ok = DeviceIoControl(h, IOCTL_SS_SET_MONITORS, &in, sizeof(in), nullptr, 0, &bytes, nullptr);
        DWORD err = GetLastError();
        CloseHandle(h);
        if (!ok)
        {
            PrintLastError(L"IOCTL_SS_SET_MONITORS", err);
            return kExitError;
        }
        wprintf(L"%u virtual monitor(s) configured.\n", in.MonitorCount);
        return kExitOk;
    }

    // Diagnostics: ask IddCx to render the virtual monitors on a specific GPU (LUID as hex, e.g. 0000BD78).
    int SetRenderAdapter(const wchar_t* luidText)
    {
        unsigned long long luid = 0;
        if (swscanf_s(luidText, L"%llx", &luid) != 1)
        {
            fwprintf(stderr, L"ERROR: invalid LUID '%s'\n", luidText);
            return kExitUsage;
        }
        SS_RENDER_ADAPTER_INPUT in = {};
        in.ProtocolVersion = SS_PROTOCOL_VERSION;
        in.LowPart = (UINT32)(luid & 0xFFFFFFFF);
        in.HighPart = (INT32)(luid >> 32);
        HANDLE h = OpenDriver(GENERIC_READ | GENERIC_WRITE);
        if (h == INVALID_HANDLE_VALUE)
        {
            PrintLastError(L"Opening the ScreenSplitter driver (run as administrator)");
            return kExitError;
        }
        DWORD bytes = 0;
        BOOL ok = DeviceIoControl(h, IOCTL_SS_SET_RENDER_ADAPTER, &in, sizeof(in), nullptr, 0, &bytes, nullptr);
        DWORD err = GetLastError();
        CloseHandle(h);
        if (!ok)
        {
            PrintLastError(L"IOCTL_SS_SET_RENDER_ADAPTER", err);
            return kExitError;
        }
        wprintf(L"Preferred render adapter set to %08X:%08X.\n", in.HighPart, in.LowPart);
        return kExitOk;
    }

    void Usage()
    {
        wprintf(L"ScreenSplitter driver tool 1.0.0\n\n"
                L"  sstool install <ScreenSplitterIdd.inf>\n"
                L"  sstool uninstall\n"
                L"  sstool status\n"
                L"  sstool set <W>x<H>[@Hz] [<W>x<H>[@Hz] ...]   (test only, no watchdog)\n"
                L"  sstool clear\n"
                L"  sstool isinstalled\n"
                L"  sstool renderadapter <LUID hex>              (diagnostics)\n");
    }
}

int wmain(int argc, wchar_t** argv)
{
    if (argc < 2)
    {
        Usage();
        return kExitUsage;
    }
    const wchar_t* cmd = argv[1];

    if (_wcsicmp(cmd, L"install") == 0 && argc == 3) return Install(argv[2]);
    if (_wcsicmp(cmd, L"uninstall") == 0) return Uninstall();
    if (_wcsicmp(cmd, L"status") == 0) return Status();
    if (_wcsicmp(cmd, L"set") == 0 && argc >= 3) return SetMonitors(argc - 2, argv + 2);
    if (_wcsicmp(cmd, L"clear") == 0) return SetMonitors(0, nullptr);
    if (_wcsicmp(cmd, L"renderadapter") == 0 && argc == 3) return SetRenderAdapter(argv[2]);
    if (_wcsicmp(cmd, L"isinstalled") == 0) return IsDeviceInstalled() ? kExitOk : kExitError;

    Usage();
    return kExitUsage;
}
