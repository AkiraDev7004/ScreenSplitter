// ============================================================================
//  ScreenSplitter compositor - display topology
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Placement rules (all in Windows desktop coordinates):
//    * T0 = original position of the physical display that is split.
//    * Virtual monitor i is placed at T0 + (x_i, y_i). Because every virtual
//      monitor has exactly the pixel size of its rectangle, the virtual desktop
//      maps 1:1 onto the physical screen -> no scaling, trivial mouse mapping.
//    * The physical display itself is moved next to the virtual block (below,
//      right, left or above - whatever does not overlap another display). The
//      compositor covers it and keeps the mouse out of it.
//    * Other physical displays keep their position.
//    * Everything is shifted so that the primary virtual monitor is at (0,0).
// ============================================================================
#include "Topology.h"
#include <algorithm>
#include <fstream>

namespace ss
{
    static bool LuidEqual(const LUID& a, const LUID& b) { return a.LowPart == b.LowPart && a.HighPart == b.HighPart; }

    bool QueryConfig(UINT32 flags, DisplayConfig& config)
    {
        for (int attempt = 0; attempt < 5; ++attempt)
        {
            UINT32 pathCount = 0, modeCount = 0;
            LONG err = GetDisplayConfigBufferSizes(flags, &pathCount, &modeCount);
            if (err != ERROR_SUCCESS)
            {
                SS_ERROR(L"GetDisplayConfigBufferSizes failed: %ld", err);
                return false;
            }
            config.Paths.resize(pathCount);
            config.Modes.resize(modeCount);
            err = QueryDisplayConfig(flags, &pathCount, config.Paths.data(), &modeCount, config.Modes.data(), nullptr);
            if (err == ERROR_INSUFFICIENT_BUFFER) continue;
            if (err != ERROR_SUCCESS)
            {
                SS_ERROR(L"QueryDisplayConfig failed: %ld", err);
                return false;
            }
            config.Paths.resize(pathCount);
            config.Modes.resize(modeCount);
            return true;
        }
        return false;
    }

    std::wstring GetGdiName(LUID adapter, UINT32 sourceId)
    {
        DISPLAYCONFIG_SOURCE_DEVICE_NAME name = {};
        name.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        name.header.size = sizeof(name);
        name.header.adapterId = adapter;
        name.header.id = sourceId;
        return DisplayConfigGetDeviceInfo(&name.header) == ERROR_SUCCESS ? name.viewGdiDeviceName : L"";
    }

    std::wstring GetMonitorDevicePath(LUID adapter, UINT32 targetId)
    {
        DISPLAYCONFIG_TARGET_DEVICE_NAME name = {};
        name.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
        name.header.size = sizeof(name);
        name.header.adapterId = adapter;
        name.header.id = targetId;
        return DisplayConfigGetDeviceInfo(&name.header) == ERROR_SUCCESS ? name.monitorDevicePath : L"";
    }

    static bool IsScreenSplitterPath(const std::wstring& devicePath)
    {
        std::wstring upper = devicePath;
        std::transform(upper.begin(), upper.end(), upper.begin(), ::towupper);
        return upper.find(L"SSP5353") != std::wstring::npos;
    }

    void LogTopology(const wchar_t* title)
    {
        DisplayConfig cfg;
        if (!QueryConfig(QDC_ONLY_ACTIVE_PATHS, cfg)) return;
        SS_INFO(L"--- %s: %zu active path(s)", title, cfg.Paths.size());
        for (const auto& p : cfg.Paths)
        {
            if (p.sourceInfo.modeInfoIdx >= cfg.Modes.size()) continue;
            const auto& sm = cfg.Modes[p.sourceInfo.modeInfoIdx].sourceMode;
            SS_INFO(L"    %s  %ux%u at (%ld,%ld)  target %u  %s",
                    GetGdiName(p.sourceInfo.adapterId, p.sourceInfo.id).c_str(), sm.width, sm.height,
                    sm.position.x, sm.position.y, p.targetInfo.id,
                    GetMonitorDevicePath(p.targetInfo.adapterId, p.targetInfo.id).c_str());
        }
    }

    // ---------------------------------------------------------------- snapshot
    namespace
    {
        constexpr UINT32 kSnapshotMagic = 0x53534350; // 'SSCP'
        constexpr UINT32 kSnapshotVersion = 1;
    }

    bool SaveSnapshot(const std::wstring& file)
    {
        DisplayConfig cfg;
        if (!QueryConfig(QDC_ONLY_ACTIVE_PATHS, cfg)) return false;

        // Never store a configuration that already contains our monitors.
        for (const auto& p : cfg.Paths)
        {
            if (IsScreenSplitterPath(GetMonitorDevicePath(p.targetInfo.adapterId, p.targetInfo.id)))
            {
                SS_WARN(L"Snapshot skipped: configuration already contains ScreenSplitter monitors");
                return false;
            }
        }

        std::ofstream out(file, std::ios::binary | std::ios::trunc);
        if (!out) return false;
        UINT32 header[4] = { kSnapshotMagic, kSnapshotVersion, (UINT32)cfg.Paths.size(), (UINT32)cfg.Modes.size() };
        out.write(reinterpret_cast<const char*>(header), sizeof(header));
        out.write(reinterpret_cast<const char*>(cfg.Paths.data()), cfg.Paths.size() * sizeof(DISPLAYCONFIG_PATH_INFO));
        out.write(reinterpret_cast<const char*>(cfg.Modes.data()), cfg.Modes.size() * sizeof(DISPLAYCONFIG_MODE_INFO));
        SS_INFO(L"Display snapshot saved (%zu paths) to %s", cfg.Paths.size(), file.c_str());
        return out.good();
    }

    bool RestoreSnapshot(const std::wstring& file)
    {
        std::ifstream in(file, std::ios::binary);
        if (!in)
        {
            SS_WARN(L"No snapshot %s", file.c_str());
            return false;
        }
        UINT32 header[4] = {};
        in.read(reinterpret_cast<char*>(header), sizeof(header));
        if (!in || header[0] != kSnapshotMagic || header[1] != kSnapshotVersion || header[2] > 64 || header[3] > 256)
        {
            SS_ERROR(L"Invalid snapshot file");
            return false;
        }
        DisplayConfig cfg;
        cfg.Paths.resize(header[2]);
        cfg.Modes.resize(header[3]);
        in.read(reinterpret_cast<char*>(cfg.Paths.data()), cfg.Paths.size() * sizeof(DISPLAYCONFIG_PATH_INFO));
        in.read(reinterpret_cast<char*>(cfg.Modes.data()), cfg.Modes.size() * sizeof(DISPLAYCONFIG_MODE_INFO));
        if (!in) return false;

        LONG err = SetDisplayConfig((UINT32)cfg.Paths.size(), cfg.Paths.data(), (UINT32)cfg.Modes.size(), cfg.Modes.data(),
                                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES);
        if (err != ERROR_SUCCESS)
        {
            SS_WARN(L"Restoring snapshot failed (%ld), falling back to the Windows database configuration", err);
            err = SetDisplayConfig(0, nullptr, 0, nullptr, SDC_APPLY | SDC_USE_DATABASE_CURRENT);
        }
        SS_INFO(L"Snapshot restore result: %ld", err);
        return err == ERROR_SUCCESS;
    }

    // ------------------------------------------------------------------- apply
    namespace
    {
        struct PathRefs
        {
            int TargetPath = -1;
            std::vector<int> VirtualPaths; // per plan monitor
        };

        bool FindPaths(const DisplayConfig& cfg, const Plan& plan, PathRefs& refs)
        {
            refs = {};
            refs.VirtualPaths.assign(plan.Monitors.size(), -1);
            for (int i = 0; i < (int)cfg.Paths.size(); ++i)
            {
                const auto& p = cfg.Paths[i];
                if (!(p.flags & DISPLAYCONFIG_PATH_ACTIVE)) continue;
                if (p.sourceInfo.modeInfoIdx == DISPLAYCONFIG_PATH_MODE_IDX_INVALID) continue;

                for (size_t m = 0; m < plan.Monitors.size(); ++m)
                {
                    if (LuidEqual(p.targetInfo.adapterId, plan.Monitors[m].AdapterLuid) && p.targetInfo.id == plan.Monitors[m].OsTargetId)
                        refs.VirtualPaths[m] = i;
                }
                if (refs.TargetPath < 0 &&
                    _wcsicmp(GetMonitorDevicePath(p.targetInfo.adapterId, p.targetInfo.id).c_str(), plan.TargetDevicePath.c_str()) == 0)
                {
                    refs.TargetPath = i;
                }
            }
            if (refs.TargetPath < 0) return false;
            for (int v : refs.VirtualPaths) if (v < 0) return false;
            return true;
        }

        RECT SourceRect(const DisplayConfig& cfg, int pathIndex)
        {
            const auto& sm = cfg.Modes[cfg.Paths[pathIndex].sourceInfo.modeInfoIdx].sourceMode;
            return RECT{ sm.position.x, sm.position.y, sm.position.x + (LONG)sm.width, sm.position.y + (LONG)sm.height };
        }

        bool Overlaps(const RECT& a, const RECT& b)
        {
            return a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
        }
    }

    bool ResolveLayout(const Plan& plan, ActiveLayout& result, std::wstring& error)
    {
        DisplayConfig cfg;
        if (!QueryConfig(QDC_ONLY_ACTIVE_PATHS, cfg)) { error = L"QueryDisplayConfig failed"; return false; }
        PathRefs refs;
        if (!FindPaths(cfg, plan, refs)) { error = L"virtual or physical display not active"; return false; }

        result = {};
        const auto& tp = cfg.Paths[refs.TargetPath];
        result.TargetGdiName = GetGdiName(tp.sourceInfo.adapterId, tp.sourceInfo.id);
        result.TargetDesktopRect = SourceRect(cfg, refs.TargetPath);
        result.TargetAdapterLuid = tp.targetInfo.adapterId;

        for (size_t m = 0; m < plan.Monitors.size(); ++m)
        {
            const auto& p = cfg.Paths[refs.VirtualPaths[m]];
            ActiveMonitor am;
            am.Plan = plan.Monitors[m];
            am.GdiName = GetGdiName(p.sourceInfo.adapterId, p.sourceInfo.id);
            am.DesktopRect = SourceRect(cfg, refs.VirtualPaths[m]);
            result.Monitors.push_back(am);
        }

        int physicalOthers = 0;
        for (int i = 0; i < (int)cfg.Paths.size(); ++i)
        {
            if (i == refs.TargetPath) continue;
            if (std::find(refs.VirtualPaths.begin(), refs.VirtualPaths.end(), i) != refs.VirtualPaths.end()) continue;
            if (!IsScreenSplitterPath(GetMonitorDevicePath(cfg.Paths[i].targetInfo.adapterId, cfg.Paths[i].targetInfo.id))) ++physicalOthers;
        }
        result.TargetIsOnlyPhysicalDisplay = physicalOthers == 0;
        return true;
    }

    bool ApplyPlan(const Plan& plan, ActiveLayout& result, std::wstring& error)
    {
        DisplayConfig cfg;
        PathRefs refs;
        bool found = false;

        // New monitors are normally activated by Windows in "extend" mode. If
        // they are not active yet, wait a little and finally force "extend".
        for (int attempt = 0; attempt < 20 && !found; ++attempt)
        {
            if (!QueryConfig(QDC_ONLY_ACTIVE_PATHS, cfg)) { error = L"QueryDisplayConfig failed"; return false; }
            found = FindPaths(cfg, plan, refs);
            if (found) break;
            if (attempt == 6)
            {
                SS_INFO(L"Virtual monitors not active yet - forcing extend topology");
                SetDisplayConfig(0, nullptr, 0, nullptr, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            }
            Sleep(500);
        }
        if (!found)
        {
            error = refs.TargetPath < 0 ? L"the physical display of the layout is not connected/active"
                                        : L"the virtual monitors did not become active";
            return false;
        }

        // ---- compute new positions
        const RECT t0 = SourceRect(cfg, refs.TargetPath);
        const LONG tw = t0.right - t0.left, th = t0.bottom - t0.top;

        std::vector<RECT> others;
        for (int i = 0; i < (int)cfg.Paths.size(); ++i)
        {
            if (i == refs.TargetPath) continue;
            if (std::find(refs.VirtualPaths.begin(), refs.VirtualPaths.end(), i) != refs.VirtualPaths.end()) continue;
            others.push_back(SourceRect(cfg, i));
        }

        std::vector<POINT> virtualPos(plan.Monitors.size());
        RECT block{ LONG_MAX, LONG_MAX, LONG_MIN, LONG_MIN };
        for (size_t m = 0; m < plan.Monitors.size(); ++m)
        {
            const auto& pm = plan.Monitors[m];
            virtualPos[m] = POINT{ t0.left + pm.X, t0.top + pm.Y };
            block.left = std::min(block.left, virtualPos[m].x);
            block.top = std::min(block.top, virtualPos[m].y);
            block.right = std::max(block.right, (LONG)(virtualPos[m].x + pm.Width));
            block.bottom = std::max(block.bottom, (LONG)(virtualPos[m].y + pm.Height));
        }

        // Candidate places for the physical display, touching the virtual block.
        const POINT candidates[] = {
            { block.left, block.bottom },          // below
            { block.right, block.top },            // right
            { block.left - tw, block.top },        // left
            { block.left, block.top - th },        // above
        };
        POINT targetPos = candidates[0];
        bool placed = false;
        for (const auto& c : candidates)
        {
            RECT r{ c.x, c.y, c.x + tw, c.y + th };
            bool free = true;
            for (const auto& o : others) if (Overlaps(r, o)) { free = false; break; }
            if (free) { targetPos = c; placed = true; break; }
        }
        if (!placed)
        {
            LONG maxBottom = block.bottom;
            for (const auto& o : others) maxBottom = std::max(maxBottom, o.bottom);
            targetPos = POINT{ block.left, maxBottom };
        }

        // Shift so that the primary virtual monitor is at (0,0).
        const PlanMonitor* primary = plan.PrimaryMonitor();
        size_t primaryIdx = primary ? (size_t)(primary - plan.Monitors.data()) : 0;
        const POINT shift{ -virtualPos[primaryIdx].x, -virtualPos[primaryIdx].y };

        // ---- write positions into the mode array
        for (size_t m = 0; m < plan.Monitors.size(); ++m)
        {
            auto& sm = cfg.Modes[cfg.Paths[refs.VirtualPaths[m]].sourceInfo.modeInfoIdx].sourceMode;
            sm.position.x = virtualPos[m].x + shift.x;
            sm.position.y = virtualPos[m].y + shift.y;
            if (sm.width != (UINT32)plan.Monitors[m].Width || sm.height != (UINT32)plan.Monitors[m].Height)
            {
                SS_WARN(L"Monitor slot %u has mode %ux%u, expected %dx%d", plan.Monitors[m].Slot, sm.width, sm.height,
                        plan.Monitors[m].Width, plan.Monitors[m].Height);
            }
        }
        {
            auto& sm = cfg.Modes[cfg.Paths[refs.TargetPath].sourceInfo.modeInfoIdx].sourceMode;
            sm.position.x = targetPos.x + shift.x;
            sm.position.y = targetPos.y + shift.y;
        }
        for (int i = 0; i < (int)cfg.Paths.size(); ++i)
        {
            if (i == refs.TargetPath) continue;
            if (std::find(refs.VirtualPaths.begin(), refs.VirtualPaths.end(), i) != refs.VirtualPaths.end()) continue;
            auto& sm = cfg.Modes[cfg.Paths[i].sourceInfo.modeInfoIdx].sourceMode;
            sm.position.x += shift.x;
            sm.position.y += shift.y;
        }

        LONG err = SetDisplayConfig((UINT32)cfg.Paths.size(), cfg.Paths.data(), (UINT32)cfg.Modes.size(), cfg.Modes.data(),
                                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES);
        if (err != ERROR_SUCCESS)
        {
            error = L"SetDisplayConfig failed: " + std::to_wstring(err);
            return false;
        }

        // Windows applies asynchronously; give it a moment, then verify.
        for (int attempt = 0; attempt < 10; ++attempt)
        {
            Sleep(attempt == 0 ? 300 : 500);
            if (!ResolveLayout(plan, result, error)) continue;

            bool exact = true;
            for (size_t m = 0; m < result.Monitors.size(); ++m)
            {
                const auto& r = result.Monitors[m].DesktopRect;
                if (r.left != virtualPos[m].x + shift.x || r.top != virtualPos[m].y + shift.y) exact = false;
            }
            if (exact)
            {
                LogTopology(L"Layout applied");
                return true;
            }
        }

        // Windows may have adjusted positions (e.g. gaps). The compositor maps
        // using the real positions, so this still works - just log it.
        LogTopology(L"Layout applied (adjusted by Windows)");
        return ResolveLayout(plan, result, error);
    }
}
