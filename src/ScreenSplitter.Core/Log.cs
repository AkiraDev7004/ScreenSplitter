// ============================================================================
//  ScreenSplitter - minimal thread-safe rolling file logger
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Diagnostics;
using System.Text;

namespace ScreenSplitter.Core;

/// <summary>
/// Writes to %ProgramData%\ScreenSplitter\Logs\&lt;component&gt;.log (falls back to
/// %LocalAppData% if ProgramData is not writable). Files are rotated at 2 MB.
/// </summary>
public static class Log
{
    private static readonly object Sync = new();
    private static string? _file;
    private const long MaxSize = 2 * 1024 * 1024;

    public static string? FilePath => _file;

    public static void Initialize(string component)
    {
        foreach (var baseDir in new[]
                 {
                     Environment.GetFolderPath(OperatingSystem.IsWindows()
                         ? Environment.SpecialFolder.CommonApplicationData
                         : Environment.SpecialFolder.ApplicationData),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     Path.GetTempPath(),
                 })
        {
            try
            {
                var dir = Path.Combine(baseDir, "ScreenSplitter", "Logs");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, component + ".log");
                using (File.Open(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
                _file = file;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // try next location
            }
        }
        Info($"===== {component} {typeof(Log).Assembly.GetName().Version} started (PID {Environment.ProcessId}, user {Environment.UserName}) =====");
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{Environment.CurrentManagedThreadId,3}] {message}";
        Debug.WriteLine(line);
        if (_file == null) return;
        lock (Sync)
        {
            try
            {
                var fi = new FileInfo(_file);
                if (fi.Exists && fi.Length > MaxSize)
                {
                    File.Copy(_file, _file + ".1", overwrite: true);
                    File.WriteAllText(_file, string.Empty);
                }
                File.AppendAllText(_file, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging must never crash the application.
            }
        }
    }
}
