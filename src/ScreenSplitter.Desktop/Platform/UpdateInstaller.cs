// ============================================================================
//  ScreenSplitter for macOS and Linux - installs a verified update
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Linux: unpacks the package and lets its install.sh replace the program after it
//  has ended. The layout stays active meanwhile, the X server holds it.
//  macOS: only opens the download page. Without an Apple developer certificate every
//  new version counts as a different program and loses the screen recording permission.
// ============================================================================
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Updates;

namespace ScreenSplitter.Desktop.Platform;

public static class UpdateInstaller
{
    /// <summary>Only the copy installed by install.sh replaces itself, not one that was just unpacked.</summary>
    public static bool CanInstall => OperatingSystem.IsLinux() && string.Equals(
        Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "screensplitter"), StringComparison.Ordinal);

    public static void OpenReleasePage() =>
        Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open", Updater.ReleasePage) { UseShellExecute = false })?.Dispose();

    /// <summary>
    /// Unpacks the package and starts its installer, which waits for this process to end
    /// and starts the new version afterwards.
    /// </summary>
    public static Process StartInstallation(Stream package, string folder)
    {
        string target = Path.Combine(folder, "unpacked");
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(target);
        using (var gzip = new GZipStream(package, CompressionMode.Decompress))
            TarFile.ExtractToDirectory(gzip, target, overwriteFiles: false);

        string script = Directory.EnumerateDirectories(target).Select(d => Path.Combine(d, "install.sh")).FirstOrDefault(File.Exists)
                        ?? throw new InvalidDataException("Im Update-Paket fehlt install.sh.");
        Log.Info("Installing update with " + script);
        var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("--update");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        return Process.Start(psi) ?? throw new IOException("install.sh konnte nicht gestartet werden.");
    }
}
