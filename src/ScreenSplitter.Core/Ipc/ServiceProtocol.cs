// ============================================================================
//  ScreenSplitter - GUI <-> service named pipe protocol
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  One UTF-8 JSON object per line in each direction (request -> response).
// ============================================================================
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Core.Ipc;

public static class ServiceCommands
{
    public const string Status = "status";
    /// <summary>Activate <see cref="ServiceRequest.Layout"/>. With ConfirmSeconds &gt; 0 the
    /// service reverts automatically unless <see cref="Confirm"/> arrives in time.</summary>
    public const string Apply = "apply";
    public const string Confirm = "confirm";
    /// <summary>Deactivate the layout and restore the original display configuration.</summary>
    public const string Disable = "disable";
    /// <summary>Re-activate the last layout.</summary>
    public const string Enable = "enable";
    public const string SetSettings = "setSettings";
}

public enum ServiceState
{
    Inactive,
    Activating,
    PendingConfirmation,
    Active,
    Error,
}

public sealed class ServiceRequest
{
    public string Command { get; set; } = ServiceCommands.Status;
    public LayoutDefinition? Layout { get; set; }
    public int ConfirmSeconds { get; set; }
    public AppSettings? Settings { get; set; }
}

public sealed class ServiceResponse
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public ServiceState State { get; set; }
    public string? ActiveLayoutName { get; set; }
    public bool DriverAvailable { get; set; }
    public string? DriverStatus { get; set; }
    public int ConfirmSecondsLeft { get; set; }
    public AppSettings? Settings { get; set; }
    public string ServiceVersion { get; set; } = string.Empty;
}

public static class ServiceProtocol
{
    public const string PipeName = "ScreenSplitter.Service.v1";

    public static async Task<ServiceResponse> SendAsync(ServiceRequest request, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
        await WriteAsync(pipe, request, cts.Token).ConfigureAwait(false);
        return await ReadAsync<ServiceResponse>(pipe, cts.Token).ConfigureAwait(false)
               ?? throw new IOException("Leere Antwort vom Dienst.");
    }

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(message, LayoutStore.CompactJsonOptions);
        await stream.WriteAsync(json, ct).ConfigureAwait(false);
        await stream.WriteAsync(new[] { (byte)'\n' }, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken ct, int maxBytes = 1024 * 1024)
    {
        var buffer = new MemoryStream();
        var one = new byte[4096];
        while (true)
        {
            int n = await stream.ReadAsync(one, ct).ConfigureAwait(false);
            if (n == 0) break;
            int nl = Array.IndexOf(one, (byte)'\n', 0, n);
            if (nl >= 0)
            {
                buffer.Write(one, 0, nl);
                break;
            }
            buffer.Write(one, 0, n);
            if (buffer.Length > maxBytes) throw new InvalidDataException("Nachricht zu groß.");
        }
        if (buffer.Length == 0) return default;
        return JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(buffer.ToArray()), LayoutStore.CompactJsonOptions);
    }
}
