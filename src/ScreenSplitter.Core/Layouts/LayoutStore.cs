// ============================================================================
//  ScreenSplitter - JSON persistence of layouts and settings
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenSplitter.Core.Layouts;

/// <summary>Application settings shared by GUI and service.</summary>
public sealed class AppSettings
{
    /// <summary>Start with Windows and re-activate the last layout automatically.</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>True while a layout is active (restored after reboot when StartWithWindows is set).</summary>
    public bool LayoutActive { get; set; }

    /// <summary>File name (without folder) of the last applied layout.</summary>
    public string? LastLayoutFile { get; set; }

    /// <summary>Editor grid size in physical pixels (0 = off).</summary>
    public int GridSize { get; set; } = 40;

    /// <summary>Look for updates at start and every 30 minutes.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Windows: the mouse pointer cannot leave a game that has the focus.</summary>
    public bool LockCursorInGames { get; set; } = true;
}

/// <summary>
/// Stores layouts as JSON files in %ProgramData%\ScreenSplitter\Layouts so the
/// SYSTEM service and the user GUI see the same data.
/// </summary>
public static class LayoutStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Same as <see cref="JsonOptions"/> but single line (for IPC).</summary>
    public static readonly JsonSerializerOptions CompactJsonOptions = new(JsonOptions) { WriteIndented = false };

    /// <summary>Other data folder for tests, so they never touch the user's real layouts.</summary>
    public static string? DataDirectoryOverride { get; set; }

    public static string DataDirectory => DataDirectoryOverride ??
        // Windows: %ProgramData% (shared with the SYSTEM service).
        // macOS: ~/Library/Application Support, Linux: ~/.config (or $XDG_CONFIG_HOME).
        Path.Combine(Environment.GetFolderPath(OperatingSystem.IsWindows()
            ? Environment.SpecialFolder.CommonApplicationData
            : Environment.SpecialFolder.ApplicationData), "ScreenSplitter");

    public static string LayoutDirectory => Path.Combine(DataDirectory, "Layouts");
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public static LayoutDefinition Load(string path)
    {
        string json = File.ReadAllText(path);
        var layout = JsonSerializer.Deserialize<LayoutDefinition>(json, JsonOptions)
                     ?? throw new InvalidDataException("Leere Layout-Datei.");
        if (layout.SchemaVersion > LayoutDefinition.CurrentSchemaVersion)
            throw new InvalidDataException($"Layout-Version {layout.SchemaVersion} wird von dieser Programmversion nicht unterstützt.");
        layout.Monitors ??= new();
        layout.Target ??= new();
        return layout;
    }

    public static void Save(LayoutDefinition layout, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        WriteAtomic(path, JsonSerializer.Serialize(layout, JsonOptions));
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile), JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Corrupt or locked settings: fall back to defaults.
        }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(DataDirectory);
        WriteAtomic(SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>Makes a file name from a layout name.</summary>
    public static string ToFileName(string name)
    {
        // Same rules on every system so layout files can be exchanged.
        const string invalid = "<>:\"/\\|?*";
        var clean = new string(name.Select(c => c < ' ' || invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return (string.IsNullOrEmpty(clean) ? "Layout" : clean) + ".json";
    }

    private static void WriteAtomic(string path, string content)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
