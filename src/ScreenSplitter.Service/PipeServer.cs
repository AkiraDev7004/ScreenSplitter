// ============================================================================
//  ScreenSplitter service - named pipe server for the GUI
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Ipc;

namespace ScreenSplitter.Service;

internal sealed class PipeServer
{
    private readonly LayoutController _controller;
    private readonly CancellationToken _ct;

    public PipeServer(LayoutController controller, CancellationToken ct)
    {
        _controller = controller;
        _ct = ct;
    }

    public Task RunAsync() => Task.Run(async () =>
    {
        while (!_ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreatePipe();
                await pipe.WaitForConnectionAsync(_ct);
                var client = pipe;
                pipe = null;
                _ = Task.Run(() => HandleClientAsync(client), _ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error("Pipe server error", ex);
                await Task.Delay(1000, _ct).ContinueWith(_ => { });
            }
            finally
            {
                pipe?.Dispose();
            }
        }
    });

    private static NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        // Interactive / authenticated users may talk to the service; layouts are validated.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        // The creating account needs full control to create further pipe instances
        // (matters in --console mode where we do not run as SYSTEM).
        var self = WindowsIdentity.GetCurrent().User;
        if (self != null)
            security.AddAccessRule(new PipeAccessRule(self, PipeAccessRights.FullControl, AccessControlType.Allow));
        // Block network access to the pipe.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));

        return NamedPipeServerStreamAcl.Create(ServiceProtocol.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 64 * 1024, security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var request = await ServiceProtocol.ReadAsync<ServiceRequest>(pipe, timeout.Token);
                if (request == null) return;

                if (request.Command != ServiceCommands.Status) Log.Info($"Request: {request.Command}");
                ServiceResponse response = request.Command switch
                {
                    ServiceCommands.Status => _controller.BuildStatus(),
                    ServiceCommands.Apply when request.Layout != null => await _controller.ApplyAsync(request.Layout, Math.Clamp(request.ConfirmSeconds, 0, 120)),
                    ServiceCommands.Confirm => await _controller.ConfirmAsync(),
                    ServiceCommands.Disable => await _controller.DisableAsync("user request"),
                    ServiceCommands.Enable => await _controller.EnableLastAsync(),
                    ServiceCommands.SetSettings when request.Settings != null => _controller.SetSettings(request.Settings),
                    _ => _controller.BuildStatus(false, "Unbekannter Befehl."),
                };
                await ServiceProtocol.WriteAsync(pipe, response, _ct);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException)
            {
                Log.Warn("Pipe client error: " + ex.Message);
            }
        }
    }
}
