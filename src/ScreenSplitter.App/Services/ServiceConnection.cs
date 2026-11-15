// ============================================================================
//  ScreenSplitter - GUI side of the service connection
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using ScreenSplitter.Core;
using ScreenSplitter.Core.Ipc;

namespace ScreenSplitter.App.Services;

public sealed class ServiceConnection
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Last status received, or null if the service was not reachable.</summary>
    public ServiceResponse? LastStatus { get; private set; }

    public event EventHandler? StatusChanged;

    public async Task RefreshAsync()
    {
        LastStatus = await TrySendAsync(new ServiceRequest { Command = ServiceCommands.Status });
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sends a request; returns null if the service is not reachable.</summary>
    public async Task<ServiceResponse?> TrySendAsync(ServiceRequest request, TimeSpan? timeout = null)
    {
        try
        {
            var response = await ServiceProtocol.SendAsync(request, timeout ?? DefaultTimeout);
            if (request.Command != ServiceCommands.Status)
            {
                LastStatus = response;
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }
            return response;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (request.Command != ServiceCommands.Status)
                Log.Warn($"Service request '{request.Command}' failed: {ex.Message}");
            return null;
        }
    }
}
