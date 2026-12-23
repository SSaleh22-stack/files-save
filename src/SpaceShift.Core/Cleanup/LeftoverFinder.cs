using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.Cleanup;

/// <summary>
/// Finds folders in AppData, ProgramData and Program Files that no installed app seems to use:
/// not part of any app's folders, no name match with an installed app or publisher,
/// untouched for a while and big enough to matter. Always rated Caution and never pre-selected.
/// </summary>
public sealed class LeftoverFinder
{
    private static readonly HashSet<string> NeverLeftovers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Temp", "Programs", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps",
        "Publishers", "Package Cache", "Common Files", "Intel", "NVIDIA", "NVIDIA Corporation", "AMD", "ATI", "Realtek",
        "dotnet", "PackageManagement", "WindowsPowerShell", "Reference Assemblies", "MSBuild", "IIS", "IIS Express",
        "Uninstall Information", "ModifiableWindowsApps", "WindowsApps", "Windows Defender", "Windows NT", "Windows Mail",
        "Windows Media Player", "Windows Photo Viewer", "Windows Sidebar", "Windows Security", "Internet Explorer",
        "Microsoft Help", "Application Data", "Desktop", "Documents", "Start Menu", "Templates", "USOPrivate", "USOShared",
        "ssh", "regid.1991-06.com.microsoft", "SoftwareDistribution", "Mozilla", "Google", "Adobe", "Apple", "Apple Computer",
        "SpaceShift", "FilesSave", "Files Save", "NuGet", "npm", "npm-cache", "pip", "Python", "Steam", "Origin", "Epic", "Packaged", "History",
        "Sun", "Oracle", "Java", "VirtualStore", "PeerDistRepub", "Downloaded Installations", "Squirrel", "Huawei",
        "WSL", "ModifiableWindowsApps", "ms-playwright", "Pub", "pnpm", "Yarn", "go-build", "JetBrains", "Docker",
    };

    /// <summary>A folder name that Windows or many apps use, so it says nothing about whose it is.</summary>
    internal static bool IsSharedName(string name) => NeverLeftovers.Contains(name)
        || name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase);

    private readonly IReadOnlyList<InstalledApp> _apps;
    private readonly IReadOnlyList<string> _roots;
    private readonly TimeSpan _minIdle;
    private readonly long _minBytes;

    public LeftoverFinder(IReadOnlyList<InstalledApp> apps, IReadOnlyList<string>? roots = null,
        TimeSpan? minIdle = null, long minBytes = 10L * 1024 * 1024)
    {
        _apps = apps;
        _roots = roots ?? DefaultRoots();
        _minIdle = minIdle ?? TimeSpan.FromDays(90);
        _minBytes = minBytes;
    }

    public static IReadOnlyList<string> DefaultRoots() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
    ];

    public IReadOnlyList<CleanupItem> Find(CancellationToken ct = default)
    {
        var appPaths = _apps
            .SelectMany(a => a.Locations.Select(l => l.Path).Append(a.InstallLocation))
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => PathSafety.Normalize(p!))
            .ToList();
        var names = _apps
            .SelectMany(a => new[] { a.Name, a.Publisher })
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .SelectMany(n => Tokens(n!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var results = new List<CleanupItem>();
        foreach (var root in _roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<DirectoryInfo> dirs;
            try { dirs = new DirectoryInfo(root).EnumerateDirectories().ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

            foreach (var dir in dirs)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsCandidate(dir, appPaths, names)) continue;
                var size = FolderSizer.Measure(dir.FullName, ct);
                if (size.Bytes < _minBytes || size.Inaccessible > 0) continue;
                var lastWrite = NewestWrite(dir);
                if (DateTime.UtcNow - lastWrite < _minIdle) continue;
                results.Add(new CleanupItem
                {
                    Id = "leftover:" + dir.FullName,
                    Kind = CleanupKind.Leftover,
                    Name = dir.Name,
                    Note = dir.FullName,
                    Rating = Rating.Caution,
                    Paths = [dir.FullName],
                    ContentsOnly = false,
                    Bytes = size.Bytes,
                    Files = size.Files,
                    LastModifiedUtc = lastWrite,
                });
            }
        }
        return results.OrderByDescending(r => r.Bytes).ToList();
    }

    internal bool IsCandidate(DirectoryInfo dir, IReadOnlyList<string> appPaths, HashSet<string> appNameTokens)
    {
        var name = dir.Name;
        if (name.StartsWith('.') || name.StartsWith('$') || name.StartsWith('{')) return false;
        if (IsSharedName(name)) return false;
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || dir.Attributes.HasFlag(FileAttributes.System)) return false;
        if (PathSafety.IsProtected(dir.FullName, out _)) return false;

        var path = PathSafety.Normalize(dir.FullName);
        // Part of an app's folders (or holds one): not a leftover.
        if (appPaths.Any(p => PathSafety.IsSameOrUnder(p, path) || PathSafety.IsSameOrUnder(path, p))) return false;
        // Its name matches an installed app or publisher: probably still used.
        if (Tokens(name).Any(appNameTokens.Contains)) return false;
        return true;
    }

    /// <summary>Significant words of a name, lower-case, letters and digits only ("Adobe Inc." → "adobe").</summary>
    internal static IEnumerable<string> Tokens(string text)
    {
        var words = new string(text.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words)
            if (w.Length >= 4 && !CommonWords.Contains(w)) yield return w;
        // Also the whole name squashed together: "Visual Studio Code" → "visualstudiocode".
        var squashed = string.Concat(words);
        if (squashed.Length >= 4) yield return squashed;
    }

    internal static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "corporation", "software", "system", "systems", "update", "tools", "driver", "drivers", "service", "services",
        "runtime", "edition", "version", "client", "desktop", "studio", "player", "manager", "setup", "data", "files",
        "program", "programs", "foundation", "technologies", "limited", "group", "online",
    };

    private static DateTime NewestWrite(DirectoryInfo dir)
    {
        var newest = dir.LastWriteTimeUtc;
        try
        {
            foreach (var file in dir.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (file.LastWriteTimeUtc > newest) newest = file.LastWriteTimeUtc;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return newest;
    }
}
