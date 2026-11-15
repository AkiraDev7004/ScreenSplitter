// ============================================================================
//  ScreenSplitter - layout validation
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
namespace ScreenSplitter.Core.Layouts;

public enum IssueSeverity { Warning, Error }

public sealed record LayoutIssue(IssueSeverity Severity, string Message, int? MonitorNumber = null);

/// <summary>Checks that a layout can be applied (limits mirror the driver limits).</summary>
public static class LayoutValidator
{
    public const int MaxMonitors = 16;      // SS_MAX_MONITORS
    public const int MinDimension = 320;    // SS_MIN_DIMENSION
    public const int MaxDimension = 8192;   // SS_MAX_DIMENSION

    public static IReadOnlyList<LayoutIssue> Validate(LayoutDefinition layout)
    {
        var issues = new List<LayoutIssue>();
        var t = layout.Target;

        if (t.Width <= 0 || t.Height <= 0)
            issues.Add(new(IssueSeverity.Error, "Kein Zielbildschirm festgelegt."));

        if (layout.Monitors.Count == 0)
            issues.Add(new(IssueSeverity.Error, "Es ist kein virtueller Monitor vorhanden."));

        if (layout.Monitors.Count > MaxMonitors)
            issues.Add(new(IssueSeverity.Error, $"Maximal {MaxMonitors} virtuelle Monitore sind möglich."));

        if (layout.Monitors.Count(m => m.IsPrimary) != 1 && layout.Monitors.Count > 0)
            issues.Add(new(IssueSeverity.Error, "Genau ein Monitor muss Hauptbildschirm sein."));

        for (int i = 0; i < layout.Monitors.Count; i++)
        {
            var m = layout.Monitors[i];
            int n = i + 1;
            if (m.Width < MinDimension || m.Height < MinDimension)
                issues.Add(new(IssueSeverity.Error, $"Monitor {n} ist kleiner als {MinDimension}×{MinDimension} Pixel.", n));
            if (m.Width > MaxDimension || m.Height > MaxDimension)
                issues.Add(new(IssueSeverity.Error, $"Monitor {n} ist größer als {MaxDimension} Pixel.", n));
            if (t.Width > 0 && (m.X < 0 || m.Y < 0 || m.Right > t.Width || m.Bottom > t.Height))
                issues.Add(new(IssueSeverity.Error, $"Monitor {n} ragt über den Bildschirmrand hinaus.", n));

            for (int j = i + 1; j < layout.Monitors.Count; j++)
            {
                if (m.IntersectsWith(layout.Monitors[j]))
                    issues.Add(new(IssueSeverity.Error, $"Monitor {n} und {j + 1} überlappen sich.", n));
            }
        }

        // Windows requires a connected desktop. Gaps are allowed in the GUI (they
        // stay black on the screen), but every monitor must touch at least one other.
        if (layout.Monitors.Count > 1 && !IsConnected(layout.Monitors))
            issues.Add(new(IssueSeverity.Warning,
                "Nicht alle Monitore berühren sich. Windows verschiebt getrennte Monitore eventuell, " +
                "die Maus kann dann nicht direkt zwischen ihnen wechseln."));

        if (t.Width > 0 && layout.Monitors.Count > 0)
        {
            long covered = layout.Monitors.Sum(m => (long)m.Width * m.Height);
            long total = (long)t.Width * t.Height;
            if (covered < total)
                issues.Add(new(IssueSeverity.Warning,
                    $"{100 - covered * 100 / total} % des Bildschirms sind keinem Monitor zugeordnet (bleiben schwarz)."));
        }

        return issues;
    }

    public static bool HasErrors(IEnumerable<LayoutIssue> issues) => issues.Any(i => i.Severity == IssueSeverity.Error);

    private static bool IsConnected(IReadOnlyList<VirtualMonitor> monitors)
    {
        var visited = new bool[monitors.Count];
        var stack = new Stack<int>();
        stack.Push(0);
        visited[0] = true;
        while (stack.Count > 0)
        {
            int cur = stack.Pop();
            for (int k = 0; k < monitors.Count; k++)
            {
                if (!visited[k] && monitors[cur].TouchesOrOverlaps(monitors[k]))
                {
                    visited[k] = true;
                    stack.Push(k);
                }
            }
        }
        return visited.All(v => v);
    }
}
