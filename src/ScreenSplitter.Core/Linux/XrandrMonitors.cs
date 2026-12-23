// ============================================================================
//  ScreenSplitter - Linux/X11: splits an output with RandR 1.5 monitors
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  The X server itself can present one output as several logical monitors
//  ("xrandr --setmonitor"). Nothing is captured, copied or composited, so a
//  split screen is exactly as fast as an unsplit one. This file only builds and
//  parses xrandr command lines; running them is done by the application.
// ============================================================================
using System.Globalization;
using System.Text.RegularExpressions;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Core.Linux;

public sealed record XOutput(string Name, bool Primary, int X, int Y, int Width, int Height, int MmWidth, int MmHeight, int RefreshHz);

public static partial class XrandrMonitors
{
    /// <summary>All monitors created by ScreenSplitter start with this prefix.</summary>
    public const string Prefix = "ScreenSplit-";

    [GeneratedRegex(@"^(?<n>\S+) connected (?<p>primary )?(?<w>\d+)x(?<h>\d+)(?<x>[+-]\d+)(?<y>[+-]\d+).*?(?:(?<mw>\d+)mm x (?<mh>\d+)mm)?\s*$")]
    private static partial Regex OutputLine();

    [GeneratedRegex(@"(?<hz>\d+(?:\.\d+)?)\*")]
    private static partial Regex CurrentMode();

    [GeneratedRegex(@"^\s*\d+:\s+\+?\*?(?<n>\S+)\s")]
    private static partial Regex MonitorLine();

    /// <summary>Parses "xrandr --query": all active outputs.</summary>
    public static IReadOnlyList<XOutput> ParseOutputs(string text)
    {
        var list = new List<XOutput>();
        foreach (var line in text.Split('\n'))
        {
            var m = OutputLine().Match(line.TrimEnd('\r'));
            if (m.Success)
            {
                int I(string g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0;
                list.Add(new XOutput(m.Groups["n"].Value, m.Groups["p"].Success, I("x"), I("y"), I("w"), I("h"), I("mw"), I("mh"), 60));
            }
            else if (list.Count > 0 && line.StartsWith("   ", StringComparison.Ordinal) && CurrentMode().Match(line) is { Success: true } hz)
            {
                list[^1] = list[^1] with { RefreshHz = (int)Math.Round(double.Parse(hz.Groups["hz"].Value, CultureInfo.InvariantCulture)) };
            }
        }
        return list;
    }

    /// <summary>Parses "xrandr --listmonitors": names of the monitors created by ScreenSplitter.</summary>
    public static IReadOnlyList<string> ParseOwnMonitors(string text) => text.Split('\n')
        .Select(l => MonitorLine().Match(l)).Where(m => m.Success).Select(m => m.Groups["n"].Value)
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).ToList();

    /// <summary>xrandr argument lists that split <paramref name="output"/> as described by the layout.</summary>
    public static IReadOnlyList<string[]> BuildActivate(LayoutDefinition layout, XOutput output)
    {
        double mmX = output.Width > 0 ? output.MmWidth / (double)output.Width : 0;
        double mmY = output.Height > 0 ? output.MmHeight / (double)output.Height : 0;
        var commands = new List<string[]>();
        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            var m = layout.Monitors[i];
            // "*" marks the primary monitor. The first monitor takes over the output,
            // which removes the automatic monitor that covers the whole screen.
            string name = (m.IsPrimary ? "*" : "") + Prefix + (i + 1).ToString(CultureInfo.InvariantCulture);
            string geometry = string.Create(CultureInfo.InvariantCulture,
                $"{m.Width}/{Math.Max(1, (int)Math.Round(m.Width * mmX))}x{m.Height}/{Math.Max(1, (int)Math.Round(m.Height * mmY))}+{output.X + m.X}+{output.Y + m.Y}");
            commands.Add(new[] { "--setmonitor", name, geometry, i == 0 ? output.Name : "none" });
        }
        return commands;
    }

    public static IReadOnlyList<string[]> BuildRemove(IEnumerable<string> monitorNames) =>
        monitorNames.Select(n => new[] { "--delmonitor", n }).ToList();
}
