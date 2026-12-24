// ============================================================================
//  ScreenSplitter - update of an installed copy on macOS and Linux
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using ScreenSplitter.Desktop.Platform;
using Xunit;

namespace ScreenSplitter.Desktop.Tests;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-inst-" + Guid.NewGuid().ToString("N"));

    public UpdateInstallerTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private static MemoryStream Package(params (string Name, string Content)[] files)
    {
        var result = new MemoryStream();
        using (var gzip = new GZipStream(result, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip))
            foreach (var (name, content) in files)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) });
        result.Position = 0;
        return result;
    }

    [Fact]
    public async Task InstallerOfTheNewVersion_IsStartedWithOurProcessId()
    {
        if (OperatingSystem.IsWindows()) return; // needs /bin/sh
        using var package = Package(("ScreenSplitter-9/install.sh", "echo \"$1 $2\" > \"$(dirname \"$0\")/../../called\"\n"));
        using var p = UpdateInstaller.StartInstallation(package, _folder);
        await p.WaitForExitAsync();
        Assert.Equal($"--update {Environment.ProcessId}", File.ReadAllText(Path.Combine(_folder, "called")).Trim());
    }

    [Fact]
    public void PackageWithoutInstaller_IsAnError() =>
        Assert.Throws<InvalidDataException>(() => UpdateInstaller.StartInstallation(Package(("ScreenSplitter-9/other", "x")), _folder));

    [Fact]
    public void PackageCannotWriteOutsideItsFolder()
    {
        Assert.ThrowsAny<Exception>(() => UpdateInstaller.StartInstallation(Package(("../../evil", "x")), Path.Combine(_folder, "a")));
        Assert.False(File.Exists(Path.Combine(_folder, "evil")));
        Assert.False(File.Exists(Path.Combine(_folder, "a", "evil")));
    }

    [Fact]
    public void UnpackedCopy_DoesNotReplaceItself() => Assert.False(UpdateInstaller.CanInstall);
}
