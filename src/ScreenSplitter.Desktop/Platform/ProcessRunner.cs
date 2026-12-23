// ============================================================================
//  ScreenSplitter - runs short command line tools with a timeout
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;

namespace ScreenSplitter.Desktop.Platform;

internal readonly record struct ProcessResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
    public string Message => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
}

internal static class ProcessRunner
{
    public const int NotFound = 127, TimedOut = 124;

    public static ProcessResult Run(string file, IEnumerable<string> args, int timeoutMs = 10000)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["LC_ALL"] = "C"; // stable, parseable output
        try
        {
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            // Read both pipes concurrently, otherwise a full pipe blocks the tool.
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                p.Kill(entireProcessTree: true);
                return new ProcessResult(TimedOut, string.Empty, $"{Path.GetFileName(file)} antwortet nicht.");
            }
            Task.WaitAll(new Task[] { output, error }, 2000);
            return new ProcessResult(p.ExitCode, output.IsCompletedSuccessfully ? output.Result : string.Empty, error.IsCompletedSuccessfully ? error.Result : string.Empty);
        }
        catch (Win32Exception)
        {
            return new ProcessResult(NotFound, string.Empty, $"{Path.GetFileName(file)} ist nicht installiert.");
        }
    }
}
