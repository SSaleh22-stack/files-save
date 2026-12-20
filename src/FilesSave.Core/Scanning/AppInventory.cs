using FilesSave.Core.FileSystem;
using FilesSave.Core.Models;
using FilesSave.Core.Rules;
using FilesSave.Core.Sizing;

namespace FilesSave.Core.Scanning;

/// <summary>Finds every installed app, the folders it uses, and how safe it is to move.</summary>
public sealed class AppInventory
{
    private readonly RulesDatabase _rules;
    private readonly DataFolderFinder _finder;
    private readonly ServiceInspector _services;

    public AppInventory(RulesDatabase? rules = null)
    {
        _rules = rules ?? RulesDatabase.LoadBuiltIn();
        _finder = new DataFolderFinder(_rules);
        _services = new ServiceInspector();
    }

    public IReadOnlyList<InstalledApp> Scan(bool includeStoreApps = true)
    {
        var apps = new List<InstalledApp>(Win32AppScanner.Scan());
        if (includeStoreApps) apps.AddRange(StoreAppScanner.Scan());
        foreach (var app in apps)
        {
            _finder.Populate(app);
            Rate(app);
        }
        return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Measures every location of the given apps, a few folders at a time.</summary>
    public static async Task MeasureAsync(
        IEnumerable<InstalledApp> apps, int parallelism = 4, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var locations = apps.SelectMany(a => a.Locations).ToList();
        int done = 0;
        await Parallel.ForEachAsync(
            locations,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
            async (location, token) =>
            {
                var size = await FolderSizer.MeasureAsync(location.Path, token);
                location.SizeBytes = size.Bytes;
                progress?.Report(Interlocked.Increment(ref done));
            });
    }

    private void Rate(InstalledApp app)
    {
        if (app.Locations.Any(l => l.IsLink))
        {
            app.Rating = Rating.Moved;
            app.RatingReason = "Already moved: " + string.Join(", ",
                app.Locations.Where(l => l.IsLink).Select(l => $"{l.Path} → {l.LinkTarget}"));
            return;
        }

        var rule = app.RuleId is null ? null : _rules.Get(app.RuleId);
        if (RulesDatabase.ParseRating(rule?.Rating) is { } ruled)
        {
            app.Rating = ruled;
            app.RatingReason = rule!.Reason;
            return;
        }

        if (app.Kind == AppKind.Store)
        {
            app.Rating = Rating.Safe;
            app.RatingReason = "Store app: moves with Windows' own tool";
            return;
        }

        if (app.InstallLocation is null)
        {
            app.Rating = Rating.NotMovable;
            app.RatingReason = "Install folder not found";
            return;
        }

        if (PathSafety.IsProtected(app.InstallLocation, out var why))
        {
            app.Rating = Rating.NotMovable;
            app.RatingReason = why;
            return;
        }

        var services = _services.ServicesUnder(app.InstallLocation);
        if (services.Any(s => s.IsDriver))
        {
            app.Rating = Rating.NotMovable;
            app.RatingReason = "Installs a driver: " + string.Join(", ", services.Where(s => s.IsDriver).Select(s => s.Name));
            return;
        }
        if (services.Count > 0)
        {
            app.Rating = Rating.Caution;
            app.RatingReason = "Runs a Windows service: " + string.Join(", ", services.Select(s => s.Name));
            return;
        }

        app.Rating = Rating.Caution;
        app.RatingReason = "No community rule yet; safety checks run before any move";
    }
}
