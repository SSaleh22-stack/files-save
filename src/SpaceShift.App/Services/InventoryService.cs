using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Scanning;
using SpaceShift.Core.Sizing;

namespace SpaceShift.App.Services;

/// <summary>A drive's used space by kind, in bytes.</summary>
public sealed record DriveUsage(long Apps, long Data, long User, long Other);

/// <summary>
/// Shows the last scan at once (from the saved copy), then scans installed apps again and measures their
/// folders and the user folders in the background. Raises <see cref="Changed"/> on the UI thread as results arrive.
/// </summary>
public sealed partial class InventoryService : ObservableObject
{
    private Task? _running;
    private Dictionary<string, DateTime>? _firstSeen;

    [ObservableProperty]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    public partial bool IsMeasuring { get; set; }

    public DateTime? LastScan { get; private set; }

    /// <summary>True while the list shown comes from the saved copy of the last scan.</summary>
    public bool IsFromCache { get; private set; }

    public IReadOnlyList<InstalledApp> Apps { get; private set; } = [];

    public IReadOnlyList<VolumeDetails> Drives { get; private set; } = [];

    /// <summary>Apps first seen in the last 7 days.</summary>
    public IReadOnlySet<string> NewAppIds { get; private set; } = new HashSet<string>();

    /// <summary>Total size of Desktop, Documents, Downloads, Pictures, Music and Videos per drive root.</summary>
    public IReadOnlyDictionary<string, long> UserFolderBytesByDrive { get; private set; } = new Dictionary<string, long>();

    public event EventHandler? Changed;

    public bool HasScanned => LastScan is not null;

    public InstalledApp? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);

    private readonly Dictionary<string, Task<IReadOnlyList<OtherItem>>> _otherByDrive = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How a drive's used space splits into apps, app data, the user's Windows folders and everything else.</summary>
    public DriveUsage UsageOf(VolumeDetails drive)
    {
        long apps = 0, data = 0;
        foreach (var location in Apps.SelectMany(a => a.Locations))
        {
            var physical = location.LinkTarget ?? location.Path;
            if (!string.Equals(Path.GetPathRoot(physical), drive.Root, StringComparison.OrdinalIgnoreCase)) continue;
            if (location.Kind == LocationKind.Program) apps += location.SizeBytes ?? 0;
            else data += location.SizeBytes ?? 0;
        }
        long user = UserFolderBytesByDrive.GetValueOrDefault(drive.Root);
        long used = drive.TotalBytes - drive.FreeBytes;
        return new DriveUsage(apps, data, user, Math.Max(0, used - apps - data - user));
    }

    /// <summary>
    /// What makes up a drive's "Other" space (measured once per scan; takes a minute on a full drive).
    /// </summary>
    public Task<IReadOnlyList<OtherItem>> OtherBreakdownAsync(VolumeDetails drive, IProgress<string>? progress = null)
    {
        if (_otherByDrive.TryGetValue(drive.Root, out var running) && !running.IsFaulted) return running;
        var attributed = Apps.SelectMany(a => a.Locations.Select(l => l.LinkTarget ?? l.Path))
            .Concat(UserFolderPaths())
            .ToList();
        long other = UsageOf(drive).Other;
        var task = Task.Run(() => OtherBreakdown.Compute(drive.Root, attributed, other, progress));
        _otherByDrive[drive.Root] = task;
        return task;
    }

    private static IEnumerable<string> UserFolderPaths()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        }.Where(f => !string.IsNullOrEmpty(f));
    }

    public bool IsNew(InstalledApp app) => NewAppIds.Contains(app.Id);

    /// <summary>Starts a scan, or returns the one already running.</summary>
    public Task RefreshAsync()
    {
        if (_running is { IsCompleted: false }) return _running;
        _running = RunAsync();
        return _running;
    }

    private async Task RunAsync()
    {
        IsScanning = true;
        InventorySnapshot? cached = null;
        if (Apps.Count == 0)
        {
            cached = await Task.Run(() => InventoryCache.Load());
            if (cached is not null)
            {
                Apps = cached.Apps;
                UserFolderBytesByDrive = cached.UserFolderBytesByDrive;
                _firstSeen = cached.FirstSeenUtc;
                NewAppIds = InventoryCache.NewApps(cached.FirstSeenUtc, DateTime.UtcNow);
                Drives = await Task.Run(Volumes.All);
                LastScan = cached.SavedUtc.ToLocalTime();
                IsFromCache = true;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        try
        {
            var previous = Apps;
            var (apps, drives) = await Task.Run(() => (new AppInventory(AppServices.Rules).Scan(), Volumes.All()));
            if (DemoApp() is { } demo) apps = apps.Append(demo).ToList();
            InventoryCache.CarryOverSizes(apps, previous);
            var now = DateTime.UtcNow;
            _firstSeen = InventoryCache.UpdateFirstSeen(_firstSeen ?? (previous.Count > 0 ? null : cached?.FirstSeenUtc), apps, now);
            NewAppIds = InventoryCache.NewApps(_firstSeen, now);
            Apps = apps;
            Drives = drives;
            LastScan = DateTime.Now;
            IsFromCache = false;
            _otherByDrive.Clear();
        }
        finally
        {
            IsScanning = false;
        }
        Changed?.Invoke(this, EventArgs.Empty);

        IsMeasuring = true;
        try
        {
            var lastUpdate = DateTime.UtcNow;
            var progress = new Progress<int>(_ =>
            {
                if ((DateTime.UtcNow - lastUpdate).TotalMilliseconds < 1500) return;
                lastUpdate = DateTime.UtcNow;
                Changed?.Invoke(this, EventArgs.Empty);
            });
            // Desktop apps first: they are the ones that can be moved now.
            await AppInventory.MeasureAsync(Apps.OrderBy(a => a.Kind == AppKind.Store ? 1 : 0), 4, progress);
            UserFolderBytesByDrive = await Task.Run(MeasureUserFolders);
            Drives = await Task.Run(Volumes.All);
        }
        finally
        {
            IsMeasuring = false;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        var snapshot = new InventorySnapshot
        {
            SavedUtc = DateTime.UtcNow,
            Apps = Apps.Where(a => a.Id != "demo").ToList(),
            UserFolderBytesByDrive = new Dictionary<string, long>(UserFolderBytesByDrive, StringComparer.OrdinalIgnoreCase),
            FirstSeenUtc = _firstSeen ?? new(),
        };
        try
        {
            await Task.Run(() => InventoryCache.Save(snapshot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Saving the app list failed", ex);
        }
    }

    private static InstalledApp? DemoApp()
    {
        var folder = AppServices.DemoAppFolder;
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var path = PathSafety.Normalize(folder);
        if (!Directory.Exists(path)) return null;
        var app = new InstalledApp
        {
            Id = "demo",
            Name = "Demo App",
            Publisher = "SpaceShift",
            Version = "1.0",
            Kind = AppKind.Desktop,
            Scope = AppScope.User,
            InstallLocation = path,
            Rating = Rating.Safe,
            RatingReason = "Demo folder for trying the move flow",
        };
        app.Locations.Add(new AppLocation
        {
            Kind = LocationKind.Program,
            Path = path,
            Confidence = Confidence.Confirmed,
            Source = "demo",
            LinkTarget = Junction.GetTarget(path),
        });
        if (app.Locations[0].IsLink) app.Rating = Rating.Moved;
        return app;
    }

    private static Dictionary<string, long> MeasureUserFolders()
    {
        var folders = UserFolderPaths();
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var root = Path.GetPathRoot(folder) ?? string.Empty;
            var size = FolderSizer.Measure(folder);
            result[root] = result.GetValueOrDefault(root) + size.Bytes;
        }
        return result;
    }
}
