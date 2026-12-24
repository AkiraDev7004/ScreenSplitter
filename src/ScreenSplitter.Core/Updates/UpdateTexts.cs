// ============================================================================
//  ScreenSplitter - wording shared by the Windows and the macOS/Linux editor
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
namespace ScreenSplitter.Core.Updates;

public static class UpdateTexts
{
    public const string Setting = "Automatisch nach Updates suchen";
    public const string SettingHint = "Beim Start und alle 30 Minuten. ScreenSplitter sagt nur Bescheid. Geladen und installiert wird erst, wenn du auf „Jetzt aktualisieren“ klickst.";

    /// <summary>Line below the setting.</summary>
    public static string Status(Updater u) => $"Version {u.CurrentVersion.ToString(3)}" + u.State switch
    {
        UpdateState.Checking => " · suche …",
        UpdateState.UpToDate => " · aktuell",
        UpdateState.Downloading => $" · {u.NewVersion} wird geladen … {u.Percent} %",
        UpdateState.Ready or UpdateState.Available => $" · {u.NewVersion} ist da",
        UpdateState.Failed => " · Suche fehlgeschlagen",
        _ => "",
    };

    /// <summary>Text of the button next to it.</summary>
    public static string Button(Updater u) => u.State switch
    {
        UpdateState.Ready or UpdateState.Available => Action(u),
        _ => "Jetzt suchen",
    };

    public const string Later = "Später";

    /// <summary>Button that starts the update.</summary>
    public static string Action(Updater u) => u.CanDownload ? "Jetzt aktualisieren" : "Download-Seite öffnen";

    public static string Title(Updater u) => $"ScreenSplitter {u.NewVersion} ist da";

    /// <summary>What happens after the click on <see cref="Action"/>, or what is going on.</summary>
    public static string Details(Updater u) => u.State switch
    {
        UpdateState.Downloading => $"Das Update wird geladen … {u.Percent} %",
        _ when u.DownloadError != null => u.DownloadError + " Versuch es noch einmal.",
        _ when !u.CanDownload => $"Du hast Version {u.CurrentVersion.ToString(3)}. Diese Kopie kann sich nicht selbst aktualisieren.",
        _ => $"Du hast Version {u.CurrentVersion.ToString(3)}. Beim Aktualisieren sind die geteilten Monitore kurz aus und kommen danach von selbst zurück.",
    };

    public static bool HasUpdate(Updater u) => u.State is UpdateState.Ready or UpdateState.Available;
}
