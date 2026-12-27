// ============================================================================
//  ScreenSplitter compositor - activation plan (written by the service)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Plain text, UTF-8, one directive per line:
//    version 1
//    target <monitor device path of the physical display>
//    monitor <slot> <osTargetId> <adapterLuidHigh> <adapterLuidLow> <x> <y> <w> <h> <primary 0|1>
//    lockcursor <0|1>
//    picture <brightness 0-100> <contrast 0-100> <gamma in percent 30-280> <vibrance 0-100>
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

    // Colours of the whole screen, same scales as the control panel of NVIDIA.
    struct Picture
    {
        int Brightness = 50, Contrast = 50, Gamma = 100, Vibrance = 50;
        bool operator==(const Picture& o) const
        {
            return Brightness == o.Brightness && Contrast == o.Contrast && Gamma == o.Gamma && Vibrance == o.Vibrance;
        }
        bool Neutral() const { return *this == Picture{}; }
    };

    struct Plan
    {
        std::wstring TargetDevicePath;
        std::vector<PlanMonitor> Monitors;
        bool LockCursor = true;      // hold the pointer in games
        Picture Colours;

        bool Load(const std::wstring& path, std::wstring& error);
        const PlanMonitor* PrimaryMonitor() const;
    };
}
