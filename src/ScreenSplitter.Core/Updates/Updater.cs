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
    /// <summary>A newer version exists. Nothing is loaded until the user wants it.</summary>
    Available,
    Downloading,
    /// <summary>Downloaded and verified, can be installed.</summary>
    Ready,
    /// <summary>The check failed (offline); tried again soon.</summary>
    Failed,
}

/// <summary>
/// Looks for updates in the background and only reports them. The download starts with
/// <see cref="DownloadAsync()"/>, when the user has clicked on "update".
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
    /// <summary>False: this copy cannot update itself (portable copy, macOS), the user gets the download page.</summary>
    public bool CanInstall { get; init; }

    // ----- state
    public UpdateState State { get; private set; }
    public Version? NewVersion { get; private set; }
    /// <summary>Verified file for this system while <see cref="State"/> is <see cref="UpdateState.Ready"/>.</summary>
    public string? ReadyFile { get; private set; }
    /// <summary>Progress of the download in percent.</summary>
    public int Percent { get; private set; }
    /// <summary>Why the last download did not work, null if it did or none was tried.</summary>
    public string? DownloadError { get; private set; }
    private UpdateManifest? _manifest;
    private UpdateFile? _file;

    /// <summary>Raised on a background thread after every change of <see cref="State"/> or <see cref="Percent"/>.</summary>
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

    private bool KnowsUpdate => State is UpdateState.Available or UpdateState.Ready;

    /// <summary>Looks for a newer version. Loads only the small update.json. Never throws.</summary>
    public async Task CheckNowAsync()
    {
        if (!await EnterAsync()) return;
        try
        {
            if (!KnowsUpdate) Set(UpdateState.Checking); // a known update stays visible meanwhile
            var manifest = UpdateManifest.Parse(await GetManifestAsync(), PublicKey);
            var version = manifest.ParsedVersion;
            if (version <= UpdateManifest.Normalize(CurrentVersion))
            {
                _manifest = null; _file = null; ReadyFile = null; NewVersion = null;
                Set(UpdateState.UpToDate);
                return;
            }
            if (KnowsUpdate && NewVersion == version && (State != UpdateState.Ready || File.Exists(ReadyFile))) return;

            _manifest = manifest;
            _file = manifest.FileFor(Platform);
            ReadyFile = null;
            DownloadError = null;
            NewVersion = version;
            Set(UpdateState.Available);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Warn("Update check failed: " + ex.Message);
            if (!KnowsUpdate) Set(UpdateState.Failed); // an update that is already known stays while offline
        }
        finally { Leave(); }
    }

    /// <summary>True if this copy can load and install the new version by itself.</summary>
    public bool CanDownload => CanInstall && _file != null;

    /// <summary>
    /// Loads and verifies the new version after the user asked for it. True if it is ready to be
    /// installed; otherwise <see cref="DownloadError"/> says why and the user can try again.
    /// </summary>
    public async Task<bool> DownloadAsync()
    {
        if (!await EnterAsync()) return false;
        try
        {
            if (State == UpdateState.Ready && File.Exists(ReadyFile)) return true;
            if (State is not (UpdateState.Available or UpdateState.Ready) || !CanInstall || _manifest is not { } manifest || _file is not { } file) return false;
            Percent = 0;
            DownloadError = null;
            Set(UpdateState.Downloading);
            ReadyFile = await DownloadAsync(manifest, file);
            Set(UpdateState.Ready);
            return true;
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            Log.Warn("Update download failed: " + ex.Message);
            DownloadError = ex switch
            {
                InvalidDataException => "Die geladene Datei ist beschädigt.",
                IOException or UnauthorizedAccessException when ex.InnerException == null => "Die Datei konnte nicht gespeichert werden.",
                _ => "Die Verbindung zu GitHub ist abgebrochen.",
            };
            Set(UpdateState.Available);
            return false;
        }
        finally { Leave(); }
    }

    private async Task<bool> EnterAsync()
    {
        try { await _lock.WaitAsync(_stop.Token); return true; }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return false; }
    }

    private void Leave() => _lock.Release();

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
        DownloadError = "Die geladene Datei ist beschädigt.";
        Set(UpdateState.Available);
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
                    int percent = (int)(total * 100 / Math.Max(1, file.Size));
                    if (percent != Percent) { Percent = percent; Changed?.Invoke(); }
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
