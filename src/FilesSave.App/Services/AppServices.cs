using FilesSave.Core.Journal;
using FilesSave.Core.Moving;
using FilesSave.Core.Rules;

namespace FilesSave.App.Services;

/// <summary>Shared services for the whole app.</summary>
public static class AppServices
{
    private static OperationJournal? _journal;

    public static AppSettings Settings { get; } = SettingsStore.Load();

    public static RulesDatabase Rules { get; } = RulesDatabase.LoadBuiltIn();

    public static InventoryService Inventory { get; } = new();

    public static OperationJournal Journal => _journal ??= new OperationJournal(OperationJournal.DefaultPath);

    public static MainWindow? Window { get; set; }

    /// <summary>Operations that were interrupted last time and were finished or rolled back at startup.</summary>
    public static IReadOnlyList<RecoveryItem> RecoveredAtStartup { get; set; } = [];

    public static bool IsAdvanced => Settings.Mode == AppMode.Advanced;

    /// <summary>
    /// Developer/testing aid: "FilesSave.exe --demo-app &lt;folder&gt;" lists that folder as a movable "Demo App",
    /// so the move flow can be tried without touching a real app.
    /// </summary>
    public static string? DemoAppFolder { get; set; }

    /// <summary>Raised when Simple/Advanced mode changes.</summary>
    public static event EventHandler? ModeChanged;

    public static MoveEngine CreateEngine() => new(Journal);

    public static MoveOptions MoveOptions => new()
    {
        Verify = IsAdvanced && Settings.VerifyByHash ? VerifyMode.Hashes : VerifyMode.Sizes,
        KeepBackup = IsAdvanced && Settings.KeepBackup,
    };

    public static void SaveSettings() => SettingsStore.Save(Settings);

    public static void SetMode(AppMode mode)
    {
        if (Settings.Mode == mode) return;
        Settings.Mode = mode;
        SaveSettings();
        ModeChanged?.Invoke(null, EventArgs.Empty);
    }
}
