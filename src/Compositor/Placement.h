// ============================================================================
//  ScreenSplitter compositor - where windows and the mouse pointer may be
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Pure calculations without any window or cursor access, so that they can be
//  tested (tests/CompositorTests).
// ============================================================================
#pragma once
#include "Common.h"
#include "Topology.h"

namespace ss
{
    enum class WindowKind
    {
        Normal,
        Maximized,
        Fullscreen, // covers exactly one monitor, without a title bar
    };

    LONGLONG Area(const RECT& r);
    LONGLONG OverlapArea(const RECT& a, const RECT& b);
    bool Contains(const RECT& outer, const RECT& inner);
    /// Same rectangle within `tolerance` pixels on every side.
    bool AlmostEqual(const RECT& a, const RECT& b, LONG tolerance = 2);

    /// Bounding box of all virtual monitors.
    RECT VirtualBounds(const ActiveLayout& layout);

    /// Virtual monitor that shows the largest part of the window, -1 if none does.
    int BestMonitor(const ActiveLayout& layout, const RECT& window);

    /// True if the hidden physical display holds the largest part of the window. Windows
    /// uses the same rule (MonitorFromWindow), and programs use Windows' answer to decide
    /// where to go fullscreen. The centre of the window is not the same thing.
    bool IsOnTarget(const ActiveLayout& layout, const RECT& window);

    /// A fullscreen window in the size of the physical display that lies across several
    /// virtual monitors.
    bool IsStretched(const ActiveLayout& layout, const RECT& window);

    /// New rectangle of a window that moves from one monitor to another one. The result
    /// never exceeds the new monitor.
    RECT PlaceWindow(const RECT& window, WindowKind kind, const RECT& oldWork, const RECT& newMonitor, const RECT& newWork);

    /// Clip rectangle to use when the pointer must stay inside `limit` and `current` is
    /// active: smaller rectangles of games are kept, and cut if they stick out a little.
    RECT LimitClip(const RECT& current, const RECT& limit);
}
