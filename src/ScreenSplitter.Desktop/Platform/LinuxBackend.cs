// ============================================================================
//  ScreenSplitter - Linux backend (X11, RandR 1.5 monitors)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  The X server splits the output itself, see XrandrMonitors. The split stays
//  active until it is removed or the X session ends; no background process is
//  needed. Whether windows respect the split is up to the window manager.
// ============================================================================
using System.Text.RegularExpressions;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Layouts;
using ScreenSplitter.Core.Linux;

namespace ScreenSplitter.Desktop.Platform;

public sealed class LinuxBackend : ISplitBackend
{
    // Verified with a maximized window on a split 3840x2160 screen, see docs/LINUX.md.
    private static readonly string[] Working = { "Openbox", "i3", "Metacity" };
    private static readonly string[] Ignoring = { "KWin", "Xfwm4", "GNOME Shell", "Mutter", "Muffin", "Cinnamon" };

    public bool RequiresRunningApp => false;
    public bool IsActive => OwnMonitors().Count > 0;
    public event Action<string>? Stopped { add { } remove { } }

    private static ProcessResult Xrandr(params string[] args) => ProcessRunner.Run("xrandr", args);

    private static IReadOnlyList<XOutput> Outputs() => XrandrMonitors.ParseOutputs(Xrandr("--query").Output);

    private static IReadOnlyList<string> OwnMonitors() => XrandrMonitors.ParseOwnMonitors(Xrandr("--listmonitors").Output);

    public IReadOnlyList<DisplayItem> GetDisplays() => Outputs()
        .Select(o => new DisplayItem(o.Name, o.Name, o.X, o.Y, o.Width, o.Height, o.RefreshHz, o.Primary)).ToList();

    public Readiness Check()
    {
        if (IsWaylandSession())
            return new(ReadinessLevel.Blocked,
                "Du bist in einer Wayland-Sitzung. Dort kann ScreenSplitter den Bildschirm noch nicht teilen. " +
                "Melde dich ab und wähle am Anmeldebildschirm eine X11-Sitzung mit Openbox oder i3.");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return new(ReadinessLevel.Blocked, "Keine X11-Sitzung gefunden (DISPLAY ist nicht gesetzt).");

        var version = Xrandr("--version");
        if (version.ExitCode == ProcessRunner.NotFound)
            return new(ReadinessLevel.Blocked,
                "Das Programm „xrandr“ fehlt. Paketname: x11-xserver-utils (Debian, Ubuntu, Mint), xorg-xrandr (Arch), xrandr (Fedora, openSUSE, Alpine).");
        if (Regex.Match(version.Output, @"Server reports RandR version (\d+)\.(\d+)") is { Success: true } v &&
            (int.Parse(v.Groups[1].Value), int.Parse(v.Groups[2].Value)).CompareTo((1, 5)) < 0)
            return new(ReadinessLevel.Blocked, "Der X-Server ist zu alt (RandR 1.5 wird benötigt).");

        string wm = WindowManagerName();
        if (Ignoring.Any(n => wm.Contains(n, StringComparison.OrdinalIgnoreCase)))
            return new(ReadinessLevel.Blocked,
                $"Deine Oberfläche ({wm}) ignoriert geteilte Bildschirme: Maximierte Fenster würden weiterhin den ganzen Bildschirm füllen. " +
                "Es funktioniert mit Openbox, i3 und Metacity.");
        if (Working.Any(n => wm.Contains(n, StringComparison.OrdinalIgnoreCase))) return Readiness.Ok;
        return new(ReadinessLevel.Warning, $"Fenstermanager „{(wm.Length > 0 ? wm : "unbekannt")}“ wurde noch nicht getestet. Probiere es aus – Deaktivieren stellt alles wieder her.");
    }

    private static bool IsWaylandSession() =>
        string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    /// <summary>Name of the running window manager (EWMH), falls back to the desktop name.</summary>
    private static string WindowManagerName()
    {
        var root = ProcessRunner.Run("xprop", new[] { "-root", "_NET_SUPPORTING_WM_CHECK" });
        if (root.Ok && Regex.Match(root.Output, "0x[0-9a-fA-F]+") is { Success: true } id)
        {
            var name = ProcessRunner.Run("xprop", new[] { "-id", id.Value, "_NET_WM_NAME" });
            if (name.Ok && Regex.Match(name.Output, "= \"(.*)\"") is { Success: true } n) return n.Groups[1].Value;
        }
        return (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty) switch
        {
            var d when d.Contains("KDE", StringComparison.OrdinalIgnoreCase) => "KWin",
            var d when d.Contains("GNOME", StringComparison.OrdinalIgnoreCase) => "GNOME Shell",
            var d when d.Contains("XFCE", StringComparison.OrdinalIgnoreCase) => "Xfwm4",
            var d => d,
        };
    }

    public Task<string?> ActivateAsync(LayoutDefinition layout) => Task.Run(() =>
    {
        var check = Check();
        if (check.Level == ReadinessLevel.Blocked) return check.Message;

        var output = Outputs().FirstOrDefault(o => o.Name == layout.Target.DevicePath);
        if (output == null) return $"Der Bildschirm „{layout.Target.FriendlyName}“ ist nicht angeschlossen.";
        if (output.Width != layout.Target.Width || output.Height != layout.Target.Height)
            return $"Der Bildschirm hat jetzt {output.Width} × {output.Height} Pixel, das Layout ist für {layout.Target.Width} × {layout.Target.Height}. Bitte im Editor neu auswählen.";

        Remove();
        foreach (var args in XrandrMonitors.BuildActivate(layout, output))
        {
            var r = Xrandr(args);
            if (r.Ok) continue;
            Remove();
            return "xrandr meldet einen Fehler: " + r.Message;
        }
        int created = OwnMonitors().Count;
        if (created != layout.Monitors.Count)
        {
            Remove();
            return $"Der X-Server hat nur {created} von {layout.Monitors.Count} Monitoren angelegt.";
        }
        Log.Info($"Layout '{layout.Name}' active: {created} monitors on {output.Name}");
        return (string?)null;
    });

    public Task DeactivateAsync() => Task.Run(Remove);

    private static void Remove()
    {
        foreach (var args in XrandrMonitors.BuildRemove(OwnMonitors()))
            if (Xrandr(args) is { Ok: false } r) Log.Warn("delmonitor: " + r.Message);
    }

    // ------------------------------------------------------------- autostart (XDG)
    private static string AutostartFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "screensplitter.desktop");

    public bool AutostartEnabled => File.Exists(AutostartFile);

    public void SetAutostart(bool enabled)
    {
        if (!enabled) { File.Delete(AutostartFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
        // $APPIMAGE is the real file if the app runs from an AppImage mount.
        string exe = Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath ?? "screensplitter";
        string quoted = "\"" + Regex.Replace(exe, "([\"`$\\\\])", "\\$1").Replace("%", "%%") + "\"";
        File.WriteAllText(AutostartFile, $"[Desktop Entry]\nType=Application\nName=ScreenSplitter\nExec={quoted} --restore\nX-GNOME-Autostart-enabled=true\n");
    }

    public void Dispose() { }
}
