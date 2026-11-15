// ============================================================================
//  ScreenSplitter - captures a screenshot of one display for the editor preview
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ScreenSplitter.Core;
using System.Windows.Media.Imaging;
using ScreenSplitter.Core.Displays;
using Drawing = System.Drawing;

namespace ScreenSplitter.App.Services;

internal static class ScreenCapture
{
    /// <summary>
    /// Captures the given display (desktop coordinates are physical pixels because
    /// the process is per-monitor DPI aware). Returns a scaled down frozen bitmap.
    /// </summary>
    public static BitmapSource? Capture(DisplayInfo display, int maxWidth = 1600)
    {
        try
        {
            using var bmp = new Drawing.Bitmap(display.Width, display.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(display.X, display.Y, 0, 0, new Drawing.Size(display.Width, display.Height), Drawing.CopyPixelOperation.SourceCopy);
            }

            Drawing.Bitmap source = bmp;
            Drawing.Bitmap? scaled = null;
            if (display.Width > maxWidth)
            {
                int h = (int)((long)display.Height * maxWidth / display.Width);
                scaled = new Drawing.Bitmap(maxWidth, h);
                using var g = Drawing.Graphics.FromImage(scaled);
                g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(bmp, 0, 0, maxWidth, h);
                source = scaled;
            }

            IntPtr hBitmap = source.GetHbitmap();
            try
            {
                var result = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                result.Freeze();
                return result;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
                scaled?.Dispose();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or ExternalException)
        {
            Log.Warn($"Screen capture of {display.GdiName} failed: {ex.Message}");
            return null;
        }
    }
}
