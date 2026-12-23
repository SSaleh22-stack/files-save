using SpaceShift.Core;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Rules;
using SpaceShift.Core.StoreApps;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.App.Services;

/// <summary>Shared services for the whole app.</summary>
public static class AppServices
{
    private static OperationJournal? _journal;

    public static AppSettings Settings { get; } = SettingsStore.Load();

    /// <summary>The built-in rules, or newer signed rules downloaded from GitHub.</summary>
    public static RulesDatabase Rules { get; private set; } = RulesUpdater.LoadBest();

    public static InventoryService Inventory { get; } = new();

    /// <summary>Connected external drives and what is being done with them. Lives as long as the app, so a scan goes on while another page is open.</summary>
    public static ExternalDrivesViewModel ExternalDrives { get; } = new();

    /// <summary>The last scanned disk map. Lives as long as the app, so it is still there after opening another page.</summary>
    public static DiskMapViewModel DiskMap { get; } = new();

    /// <summary>The app being uninstalled and what it left behind. Lives as long as the app, so an uninstaller can run while another page is open.</summary>
    public static UninstallerViewModel Uninstaller { get; } = new();

    public static OperationJournal Journal => _journal ??= new OperationJournal(OperationJournal.DefaultPath);

    public static MainWindow? Window { get; set; }

    /// <summary>Operations that were interrupted last time and were finished or rolled back at startup.</summary>
    public static IReadOnlyList<RecoveryItem> RecoveredAtStartup { get; set; } = [];

    public static bool IsAdvanced => Settings.Mode == AppMode.Advanced;

    /// <summary>
    /// Developer/testing aid: "SpaceShift.exe --demo-app &lt;folder&gt;" lists that folder as a movable "Demo App",
    /// so the move flow can be tried without touching a real app.
    /// </summary>
    public static string? DemoAppFolder { get; set; }

    /// <summary>Raised when Simple/Advanced mode changes.</summary>
    public static event EventHandler? ModeChanged;

    public static MoveEngine CreateEngine() => new(Journal);

    public static UserFolderMover CreateUserFolderMover() => new(Journal);

    public static MoveOptions MoveOptions => new()
    {
        Verify = IsAdvanced && Settings.VerifyByHash ? VerifyMode.Hashes : VerifyMode.Sizes,
        KeepBackup = IsAdvanced && Settings.KeepBackup,
    };

    /// <summary>The elevated helper, when SpaceShift is installed (not in the portable zip).</summary>
    public static string? HelperPath => HelperTrust.FindHelper(AppContext.BaseDirectory);

    /// <summary>Administrator moves that were interrupted and wait for the helper to finish or roll them back.</summary>
    public static int PendingElevatedCount => Journal.Unfinished().Count(o => ElevatedTag.IsMirror(o.Tag));

    /// <summary>Starts the helper (one administrator prompt), runs <paramref name="action"/>, then closes it.</summary>
    public static async Task<T> WithHelperAsync<T>(Func<ElevatedOperations, Task<T>> action, CancellationToken ct = default)
    {
        var path = HelperPath ?? throw new HelperException("The administrator helper isn't installed. Install SpaceShift, or restart it as administrator.");
        await using var helper = await HelperLauncher.StartAsync(path, ct);
        return await action(new ElevatedOperations(Journal, helper));
    }

    /// <summary>Finishes or rolls back every kind of operation a crash or power cut interrupted.</summary>
    public static IReadOnlyList<RecoveryItem> RecoverAll()
    {
        var items = CreateEngine().Recover().ToList();
        items.AddRange(CreateUserFolderMover().Recover());
        items.AddRange(StoreAppMover.Recover(Journal));
        items.AddRange(DriveReset.Recover(Journal));
        return items;
    }

    /// <summary>
    /// Downloads newer signed rules. Without <paramref name="force"/> it runs at most once a day and only when
    /// automatic updates are on. Returns null when it didn't check.
    /// </summary>
    public static async Task<RulesUpdateResult?> CheckRulesAsync(bool force)
    {
        if (!force)
        {
            if (!Settings.AutoUpdateRules) return null;
            if (Settings.RulesCheckedUtc is { } last && DateTime.UtcNow - last < TimeSpan.FromDays(1)) return null;
        }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SpaceShift/" + AppInfo.Version);
        var result = await RulesUpdater.CheckAsync(http, Rules.Version);
        Settings.RulesCheckedUtc = DateTime.UtcNow;
        SaveSettings();
        if (result.Updated)
        {
            Rules = RulesUpdater.LoadBest();
            _ = Inventory.RefreshAsync();
        }
        return result;
    }

    public static void SaveSettings() => SettingsStore.Save(Settings);

    public static void SetMode(AppMode mode)
    {
        if (Settings.Mode == mode) return;
        Settings.Mode = mode;
        SaveSettings();
        ModeChanged?.Invoke(null, EventArgs.Empty);
    }
}
