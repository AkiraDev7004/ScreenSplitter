// ============================================================================
//  ScreenSplitter compositor - activation plan (written by the service)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Plain text, UTF-8, one directive per line:
//    version 1
//    target <monitor device path of the physical display>
//    monitor <slot> <osTargetId> <adapterLuidHigh> <adapterLuidLow> <x> <y> <w> <h> <primary 0|1>
//  x/y/w/h are pixel coordinates on the physical display.
// ============================================================================
#pragma once
#include "Common.h"

namespace ss
{
    struct PlanMonitor
    {
        UINT Slot = 0;
        UINT OsTargetId = 0;
        LUID AdapterLuid{};
        int X = 0, Y = 0, Width = 0, Height = 0;
        bool Primary = false;
    };

    struct Plan
    {
        std::wstring TargetDevicePath;
        std::vector<PlanMonitor> Monitors;
        bool LockCursor = true;      // hold the pointer in games

        bool Load(const std::wstring& path, std::wstring& error);
        const PlanMonitor* PrimaryMonitor() const;
    };
}
