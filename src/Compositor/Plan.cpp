// ============================================================================
//  ScreenSplitter compositor - plan parser
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#include "Plan.h"
#include <algorithm>
#include <fstream>
#include <sstream>

namespace ss
{
    static std::wstring Utf8ToWide(const std::string& s)
    {
        if (s.empty()) return {};
        int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
        std::wstring w(n, L'\0');
        MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), w.data(), n);
        return w;
    }

    bool Plan::Load(const std::wstring& path, std::wstring& error)
    {
        std::ifstream file(path, std::ios::binary);
        if (!file)
        {
            error = L"plan file not found: " + path;
            return false;
        }

        std::string line;
        int lineNo = 0;
        bool versionOk = false;
        while (std::getline(file, line))
        {
            ++lineNo;
            if (!line.empty() && line.back() == '\r') line.pop_back();
            if (lineNo == 1 && line.size() >= 3 && (unsigned char)line[0] == 0xEF) line = line.substr(3); // BOM
            if (line.empty() || line[0] == '#') continue;

            std::istringstream in(line);
            std::string key;
            in >> key;
            if (key == "version")
            {
                int v = 0;
                in >> v;
                versionOk = v == 1;
            }
            else if (key == "target")
            {
                std::string rest;
                std::getline(in >> std::ws, rest);
                TargetDevicePath = Utf8ToWide(rest);
            }
            else if (key == "lockcursor")
            {
                int on = 1;
                in >> on;
                LockCursor = on != 0;
            }
            else if (key == "picture")
            {
                Picture p;
                in >> p.Brightness >> p.Contrast >> p.Gamma >> p.Vibrance;
                if (!in.fail())
                {
                    Colours.Brightness = std::clamp(p.Brightness, 0, 100);
                    Colours.Contrast = std::clamp(p.Contrast, 0, 100);
                    Colours.Gamma = std::clamp(p.Gamma, 30, 280);
                    Colours.Vibrance = std::clamp(p.Vibrance, 0, 100);
                }
            }
            else if (key == "monitor")
            {
                PlanMonitor m;
                long high = 0;
                unsigned long low = 0;
                int primary = 0;
                in >> m.Slot >> m.OsTargetId >> high >> low >> m.X >> m.Y >> m.Width >> m.Height >> primary;
                if (in.fail())
                {
                    error = L"invalid monitor line " + std::to_wstring(lineNo);
                    return false;
                }
                m.AdapterLuid.HighPart = high;
                m.AdapterLuid.LowPart = low;
                m.Primary = primary != 0;
                Monitors.push_back(m);
            }
        }

        if (!versionOk) { error = L"unsupported plan version"; return false; }
        if (TargetDevicePath.empty()) { error = L"no target display"; return false; }
        if (Monitors.empty()) { error = L"no monitors"; return false; }
        if (PrimaryMonitor() == nullptr) Monitors[0].Primary = true;
        return true;
    }

    const PlanMonitor* Plan::PrimaryMonitor() const
    {
        for (const auto& m : Monitors) if (m.Primary) return &m;
        return nullptr;
    }
}
