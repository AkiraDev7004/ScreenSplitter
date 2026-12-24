// ============================================================================
//  ScreenSplitter - updater: signature, versions, damaged downloads, timing
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ScreenSplitter.Core.Updates;
using Xunit;

namespace ScreenSplitter.Tests;

public sealed class UpdateTests : IDisposable
{
    private static readonly RSA Key = RSA.Create(2048);
    private static readonly byte[] Setup = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("new version ", 20000)));
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-update-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServer _server = new();

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private sealed class FakeServer : HttpMessageHandler
    {
        public byte[]? Manifest;
        public byte[] File = Setup;
        public int ManifestRequests, FileRequests;
        public readonly List<string> Urls = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.ToString();
            lock (Urls) Urls.Add(url);
            bool isManifest = url.EndsWith("/update.json");
            if (isManifest) Interlocked.Increment(ref ManifestRequests); else Interlocked.Increment(ref FileRequests);
            if (Manifest == null) throw new HttpRequestException("offline");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(isManifest ? Manifest : File) });
        }
    }

    private static UpdateManifest Release(string version, string name = "ScreenSplitter-Setup.exe") => new(UpdateManifest.ProductName, version,
        new[] { new UpdateFile("win-x64", name, Setup.Length, Convert.ToHexString(SHA256.HashData(Setup))) });

    private Updater Create(string current = "1.2.0.0", bool canInstall = true) => new(_server)
    {
        CurrentVersion = Version.Parse(current), Platform = "win-x64", Folder = _folder, CanInstall = canInstall,
        PublicKey = Convert.ToBase64String(Key.ExportRSAPublicKey()), Interval = TimeSpan.FromMilliseconds(80), RetryInterval = TimeSpan.FromMilliseconds(20),
    };

    [Fact]
    public async Task NewerVersion_IsOnlyReported_UntilTheUserWantsIt()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create();
        await u.CheckNowAsync();
        await u.CheckNowAsync();
        Assert.Equal(UpdateState.Available, u.State);
        Assert.Equal(new Version(1, 3, 0), u.NewVersion);
        Assert.True(UpdateTexts.HasUpdate(u));
        Assert.Equal("Jetzt aktualisieren", UpdateTexts.Button(u));
        Assert.Equal(0, _server.FileRequests);
        Assert.Null(u.OpenVerified());
    }

    [Fact]
    public async Task Download_LoadsAndVerifies()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create();
        Assert.False(await u.DownloadAsync()); // nothing known yet
        await u.CheckNowAsync();
        var percent = new List<int>();
        u.Changed += () => { lock (percent) percent.Add(u.Percent); };
        Assert.True(await u.DownloadAsync());
        Assert.Equal(UpdateState.Ready, u.State);
        Assert.Equal(100, percent[^1]);
        using var file = u.OpenVerified();
        Assert.NotNull(file);
        Assert.Equal(Setup.Length, file.Length);
        Assert.Equal(new[] { Updater.RepositoryUrl + "/releases/latest/download/update.json", Updater.RepositoryUrl + "/releases/download/v1.3.0/ScreenSplitter-Setup.exe" }, _server.Urls);

        // The next check must not load the same file again, neither now nor after a restart.
        await u.CheckNowAsync();
        using var restarted = Create();
        await restarted.CheckNowAsync();
        Assert.True(await restarted.DownloadAsync());
        Assert.Equal(1, _server.FileRequests);
    }

    [Theory]
    [InlineData("1.2.0")]
    [InlineData("1.1.9")]
    [InlineData("0.9")]
    public async Task SameOrOlderVersion_IsIgnored(string version)
    {
        _server.Manifest = Release(version).Sign(Key);
        using var u = Create();
        await u.CheckNowAsync();
        Assert.Equal(UpdateState.UpToDate, u.State);
        Assert.Equal(0, _server.FileRequests);
    }

    [Fact]
    public async Task ForeignSignature_IsRejected()
    {
        using var attacker = RSA.Create(2048);
        _server.Manifest = Release("9.0.0").Sign(attacker);
        using var u = Create();
        await u.CheckNowAsync();
        Assert.Equal(UpdateState.Failed, u.State);
        Assert.Null(u.NewVersion);
        Assert.Equal(0, _server.FileRequests);
    }

    [Fact]
    public void ChangedContent_BreaksTheSignature()
    {
        var parts = System.Text.Json.JsonDocument.Parse(Release("1.3.0").Sign(Key)).RootElement;
        byte[] payload = Convert.FromBase64String(parts.GetProperty("payload").GetString()!);
        payload[Array.IndexOf(payload, (byte)'3')] = (byte)'9';
        string changed = $$"""{"payload":"{{Convert.ToBase64String(payload)}}","signature":"{{parts.GetProperty("signature").GetString()}}"}""";
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Encoding.UTF8.GetBytes(changed), Convert.ToBase64String(Key.ExportRSAPublicKey())));
    }

    [Theory]
    [InlineData("..\\..\\evil.exe")]
    [InlineData("../evil.exe")]
    [InlineData("a/b.exe")]
    [InlineData("C:evil.exe")]
    [InlineData("evil.exe\n")]
    [InlineData(".hidden")]
    public void FileNamesWithPaths_AreRejected(string name) =>
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Release("1.3.0", name).Sign(Key), Convert.ToBase64String(Key.ExportRSAPublicKey())));

    [Fact]
    public async Task ManipulatedOrTruncatedDownload_IsDeleted()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        foreach (byte[] bad in new[] { Setup.Select((b, i) => i == 5 ? (byte)(b ^ 1) : b).ToArray(), Setup[..1000], Setup.Concat(new byte[10]).ToArray() })
        {
            _server.File = bad;
            using var u = Create();
            await u.CheckNowAsync();
            Assert.False(await u.DownloadAsync());
            Assert.Equal(UpdateState.Available, u.State); // the button stays, the user can try again
            Assert.Contains("beschädigt", UpdateTexts.Details(u));
            Assert.Null(u.OpenVerified());
            Assert.Empty(Directory.GetFiles(_folder));
        }
    }

    [Fact]
    public async Task FileReplacedAfterDownload_IsNotInstalled()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create();
        await u.CheckNowAsync();
        Assert.True(await u.DownloadAsync());
        File.WriteAllBytes(u.ReadyFile!, Enumerable.Reverse(Setup).ToArray());
        Assert.Null(u.OpenVerified());
        Assert.Equal(UpdateState.Available, u.State);
        Assert.True(await u.DownloadAsync()); // loads a fresh copy
        using var file = u.OpenVerified();
        Assert.NotNull(file);
        if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.WriteAllText(u.ReadyFile!, "swap while installing"));
    }

    [Fact]
    public async Task CopyThatCannotInstall_OnlyReportsTheVersion()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create(canInstall: false);
        await u.CheckNowAsync();
        Assert.Equal(UpdateState.Available, u.State);
        Assert.False(await u.DownloadAsync());
        Assert.Equal("Download-Seite öffnen", UpdateTexts.Button(u));
        Assert.Equal(0, _server.FileRequests);
    }

    [Fact]
    public async Task ConnectionLostDuringDownload_CanBeRetried()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create();
        await u.CheckNowAsync();
        byte[]? manifest = _server.Manifest;
        _server.Manifest = null; // offline
        Assert.False(await u.DownloadAsync());
        Assert.Equal(UpdateState.Available, u.State);
        Assert.Contains("Verbindung", UpdateTexts.Details(u));
        _server.Manifest = manifest;
        Assert.True(await u.DownloadAsync());
        Assert.Null(u.DownloadError);
    }

    [Fact]
    public async Task ChecksAtStart_Repeats_AndRecoversFromOffline()
    {
        using var u = Create();
        var states = new List<UpdateState>();
        u.Changed += () => { lock (states) states.Add(u.State); };
        u.Start();
        await Until(() => _server.ManifestRequests >= 2);
        Assert.Contains(UpdateState.Failed, states.ToArray());
        _server.Manifest = Release("1.3.0").Sign(Key);
        await Until(() => u.State == UpdateState.Available);
        int before = _server.ManifestRequests;
        await Until(() => _server.ManifestRequests >= before + 2); // keeps looking
        _server.Manifest = null; // offline again: the known update stays
        await Task.Delay(200);
        Assert.Equal(UpdateState.Available, u.State);
        Assert.Equal(0, _server.FileRequests);
    }

    [Fact]
    public async Task SwitchedOff_NeverContactsTheServer_UntilSwitchedOn()
    {
        _server.Manifest = Release("1.3.0").Sign(Key);
        using var u = Create();
        u.Enabled = false;
        u.Start();
        await Task.Delay(300);
        Assert.Equal(0, _server.ManifestRequests);
        u.Enabled = true;
        await Until(() => u.State == UpdateState.Available);
    }

    [Fact]
    public void Defaults_StartAndEvery30Minutes_WithTheRealKey()
    {
        using var u = new Updater(_server);
        Assert.Equal(TimeSpan.FromMinutes(30), u.Interval);
        using var rsa = RSA.Create();
        rsa.ImportRSAPublicKey(Convert.FromBase64String(UpdateManifest.PublicKey), out _);
        Assert.Equal(3072, rsa.KeySize);
        Assert.Contains('-', u.Platform);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition());
    }
}
