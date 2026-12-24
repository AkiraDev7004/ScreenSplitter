// ============================================================================
//  ScreenSplitter - wording shared by the Windows and the macOS/Linux editor
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
namespace ScreenSplitter.Core.Updates;

public static class UpdateTexts
{
    public const string Setting = "Automatisch nach Updates suchen";
    public const string SettingHint = "Beim Start und alle 30 Minuten. Dabei wird nur eine Datei von GitHub geladen, es werden keine Daten gesendet.";

    /// <summary>Line below the setting.</summary>
    public static string Status(Updater u) => $"Version {u.CurrentVersion.ToString(3)}" + u.State switch
    {
        UpdateState.Checking => " · suche …",
        UpdateState.UpToDate => " · aktuell",
        UpdateState.Downloading => $" · {u.NewVersion} wird geladen …",
        UpdateState.Ready => $" · {u.NewVersion} ist bereit",
        UpdateState.Available => $" · {u.NewVersion} ist verfügbar",
        UpdateState.Failed => " · Suche fehlgeschlagen",
        _ => "",
    };

    /// <summary>Text of the button next to it.</summary>
    public static string Button(Updater u) => u.State switch
    {
        UpdateState.Ready => "Jetzt installieren",
        UpdateState.Available => "Herunterladen",
        _ => "Jetzt suchen",
    };

    public static bool HasUpdate(Updater u) => u.State is UpdateState.Ready or UpdateState.Available;
}
