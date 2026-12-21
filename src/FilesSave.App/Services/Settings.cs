using System.Text.Json;
using System.Text.Json.Serialization;

namespace FilesSave.App.Services;

public enum AppMode { Simple, Advanced }

/// <summary>User preferences, saved as JSON next to the journal.</summary>
public sealed class AppSettings
{
    /// <summary>"system", "en" or "ar".</summary>
    public string Language { get; set; } = "system";

    /// <summary>"system", "light" or "dark".</summary>
    public string Theme { get; set; } = "system";

    public AppMode Mode { get; set; } = AppMode.Simple;

    /// <summary>Folder created at the root of the target drive: D:\Apps\...</summary>
    public string TargetFolderName { get; set; } = "Apps";

    public bool VerifyByHash { get; set; }

    public bool KeepBackup { get; set; }

    /// <summary>Download newer signed app rules from GitHub, at most once a day.</summary>
    public bool AutoUpdateRules { get; set; } = true;

    public DateTime? RulesCheckedUtc { get; set; }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilesSave", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged settings file falls back to defaults.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
