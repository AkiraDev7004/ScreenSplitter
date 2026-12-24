// ============================================================================
//  ScreenSplitter.Service - Windows service entry point
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Usage:
//    ScreenSplitter.Service.exe            run as Windows service (SCM)
//    ScreenSplitter.Service.exe --console  run in the console (debugging)
// ============================================================================
using System.ServiceProcess;
using ScreenSplitter.Core;

namespace ScreenSplitter.Service;

internal static class Program
{
    public const string ServiceName = "ScreenSplitter";

    private static int Main(string[] args)
    {
        Log.Initialize("Service");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);

        if (args.Any(a => a.Equals("--console", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine("ScreenSplitter service running in console mode. Press Ctrl+C to stop.");
            using var host = new ServiceHost();
            host.Start();
            var done = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
            done.Wait();
            host.Stop();
            return 0;
        }

        ServiceBase.Run(new ScreenSplitterService());
        return 0;
    }
}

/// <summary>Owns controller and pipe server; shared by service and console mode.</summary>
internal sealed class ServiceHost : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private LayoutController? _controller;

    public LayoutController? Controller => _controller;

    public void Start(bool afterSetup = false)
    {
        ServicePaths.EnsureDirectories();
        _controller = new LayoutController();
        _ = new PipeServer(_controller, _cts.Token).RunAsync();
        _ = Task.Run(async () =>
        {
            try { await _controller.AutostartAsync(afterSetup, _cts.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Autostart failed", ex); }
        });
        Log.Info("Service started");
    }

    public void Stop()
    {
        Log.Info("Service stopping");
        _cts.Cancel();
        _controller?.Shutdown();
    }

    public void Dispose()
    {
        _controller?.Dispose();
        _cts.Dispose();
    }
}

internal sealed class ScreenSplitterService : ServiceBase
{
    private readonly ServiceHost _host = new();

    public ScreenSplitterService()
    {
        ServiceName = Program.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
        AutoLog = true;
    }

    /// <summary>The setup starts the service with "/restore" (sc start ScreenSplitter /restore).</summary>
    protected override void OnStart(string[] args) => _host.Start(args.Contains("/restore", StringComparer.OrdinalIgnoreCase));

    protected override void OnStop() => _host.Stop();

    protected override void OnShutdown() => _host.Stop();

    protected override void OnSessionChange(SessionChangeDescription change)
    {
        Log.Info($"Session change: {change.Reason} (session {change.SessionId})");
        if (change.Reason is SessionChangeReason.ConsoleConnect or SessionChangeReason.SessionLogon or SessionChangeReason.SessionUnlock)
        {
            _ = _host.Controller?.OnConsoleSessionChangedAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _host.Dispose();
        base.Dispose(disposing);
    }
}
