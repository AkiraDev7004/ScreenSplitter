// ============================================================================
//  ScreenSplitter - looks for updates at start and every 30 minutes
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ScreenSplitter.Core.Updates;

public enum UpdateState
{
    /// <summary>Not checked yet.</summary>
    Idle,
    Checking,
    UpToDate,
    /// <summary>A newer version exists, but this copy cannot install it by itself.</summary>
    Available,
    Downloading,
    /// <summary>Downloaded and verified, waits for the user.</summary>
    Ready,
    /// <summary>Offline or a damaged download; tried again soon.</summary>
    Failed,
}

/// <summary>
/// Checks, downloads and verifies updates in the background. It never installs anything:
/// that removes the virtual monitors for a moment, so the user decides when.
/// </summary>
public sealed class Updater : IDisposable
{
    public const string RepositoryUrl = "https://github.com/AkiraDev7004/ScreenSplitter";
    public const string ReleasePage = RepositoryUrl + "/releases/latest";

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private volatile bool _enabled = true;
    private bool _started;

    public Updater(HttpMessageHandler? handler = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // large files on slow lines; limited by stalls instead
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenSplitter-Updater");
    }

    // ----- settings, replaced by tests
    public Version CurrentVersion { get; init; } = UpdateManifest.Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));
    public string Platform { get; init; } = RuntimeInformation.RuntimeIdentifier;
    public string PublicKey { get; init; } = UpdateManifest.PublicKey;
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Per user and not in ProgramData, so other users cannot touch the files.</summary>
    public string Folder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "ScreenSplitter", "Updates");
    /// <summary>False: only report new versions (portable copy, macOS).</summary>
    public bool CanInstall { get; init; }

    // ----- state
    public UpdateState State { get; private set; }
    public Version? NewVersion { get; private set; }
    /// <summary>Verified file for this system while <see cref="State"/> is <see cref="UpdateState.Ready"/>.</summary>
    public string? ReadyFile { get; private set; }
    private UpdateFile? _file;

    /// <summary>Raised on a background thread after every change of <see cref="State"/>.</summary>
    public event Action? Changed;

    /// <summary>Automatic checks on or off. <see cref="CheckNowAsync"/> works in both cases.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            bool turnedOn = value && !_enabled;
            _enabled = value;
            if (turnedOn && _started) _ = CheckNowAsync();
        }
    }

    /// <summary>Checks now and then every <see cref="Interval"/>.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    if (_enabled) await CheckNowAsync();
                    await Task.Delay(State == UpdateState.Failed ? RetryInterval : Interval, _stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>One complete check including the download. Never throws.</summary>
    public async Task CheckNowAsync()
    {
        try { await _lock.WaitAsync(_stop.Token); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
        try
        {
            if (State != UpdateState.Ready) Set(UpdateState.Checking);
            var manifest = UpdateManifest.Parse(await GetManifestAsync(), PublicKey);
            var version = manifest.ParsedVersion;
            if (version <= UpdateManifest.Normalize(CurrentVersion)) { ReadyFile = null; NewVersion = null; Set(UpdateState.UpToDate); return; }

            var file = manifest.FileFor(Platform);
            if (State == UpdateState.Ready && NewVersion == version && File.Exists(ReadyFile)) return;
            ReadyFile = null;
            NewVersion = version;
            if (!CanInstall || file == null) { Set(UpdateState.Available); return; }

            Set(UpdateState.Downloading);
            string path = await DownloadAsync(manifest, file);
            _file = file;
            ReadyFile = path;
            Set(UpdateState.Ready);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Warn("Update check failed: " + ex.Message);
            // An update that is already downloaded stays available while offline.
            if (State != UpdateState.Ready || !File.Exists(ReadyFile)) Set(UpdateState.Failed);
        }
        catch (Exception ex) { Log.Error("Update check failed", ex); Set(UpdateState.Failed); }
        finally { _lock.Release(); }
    }

    /// <summary>
    /// Verifies the downloaded file again and keeps it open, so that nobody can replace it
    /// between this check and the installation. Null if it is damaged or gone.
    /// </summary>
    public FileStream? OpenVerified()
    {
        if (ReadyFile is not { } path || _file is not { } file) return null;
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length == file.Size && Matches(SHA256.HashData(stream), file)) { stream.Position = 0; return stream; }
            Log.Warn("The downloaded update was changed: " + path);
        }
        catch (IOException ex) { Log.Warn("The downloaded update is not readable: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Log.Warn("The downloaded update is not readable: " + ex.Message); }
        stream?.Dispose();
        ReadyFile = null;
        Set(UpdateState.Failed);
        return null;
    }

    private async Task<byte[]> GetManifestAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        // "latest" is a plain redirect: no API, no account, no request limit.
        using var response = await _http.GetAsync(ReleasePage + "/download/update.json", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        for (int n; (n = await stream.ReadAsync(chunk, timeout.Token)) > 0;)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > 100_000) throw new InvalidDataException("update.json is too large.");
        }
        return buffer.ToArray();
    }

    private async Task<string> DownloadAsync(UpdateManifest manifest, UpdateFile file)
    {
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, file.Name), part = path + ".part";
        foreach (string old in Directory.EnumerateFiles(Folder, "ScreenSplitter-*"))
            if (old != path) try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        if (File.Exists(path))
        {
            await using var existing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (existing.Length == file.Size && Matches(await SHA256.HashDataAsync(existing, _stop.Token), file)) return path;
        }

        Log.Info($"Downloading update {manifest.Version} ({file.Name})");
        try
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            stall.CancelAfter(StallTimeout);
            using var response = await _http.GetAsync($"{RepositoryUrl}/releases/download/v{manifest.Version}/{file.Name}", HttpCompletionOption.ResponseHeadersRead, stall.Token);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(stall.Token))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var chunk = new byte[81920];
                for (int n; (n = await source.ReadAsync(chunk, stall.Token)) > 0;)
                {
                    stall.CancelAfter(StallTimeout);
                    total += n;
                    if (total > file.Size) throw new InvalidDataException("The download is larger than announced.");
                    hash.AppendData(chunk, 0, n);
                    await target.WriteAsync(chunk.AsMemory(0, n), stall.Token);
                }
            }
            if (total != file.Size) throw new InvalidDataException("The download is incomplete.");
            if (!Matches(hash.GetHashAndReset(), file)) throw new InvalidDataException("The download does not match the signed checksum.");
            File.Move(part, path, overwrite: true);
            Log.Info($"Update {manifest.Version} downloaded and verified");
            return path;
        }
        catch
        {
            try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static bool Matches(byte[] hash, UpdateFile file) => Convert.ToHexString(hash).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);

    private void Set(UpdateState state)
    {
        State = state;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
