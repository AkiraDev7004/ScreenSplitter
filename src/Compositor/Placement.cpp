// ============================================================================
//  ScreenSplitter compositor - where windows and the mouse pointer may be
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#include "Placement.h"
#include <algorithm>
#include <cstdlib>

namespace ss
{
    LONGLONG Area(const RECT& r)
    {
        return r.right > r.left && r.bottom > r.top ? (LONGLONG)(r.right - r.left) * (r.bottom - r.top) : 0;
    }

    LONGLONG OverlapArea(const RECT& a, const RECT& b)
    {
        return Area(RECT{ std::max(a.left, b.left), std::max(a.top, b.top), std::min(a.right, b.right), std::min(a.bottom, b.bottom) });
    }

    bool Contains(const RECT& outer, const RECT& inner)
    {
        return inner.left >= outer.left && inner.top >= outer.top && inner.right <= outer.right && inner.bottom <= outer.bottom;
    }

    bool AlmostEqual(const RECT& a, const RECT& b, LONG tolerance)
    {
        return std::abs(a.left - b.left) <= tolerance && std::abs(a.top - b.top) <= tolerance &&
               std::abs(a.right - b.right) <= tolerance && std::abs(a.bottom - b.bottom) <= tolerance;
    }

    RECT VirtualBounds(const ActiveLayout& layout)
    {
        RECT box{ LONG_MAX, LONG_MAX, LONG_MIN, LONG_MIN };
        for (const auto& m : layout.Monitors)
        {
            box.left = std::min(box.left, m.DesktopRect.left);
            box.top = std::min(box.top, m.DesktopRect.top);
            box.right = std::max(box.right, m.DesktopRect.right);
            box.bottom = std::max(box.bottom, m.DesktopRect.bottom);
        }
        return box;
    }

    int BestMonitor(const ActiveLayout& layout, const RECT& window)
    {
        int best = -1;
        LONGLONG bestArea = 0;
        for (size_t i = 0; i < layout.Monitors.size(); ++i)
        {
            const LONGLONG area = OverlapArea(window, layout.Monitors[i].DesktopRect);
            if (area > bestArea) { bestArea = area; best = (int)i; }
        }
        return best;
    }

    bool IsOnTarget(const ActiveLayout& layout, const RECT& window)
    {
        const LONGLONG hidden = OverlapArea(window, layout.TargetDesktopRect);
        if (hidden == 0) return false;
        const int best = BestMonitor(layout, window);
        return best < 0 || hidden >= OverlapArea(window, layout.Monitors[best].DesktopRect);
    }

    bool IsStretched(const ActiveLayout& layout, const RECT& window)
    {
        const RECT& t = layout.TargetDesktopRect;
        if (std::abs((window.right - window.left) - (t.right - t.left)) > 2 ||
            std::abs((window.bottom - window.top) - (t.bottom - t.top)) > 2) return false;
        int touched = 0;
        for (const auto& m : layout.Monitors)
        {
            if (AlmostEqual(window, m.DesktopRect)) return false; // one monitor as large as the display
            if (OverlapArea(window, m.DesktopRect) > 0) ++touched;
        }
        return touched >= 2;
    }

    RECT PlaceWindow(const RECT& window, WindowKind kind, const RECT& oldWork, const RECT& newMonitor, const RECT& newWork)
    {
        if (kind == WindowKind::Fullscreen) return newMonitor;
        if (kind == WindowKind::Maximized)
        {
            // Maximized windows overlap the work area by the width of their frame.
            const LONG frame = std::clamp(oldWork.left - window.left, 0L, 32L);
            return RECT{ newWork.left - frame, newWork.top - frame, newWork.right + frame, newWork.bottom + frame };
        }
        const LONG w = std::min(window.right - window.left, newWork.right - newWork.left);
        const LONG h = std::min(window.bottom - window.top, newWork.bottom - newWork.top);
        const LONG x = std::clamp(newWork.left + (window.left - oldWork.left), newWork.left, newWork.right - w);
        const LONG y = std::clamp(newWork.top + (window.top - oldWork.top), newWork.top, newWork.bottom - h);
        return RECT{ x, y, x + w, y + h };
    }

    RECT LimitClip(const RECT& current, const RECT& limit)
    {
        if (Contains(limit, current)) return current;
        const RECT common{ std::max(current.left, limit.left), std::max(current.top, limit.top),
                           std::min(current.right, limit.right), std::min(current.bottom, limit.bottom) };
        return Area(common) > 0 && Area(common) * 2 >= Area(current) ? common : limit;
    }
}
