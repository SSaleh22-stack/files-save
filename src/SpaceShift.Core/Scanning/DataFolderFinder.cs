using System.Text.RegularExpressions;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Rules;

namespace SpaceShift.Core.Scanning;

/// <summary>
/// Works out which folders belong to an app: its install folder, its Store package data,
/// community rules (Confirmed), and folders in AppData and ProgramData whose names match
/// the app or publisher (Likely).
/// </summary>
public sealed class DataFolderFinder
{
    private readonly RulesDatabase _rules;
    private readonly IReadOnlyList<(string Root, LocationKind Kind)> _roots;

    public DataFolderFinder(RulesDatabase rules, IReadOnlyList<(string Root, LocationKind Kind)>? roots = null)
    {
        _rules = rules;
        _roots = roots ?? DefaultRoots();
    }

    public static IReadOnlyList<(string Root, LocationKind Kind)> DefaultRoots() =>
    [
        (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LocationKind.RoamingData),
        (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LocationKind.LocalData),
        (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), LocationKind.SharedData),
    ];

    public void Populate(InstalledApp app)
    {
        void Add(LocationKind kind, string path, Confidence confidence, string source)
        {
            string p;
            try { p = PathSafety.Normalize(path); }
            catch (Exception) { return; }
            if (!Directory.Exists(p)) return;
            if (confidence == Confidence.Likely && PathSafety.IsProtected(p, out _)) return;
            // Skip a folder already covered by one we have; replace ones it covers.
            if (app.Locations.Any(l => PathSafety.IsSameOrUnder(p, l.Path))) return;
            // A name match never replaces a folder we are sure of (Google\Chrome over the rule's Google\Chrome\User Data).
            if (confidence == Confidence.Likely
                && app.Locations.Any(l => l.Confidence == Confidence.Confirmed && PathSafety.IsSameOrUnder(l.Path, p))) return;
            app.Locations.RemoveAll(l => PathSafety.IsSameOrUnder(l.Path, p));
            app.Locations.Add(new AppLocation
            {
                Kind = kind,
                Path = p,
                Confidence = confidence,
                Source = source,
                LinkTarget = Junction.GetTarget(p),
            });
        }

        if (app.InstallLocation is { } install)
            Add(LocationKind.Program, install, Confidence.Confirmed, app.Kind == AppKind.Store ? "package" : "registry");

        if (app.Kind == AppKind.Store && app.PackageFamilyName is { } family)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Add(LocationKind.LocalData, System.IO.Path.Combine(local, "Packages", family), Confidence.Confirmed, "package");
        }

        var rule = _rules.FindFor(app);
        if (rule is not null)
        {
            app.RuleId = rule.Id;
            foreach (var location in rule.Locations)
                foreach (var path in RulesDatabase.ExpandPath(location.Path))
                    Add(RulesDatabase.ParseKind(location.Kind), path, Confidence.Confirmed, "rule:" + rule.Id);
        }

        if (app.Kind == AppKind.Desktop)
        {
            foreach (var (root, kind) in _roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (var candidate in Candidates(app))
                    Add(kind, System.IO.Path.Combine(root, candidate), Confidence.Likely, "name match");
            }
        }
    }

    /// <summary>Relative folder names to look for, from the app and publisher names.</summary>
    internal static IReadOnlyList<string> Candidates(InstalledApp app)
    {
        var name = CleanName(app.Name);
        var publisher = CleanPublisher(app.Publisher);
        var list = new List<string>();
        if (name.Length >= 3) list.Add(name);
        if (publisher is not null)
        {
            if (name.StartsWith(publisher + " ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = name[(publisher.Length + 1)..].Trim();
                if (rest.Length >= 3)
                {
                    list.Add(rest);
                    list.Add(System.IO.Path.Combine(publisher, rest));
                }
            }
            if (name.Length >= 3) list.Add(System.IO.Path.Combine(publisher, name));
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static string CleanName(string name)
    {
        var n = Regex.Replace(name, @"\s*\((x64|x86|64-bit|32-bit|amd64|arm64|64 bit|32 bit)\)", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s+v?\d+(\.\d+)+.*$", "");
        return n.Trim();
    }

    internal static string? CleanPublisher(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) return null;
        var p = Regex.Replace(publisher.Trim(),
            @"[,.]?\s*(Inc|Incorporated|LLC|Ltd|Limited|Corporation|Corp|GmbH|AB|B\.V|S\.A|Co)\.?$", "",
            RegexOptions.IgnoreCase).Trim();
        return p.Length >= 2 ? p : null;
    }
}
