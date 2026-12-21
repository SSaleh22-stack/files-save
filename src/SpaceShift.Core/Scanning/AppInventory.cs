using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Rules;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.Scanning;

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
        foreach (var app in apps) _finder.Populate(app);
        MarkSharedFolders(apps);
        foreach (var app in apps) Rate(app);
        return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Blocks any folder that also contains another app's install folder (for example an app installed
    /// straight into D:\Program Files): moving it would move the other apps too.
    /// </summary>
    internal static void MarkSharedFolders(IReadOnlyList<InstalledApp> apps)
    {
        var installs = apps
            .Where(a => a.InstallLocation is not null)
            .Select(a => (App: a, Path: PathSafety.Normalize(a.InstallLocation!)))
            .ToList();
        foreach (var app in apps)
        {
            foreach (var location in app.Locations)
            {
                var others = installs
                    .Where(o => !ReferenceEquals(o.App, app)
                                && !PathSafety.AreSame(o.Path, location.Path)
                                && PathSafety.IsSameOrUnder(o.Path, location.Path))
                    .Select(o => o.App.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                // A differently named app installed in this very folder (Office's per-language entries, suites):
                // moving the folder for one app moves it for all of them.
                var sharing = installs
                    .Where(o => !ReferenceEquals(o.App, app)
                                && !string.Equals(o.App.Name, app.Name, StringComparison.OrdinalIgnoreCase)
                                && PathSafety.AreSame(o.Path, location.Path))
                    .Select(o => o.App.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (others.Count > 0)
                    location.BlockedReason = "Also holds other apps: " + string.Join(", ", others.Take(3)) + (others.Count > 3 ? "…" : "");
                else if (sharing.Count > 0)
                    location.BlockedReason = "Also used by: " + string.Join(", ", sharing.Take(3)) + (sharing.Count > 3 ? "…" : "");
                else if (PathSafety.IsProtected(location.Path, out var why))
                    location.BlockedReason = why;
            }
        }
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

        var blockedProgram = app.Locations.FirstOrDefault(l => l.Kind == LocationKind.Program && l.BlockedReason is not null);
        bool dataMovable = app.Locations.Any(l => l.Kind != LocationKind.Program && l.BlockedReason is null);

        var rule = app.RuleId is null ? null : _rules.Get(app.RuleId);
        if (RulesDatabase.ParseRating(rule?.Rating) is { } ruled)
        {
            if (ruled == Rating.Safe && blockedProgram is not null)
            {
                app.Rating = dataMovable ? Rating.Caution : Rating.NotMovable;
                app.RatingReason = $"Its install folder can't be moved ({blockedProgram.BlockedReason})" +
                                   (dataMovable ? "; its data folders can." : ".");
                return;
            }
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

        if (blockedProgram is not null)
        {
            app.Rating = Rating.NotMovable;
            app.RatingReason = blockedProgram.BlockedReason;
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
