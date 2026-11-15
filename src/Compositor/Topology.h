// ============================================================================
//  ScreenSplitter compositor - Windows display topology (CCD API)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#pragma once
#include "Common.h"
#include "Plan.h"

namespace ss
{
    struct DisplayConfig
    {
        std::vector<DISPLAYCONFIG_PATH_INFO> Paths;
        std::vector<DISPLAYCONFIG_MODE_INFO> Modes;
    };

    // Resolved geometry after the plan has been applied.
    struct ActiveMonitor
    {
        PlanMonitor Plan;            // rectangle on the physical display
        std::wstring GdiName;        // \\.\DISPLAYn of the virtual monitor
        RECT DesktopRect{};          // position in virtual desktop coordinates
    };

    struct ActiveLayout
    {
        std::wstring TargetGdiName;  // GDI name of the physical display
        RECT TargetDesktopRect{};    // desktop rect of the physical display
        LUID TargetAdapterLuid{};
        std::vector<ActiveMonitor> Monitors;
        bool TargetIsOnlyPhysicalDisplay = true;
    };

    bool QueryConfig(UINT32 flags, DisplayConfig& config);

    // Snapshot / restore of the active configuration (binary file).
    bool SaveSnapshot(const std::wstring& file);
    bool RestoreSnapshot(const std::wstring& file);

    // Arranges the virtual monitors exactly as drawn and moves the physical
    // display out of the way (see Topology.cpp for the placement rules).
    bool ApplyPlan(const Plan& plan, ActiveLayout& result, std::wstring& error);

    // Re-reads positions without changing anything (after WM_DISPLAYCHANGE).
    bool ResolveLayout(const Plan& plan, ActiveLayout& result, std::wstring& error);

    std::wstring GetGdiName(LUID adapter, UINT32 sourceId);
    std::wstring GetMonitorDevicePath(LUID adapter, UINT32 targetId);

    // Prints the topology to the log (diagnostics).
    void LogTopology(const wchar_t* title);
}
