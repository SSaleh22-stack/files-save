using CommunityToolkit.Mvvm.ComponentModel;
using FilesSave.Core.FileSystem;
using FilesSave.Core.Models;
using FilesSave.Core.Scanning;
using FilesSave.Core.Sizing;

namespace FilesSave.App.Services;

/// <summary>
/// Scans installed apps, then measures their folders and the user folders in the background.
/// Raises <see cref="Changed"/> on the UI thread as results arrive.
/// </summary>
public sealed partial class InventoryService : ObservableObject
{
    private Task? _running;

    [ObservableProperty]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    public partial bool IsMeasuring { get; set; }

    public DateTime? LastScan { get; private set; }

    public IReadOnlyList<InstalledApp> Apps { get; private set; } = [];

    public IReadOnlyList<VolumeDetails> Drives { get; private set; } = [];

    /// <summary>Total size of Desktop, Documents, Downloads, Pictures, Music and Videos per drive root.</summary>
    public IReadOnlyDictionary<string, long> UserFolderBytesByDrive { get; private set; } = new Dictionary<string, long>();

    public event EventHandler? Changed;

    public bool HasScanned => LastScan is not null;

    public InstalledApp? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);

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
        try
        {
            var (apps, drives) = await Task.Run(() => (new AppInventory(AppServices.Rules).Scan(), Volumes.All()));
            if (DemoApp() is { } demo) apps = apps.Append(demo).ToList();
            Apps = apps;
            Drives = drives;
            LastScan = DateTime.Now;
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
            Publisher = "Files Save",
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
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        };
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
