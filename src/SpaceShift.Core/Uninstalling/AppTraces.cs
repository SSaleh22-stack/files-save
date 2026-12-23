using System.Text.RegularExpressions;
using SpaceShift.Core.Cleanup;
using SpaceShift.Core.DiskMap;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Scanning;
using SpaceShift.Core.Sizing;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.Uninstalling;

/// <summary>A folder or shortcut an uninstalled app left behind.</summary>
public sealed class AppTrace
{
    public required string Path { get; init; }
    public required LocationKind Kind { get; init; }
    public required Confidence Confidence { get; init; }
    public bool IsShortcut { get; init; }

    /// <summary>An install folder outside the usual places, such as C:\xampp: people keep their own work in those.</summary>
    public bool MayHoldOwnFiles { get; init; }

    /// <summary>SpaceShift moved this folder; the link it left goes too.</summary>
    public long? MoveId { get; init; }
    public string? LinkPath { get; init; }

    public long Bytes { get; set; }
    public long Files { get; set; }

    /// <summary>Selected from the start: surely the app's, and not a place for the person's own files.</summary>
    public bool IsSuggested => Confidence == Confidence.Confirmed && !MayHoldOwnFiles && Kind != LocationKind.UserFiles;
}

/// <param name="AdminMoves">Folders of the app that were moved with administrator rights. Only the helper may touch those, so they stay.</param>
public sealed record TraceScan(IReadOnlyList<AppTrace> Traces, IReadOnlyList<Operation> AdminMoves);

/// <summary>Where apps leave things. Tests use their own.</summary>
public sealed record TracePlaces(
    IReadOnlyList<(string Root, LocationKind Kind)> Data,
    IReadOnlyList<string> Programs,
    string? Profile,
    IReadOnlyList<(string Root, bool Deep)> Shortcuts)
{
    public static TracePlaces OfThisPc()
    {
        static string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = Of(Environment.SpecialFolder.LocalApplicationData);
        return new TracePlaces(
            [
                .. DataFolderFinder.DefaultRoots(),
                (Path.Combine(Path.GetDirectoryName(local) ?? local, "LocalLow"), LocationKind.LocalData),
                (PathSafety.Normalize(Path.GetTempPath()), LocationKind.Cache),
            ],
            [Of(Environment.SpecialFolder.ProgramFiles), Of(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(local, "Programs")],
            Of(Environment.SpecialFolder.UserProfile),
            [
                (Of(Environment.SpecialFolder.StartMenu), true), (Of(Environment.SpecialFolder.CommonStartMenu), true),
                (Of(Environment.SpecialFolder.DesktopDirectory), false), (Of(Environment.SpecialFolder.CommonDesktopDirectory), false),
            ]);
    }
}

/// <summary>
/// Finds what an uninstalled app left behind: its own folders, folders named after it where apps keep data, and shortcuts
/// that lead nowhere now. Anything an app that is still installed uses, or might use, is left out. When in doubt it isn't shown.
/// </summary>
public sealed partial class AppTraceFinder
{
    private readonly OperationJournal _journal;
    private readonly TracePlaces _places;
    private readonly IKnownFolderApi? _folders;
    private readonly string? _appDirectory;
    private readonly Func<string, bool> _runsService;
    private readonly IReadOnlyList<string> _inUse;
    private readonly HashSet<string> _claimedNames;
    private readonly HashSet<string> _otherMakers;

    /// <summary>The app's install folder, unless it is really a folder many apps share.</summary>
    private readonly string? _ownFolder;

    /// <param name="installed">Every app installed now, from a scan made after the app was uninstalled.</param>
    public AppTraceFinder(InstalledApp app, IReadOnlyList<InstalledApp> installed, OperationJournal journal, TracePlaces? places = null,
        IKnownFolderApi? folders = null, string? appDirectory = null, Func<string, bool>? runsService = null)
    {
        App = app;
        _journal = journal;
        _places = places ?? TracePlaces.OfThisPc();
        _ownFolder = app.InstallLocation is { } install && IsOwnFolder(PathSafety.Normalize(install)) ? PathSafety.Normalize(install) : null;
        var remaining = installed.Where(a => a.Id != app.Id && !WentWithApp(a)).ToList();
        _folders = folders;
        _appDirectory = appDirectory;
        if (runsService is null)
        {
            var services = new Lazy<ServiceInspector>(() => new ServiceInspector());
            runsService = folder => services.Value.ServicesUnder(folder).Count > 0;
        }
        _runsService = runsService;
        _inUse = remaining.SelectMany(a => a.Locations.SelectMany(l => new[] { l.Path, l.LinkTarget }).Append(a.InstallLocation))
            .Where(p => !string.IsNullOrEmpty(p)).Select(p => PathSafety.Normalize(p!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _claimedNames = remaining.SelectMany(NamesOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _otherMakers = remaining.Select(a => DataFolderFinder.CleanPublisher(a.Publisher)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public InstalledApp App { get; }

    public TraceScan Find(CancellationToken ct = default)
    {
        var moves = CompletedMoves();
        var candidates = new List<AppTrace>();
        var adminMoves = new List<Operation>();

        void Add(string path, LocationKind kind, Confidence confidence)
        {
            string p;
            try { p = PathSafety.Normalize(path); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return; }

            bool installFolder = kind == LocationKind.Program && confidence == Confidence.Confirmed;
            if (installFolder && !IsOwnFolder(p)) return;
            bool own = installFolder && !IsInUsualPlace(p);
            foreach (var move in moves.Where(m => PathSafety.AreSame(m.Source, p)))
            {
                if (ElevatedTag.IsMirror(move.Tag)) adminMoves.Add(move);
                else candidates.Add(new AppTrace
                {
                    Path = PathSafety.Normalize(move.Target), Kind = kind, Confidence = confidence, MayHoldOwnFiles = own, MoveId = move.Id,
                    LinkPath = PointsTo(p, move.Target) ? p : null,
                });
            }
            candidates.Add(new AppTrace { Path = p, Kind = kind, Confidence = confidence, MayHoldOwnFiles = own });
        }

        // Added by itself too: a folder named after the app may have taken its place in the list.
        if (App.InstallLocation is { } install) Add(install, LocationKind.Program, Confidence.Confirmed);
        foreach (var location in App.Locations) Add(location.Path, location.Kind, location.Confidence);
        if (App.Kind == AppKind.Desktop)
        {
            foreach (var name in NamesOf(App))
            {
                foreach (var (root, kind) in _places.Data.Where(r => !string.IsNullOrEmpty(r.Root)))
                {
                    Add(Path.Combine(root, name), kind, Confidence.Likely);
                    if (!name.Contains('\\')) Add(Path.Combine(root, name + "-updater"), LocationKind.Cache, Confidence.Likely);
                }
                foreach (var root in _places.Programs.Where(r => !string.IsNullOrEmpty(r)))
                    Add(Path.Combine(root, name), LocationKind.Program, Confidence.Likely);
                if (!string.IsNullOrEmpty(_places.Profile) && !name.Contains('\\') && !name.Contains(' '))
                    Add(Path.Combine(_places.Profile, "." + name.ToLowerInvariant()), LocationKind.UserFiles, Confidence.Likely);
            }
        }

        var found = new List<AppTrace>();
        // Outer folders first, so what is inside one of them isn't listed again. Of two for the same folder, the surer one.
        foreach (var trace in candidates.OrderBy(c => c.Path.Length).ThenBy(c => c.Confidence))
        {
            ct.ThrowIfCancellationRequested();
            if (found.Any(f => PathSafety.IsSameOrUnder(trace.Path, f.Path)) || !IsAllowed(trace)) continue;
            var size = FolderSizer.Measure(trace.Path, ct);
            (trace.Bytes, trace.Files) = (size.Bytes, size.Files);
            found.Add(trace);
        }
        found.AddRange(DeadShortcuts(ct));
        return new TraceScan(
            found.OrderBy(f => f.IsShortcut).ThenBy(f => f.Confidence).ThenByDescending(f => f.Bytes).ToList(),
            adminMoves.DistinctBy(m => m.Id).ToList());
    }

    /// <summary>Whether it may be removed. Asked when it is found, and again right before it goes.</summary>
    public bool IsAllowed(AppTrace trace)
    {
        if (trace.IsShortcut) return IsDeadShortcut(trace.Path);
        var path = trace.Path;
        if (!Directory.Exists(path) || SafePaths.FirstLinkInPath(path) is not null) return false;
        if (Roots.Any(r => PathSafety.IsSameOrUnder(r, path))) return false;
        if (DeleteRules.FindBlock(path, isFolder: true, _journal, _folders, _appDirectory, afterUninstall: true, exceptMove: trace.MoveId) != DeleteBlock.None) return false;
        if (_inUse.Any(p => PathSafety.IsSameOrUnder(p, path) || PathSafety.IsSameOrUnder(path, p))) return false;
        if (trace.Confidence == Confidence.Likely && trace.MoveId is null && !IsOnlyThisAppsName(path)) return false;
        // A service that still runs from there means the uninstaller hasn't finished (often until a restart).
        return !_runsService(path);
    }

    /// <summary>The folders many apps keep their folders in.</summary>
    private IEnumerable<string> Roots => _places.Data.Select(d => d.Root).Concat(_places.Programs).Where(r => !string.IsNullOrEmpty(r));

    // ---- names

    /// <summary>
    /// Folder names the app may use, relative to a data folder: from its name and publisher, its install folder
    /// ("VideoLAN\VLC") and its program ("vlc").
    /// </summary>
    internal static IReadOnlyList<string> NamesOf(InstalledApp app)
    {
        if (app.Kind != AppKind.Desktop) return [];
        var names = new List<string>(DataFolderFinder.Candidates(app));
        if (app.InstallLocation is { } install)
        {
            var folder = PathSafety.Normalize(install);
            while (IsGeneric(Path.GetFileName(folder)) && Path.GetDirectoryName(folder) is { } up) folder = up;
            var leaf = Path.GetFileName(folder);
            if (leaf.Length >= 3 && !PathSafety.IsProtected(folder, out _))
            {
                names.Add(leaf);
                if (Path.GetDirectoryName(folder) is { } parent && Path.GetFileName(parent) is { Length: >= 2 } maker && !PathSafety.IsProtected(parent, out _))
                    names.Add(Path.Combine(maker, leaf));
            }
            var icon = Environment.ExpandEnvironmentVariables(app.IconSource ?? string.Empty).Split(',')[0].Trim().Trim('"');
            if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(icon) && PathSafety.IsSameOrUnder(icon, install)
                && Path.GetFileNameWithoutExtension(icon) is { Length: >= 3 } program && !IsGeneric(program))
                names.Add(program);
        }
        // A name from the registry must stay a name: no "..\", no "C:\", no wildcard.
        return names.Where(n => !IsGeneric(n) && !IsMaker(app, n) && n.Split('\\').All(p => p.Trim(' ', '.').Length > 0 && p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "app", "apps", "application", "applications", "current", "main", "dist", "release", "lib", "x64", "x86", "win64", "win32", "win-x64",
        "uninstall", "uninstaller", "uninst", "unins000", "install", "installer", "updater", "launcher", "launch", "start", "common", "shared",
        "resources", "temp", "local", "roaming", "documents", "downloads", "pictures", "photos", "music", "videos", "movies", "games", "projects",
        "work", "backup", "backups", "utilities", "portable", "media", "users", "public", "home", "new folder",
    };

    private static bool IsGeneric(string name) => GenericNames.Contains(name) || LeftoverFinder.CommonWords.Contains(name) || VersionName().IsMatch(name);

    [GeneratedRegex(@"^v?\d+([.\-_]\d+)*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionName();

    /// <summary>Folders in the profile that tools share or that hold keys. "Git" must never lead to ".git".</summary>
    private static readonly HashSet<string> SharedDotFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".ssh", ".config", ".cache", ".local", ".gnupg", ".aws", ".azure", ".kube", ".docker", ".android", ".nuget", ".dotnet",
    };

    /// <summary>No name that Windows, another installed app or its publisher goes by.</summary>
    private bool IsOnlyThisAppsName(string path)
    {
        if (!string.IsNullOrEmpty(_places.Profile) && string.Equals(Path.GetDirectoryName(path), PathSafety.Normalize(_places.Profile), StringComparison.OrdinalIgnoreCase))
            return !SharedDotFolders.Contains(Path.GetFileName(path)) && !_claimedNames.Contains(Path.GetFileName(path).TrimStart('.'))
                && !_otherMakers.Contains(Path.GetFileName(path).TrimStart('.'));

        var root = Roots.Where(r => PathSafety.IsSameOrUnder(path, r)).MaxBy(r => r.Length);
        if (root is null) return false;
        var name = Path.GetRelativePath(root, path);
        if (name == "." || !name.Contains('\\') && LeftoverFinder.IsSharedName(name)) return false;
        // Another app's maker goes by it, and it isn't simply this app's name ("Figma" by "Figma").
        if (_otherMakers.Contains(name) && Squash(name) != Squash(DataFolderFinder.CleanName(App.Name))) return false;
        return !_claimedNames.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase)
            || c.StartsWith(name + "\\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(root, c)));
    }

    // ---- install folders

    private bool IsInUsualPlace(string path) => Roots.Any(r => !PathSafety.AreSame(path, r) && PathSafety.IsSameOrUnder(path, r));

    /// <summary>
    /// Not when it was installed straight into a folder such as D:\Tools or D:\Program Files, or into its maker's folder,
    /// where other things are kept too.
    /// </summary>
    private bool IsOwnFolder(string path) =>
        !PathSafety.IsProtected(path, out _) && !Roots.Any(r => PathSafety.IsSameOrUnder(r, path)) && !IsMakersFolder(path)
        && (IsInUsualPlace(path) || IsNamedAfterApp(path));

    /// <summary>
    /// An entry that lived inside this app and can't be used or uninstalled without it, such as a website installed as an app
    /// from a browser that is gone now.
    /// </summary>
    private bool WentWithApp(InstalledApp other) =>
        _ownFolder is not null && other.Kind == AppKind.Desktop && other.UninstallCommand is { } command
        && command.Contains(_ownFolder + "\\", StringComparison.OrdinalIgnoreCase) && UninstallCommand.Parse(command) is null;

    private bool IsMakersFolder(string path) => IsMaker(App, Path.GetFileName(path));

    /// <summary>The name is the maker's ("Adobe") and not the app's own as well ("Discord" by "Discord").</summary>
    private static bool IsMaker(InstalledApp app, string name) => DataFolderFinder.CleanPublisher(app.Publisher) is { } maker
        && Squash(name) == Squash(maker) && Squash(maker) != Squash(DataFolderFinder.CleanName(app.Name));

    private bool IsNamedAfterApp(string folder)
    {
        while (IsGeneric(Path.GetFileName(folder)) && Path.GetDirectoryName(folder) is { } up) folder = up;
        var leaf = Squash(Path.GetFileName(folder));
        var name = Squash(DataFolderFinder.CleanName(App.Name));
        return leaf.Length >= 3 && name.Length >= 3 && (name.Contains(leaf, StringComparison.Ordinal) || leaf.Contains(name, StringComparison.Ordinal));
    }

    private static string Squash(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    // ---- moved folders

    private List<Operation> CompletedMoves() =>
        _journal.List(100_000).Where(o => o.Kind == OperationKind.Move && o.State == OperationState.Completed).ToList();

    internal static bool PointsTo(string link, string target) =>
        Junction.GetTarget(link) is { } actual && PathSafety.AreSame(actual, target);

    // ---- shortcuts

    private IEnumerable<AppTrace> DeadShortcuts(CancellationToken ct)
    {
        if (App.Kind != AppKind.Desktop || App.InstallLocation is null) yield break;
        foreach (var (root, deep) in _places.Shortcuts.Where(s => !string.IsNullOrEmpty(s.Root) && Directory.Exists(s.Root)))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*.lnk", options))
            {
                ct.ThrowIfCancellationRequested();
                if (IsDeadShortcut(file.FullName))
                    yield return new AppTrace { Path = file.FullName, Kind = LocationKind.Other, Confidence = Confidence.Confirmed, IsShortcut = true, Bytes = file.Length, Files = 1 };
            }
        }
    }

    /// <summary>
    /// It led into the app's folder and what it led to is gone, on a drive that is there. When the app shared its folder
    /// with others, the shortcut must also carry the app's name.
    /// </summary>
    private bool IsDeadShortcut(string path) =>
        File.Exists(path) && App.InstallLocation is { } install && ShortcutTarget.Read(path) is { } target
        && PathSafety.IsSameOrUnder(target, install) && Directory.Exists(Path.GetPathRoot(target)) && !File.Exists(target) && !Directory.Exists(target)
        && (_ownFolder is not null || Squash(Path.GetFileNameWithoutExtension(path)) == Squash(DataFolderFinder.CleanName(App.Name)));
}
