// ============================================================================
//  ScreenSplitter IddCx driver - EDID generation
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Every virtual monitor gets its own EDID 1.4 base block with
//    * manufacturer "SSP", product 0x5353
//    * serial number = slot + 1 (gives Windows a stable identity per slot,
//      so per-monitor settings like scaling are remembered)
//    * monitor name "ScreenSplit N"
//    * a detailed timing descriptor for the requested resolution
// ============================================================================
#include "Driver.h"
#include <cstdio>
#include <cstring>

namespace ScreenSplitter::Driver
{
    namespace
    {
        constexpr BYTE kHeader[8] = { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 };
        constexpr UINT16 kProductCode = 0x5353;

        // Manufacturer ID "SSP": three 5-bit letters (A=1), big endian.
        constexpr UINT16 kManufacturer = ((('S' - 'A' + 1) << 10) | (('S' - 'A' + 1) << 5) | ('P' - 'A' + 1));

        void WriteTextDescriptor(BYTE* d, BYTE tag, const char* text)
        {
            memset(d, 0, 18);
            d[3] = tag;
            size_t len = strlen(text);
            if (len > 13) len = 13;
            memcpy(d + 5, text, len);
            if (len < 13)
            {
                d[5 + len] = 0x0A; // line feed terminator
                for (size_t i = len + 1; i < 13; ++i) d[5 + i] = 0x20;
            }
        }

        void WriteDetailedTiming(BYTE* d, UINT width, UINT height, UINT refresh)
        {
            // The EDID DTD can describe at most 4095x4095. Larger monitors are
            // still fully supported because the driver reports its modes
            // directly to IddCx (see EvtIddCxParseMonitorDescription); the DTD
            // is informational only and is clamped in that case.
            if (width > 4095 || height > 4095)
            {
                width = 1920; height = 1080;
            }

            // CVT reduced-blanking style timing.
            const UINT hBlank = 160, hFront = 48, hSync = 32;
            UINT vBlank = (height * 35 + 999) / 1000;
            if (vBlank < 23) vBlank = 23;
            const UINT vFront = 3, vSync = 5;

            // Pixel clock in 10 kHz units must fit in 16 bits; lower the
            // refresh used for the DTD if necessary.
            UINT64 clock = 0;
            for (UINT r = refresh; r >= 24; --r)
            {
                clock = (UINT64)(width + hBlank) * (height + vBlank) * r / 10000ULL;
                if (clock <= 0xFFFF) break;
            }
            if (clock > 0xFFFF) clock = 0xFFFF;

            const UINT hMm = width * 254 / 960;  // ~96 DPI physical size in mm
            const UINT vMm = height * 254 / 960;

            d[0] = (BYTE)(clock & 0xFF);
            d[1] = (BYTE)(clock >> 8);
            d[2] = (BYTE)(width & 0xFF);
            d[3] = (BYTE)(hBlank & 0xFF);
            d[4] = (BYTE)(((width >> 8) & 0x0F) << 4 | ((hBlank >> 8) & 0x0F));
            d[5] = (BYTE)(height & 0xFF);
            d[6] = (BYTE)(vBlank & 0xFF);
            d[7] = (BYTE)(((height >> 8) & 0x0F) << 4 | ((vBlank >> 8) & 0x0F));
            d[8] = (BYTE)(hFront & 0xFF);
            d[9] = (BYTE)(hSync & 0xFF);
            d[10] = (BYTE)(((vFront & 0x0F) << 4) | (vSync & 0x0F));
            d[11] = (BYTE)((((hFront >> 8) & 0x03) << 6) | (((hSync >> 8) & 0x03) << 4) |
                           (((vFront >> 4) & 0x03) << 2) | ((vSync >> 4) & 0x03));
            d[12] = (BYTE)(hMm & 0xFF);
            d[13] = (BYTE)(vMm & 0xFF);
            d[14] = (BYTE)((((hMm >> 8) & 0x0F) << 4) | ((vMm >> 8) & 0x0F));
            d[15] = 0;
            d[16] = 0;
            d[17] = 0x1E; // digital separate sync, +H +V
        }
    }

    void BuildEdid(UINT slot, const SS_MONITOR_DESC& desc, BYTE (&edid)[EdidSize])
    {
        memset(edid, 0, sizeof(edid));
        memcpy(edid, kHeader, sizeof(kHeader));

        edid[8] = (BYTE)(kManufacturer >> 8);
        edid[9] = (BYTE)(kManufacturer & 0xFF);
        edid[10] = (BYTE)(kProductCode & 0xFF);
        edid[11] = (BYTE)(kProductCode >> 8);

        const UINT32 serial = slot + 1;
        edid[12] = (BYTE)(serial & 0xFF);
        edid[13] = (BYTE)((serial >> 8) & 0xFF);
        edid[14] = (BYTE)((serial >> 16) & 0xFF);
        edid[15] = (BYTE)((serial >> 24) & 0xFF);

        edid[16] = 1;              // week of manufacture
        edid[17] = 2026 - 1990;    // year of manufacture
        edid[18] = 1;              // EDID version 1
        edid[19] = 4;              // revision 4

        edid[20] = 0xA5;           // digital, 8 bpc, DisplayPort
        UINT hCm = desc.Width * 254 / 9600;   // ~96 DPI
        UINT vCm = desc.Height * 254 / 9600;
        edid[21] = (BYTE)(hCm > 255 ? 255 : (hCm == 0 ? 1 : hCm));
        edid[22] = (BYTE)(vCm > 255 ? 255 : (vCm == 0 ? 1 : vCm));
        edid[23] = 0x78;           // gamma 2.2
        edid[24] = 0x06;           // sRGB default, preferred timing is native

        // sRGB chromaticity coordinates
        const BYTE chroma[10] = { 0xEE, 0x91, 0xA3, 0x54, 0x4C, 0x99, 0x26, 0x0F, 0x50, 0x54 };
        memcpy(edid + 25, chroma, sizeof(chroma));

        // 35..37 established timings: none. 38..53 standard timings: unused.
        for (int i = 38; i < 54; ++i) edid[i] = 0x01;

        WriteDetailedTiming(edid + 54, desc.Width, desc.Height, desc.RefreshHz);

        char name[16];
        sprintf_s(name, "ScreenSplit %u", slot + 1);
        WriteTextDescriptor(edid + 72, 0xFC, name);

        char serialText[16];
        sprintf_s(serialText, "SSP-%04u", slot + 1);
        WriteTextDescriptor(edid + 90, 0xFF, serialText);

        // Dummy descriptor
        memset(edid + 108, 0, 18);
        edid[108 + 3] = 0x10;

        edid[126] = 0; // no extension blocks

        BYTE sum = 0;
        for (int i = 0; i < 127; ++i) sum = (BYTE)(sum + edid[i]);
        edid[127] = (BYTE)(0x100 - sum);
    }

    bool TryGetSlotFromEdid(const void* data, UINT size, UINT& slot)
    {
        if (data == nullptr || size < EdidSize) return false;
        const BYTE* e = static_cast<const BYTE*>(data);
        if (memcmp(e, kHeader, sizeof(kHeader)) != 0) return false;
        if (e[8] != (BYTE)(kManufacturer >> 8) || e[9] != (BYTE)(kManufacturer & 0xFF)) return false;
        const UINT32 serial = (UINT32)e[12] | ((UINT32)e[13] << 8) | ((UINT32)e[14] << 16) | ((UINT32)e[15] << 24);
        if (serial == 0 || serial > SS_MAX_MONITORS) return false;
        slot = serial - 1;
        return true;
    }
}
