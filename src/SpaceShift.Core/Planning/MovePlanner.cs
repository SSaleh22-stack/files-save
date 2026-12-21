using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;

namespace SpaceShift.Core.Planning;

/// <summary>A suggested move: the folders of one app that can go to another drive, and the space it frees.</summary>
public sealed record Recommendation(InstalledApp App, IReadOnlyList<AppLocation> Locations, long Bytes);

/// <summary>Decides what can be moved, where it should go, and what to recommend first.</summary>
public static class MovePlanner
{
    /// <summary>
    /// Folders of an app that can be moved: not already linked, not protected, and Confirmed
    /// (Likely too when <paramref name="includeLikely"/>). Optionally only those on one drive.
    /// </summary>
    public static IReadOnlyList<AppLocation> MovableLocations(InstalledApp app, string? onDriveRoot = null, bool includeLikely = false)
    {
        if (app.Kind == AppKind.Store || app.Rating == Rating.NotMovable) return [];
        return app.Locations
            .Where(l => !l.IsLink && l.BlockedReason is null)
            .Where(l => includeLikely || l.Confidence == Confidence.Confirmed)
            .Where(l => !PathSafety.IsProtected(l.Path, out _))
            .Where(l => onDriveRoot is null || SameRoot(l.Path, onDriveRoot))
            .ToList();
    }

    /// <summary>
    /// Apps rated Safe (and Caution when <paramref name="includeCaution"/>) whose confirmed folders on the system
    /// drive free the most space, largest first.
    /// </summary>
    public static IReadOnlyList<Recommendation> Recommend(IEnumerable<InstalledApp> apps, string systemDriveRoot, int max = 4,
        bool includeCaution = false)
    {
        return apps
            .Where(a => a.Rating == Rating.Safe || (includeCaution && a.Rating == Rating.Caution))
            .Select(a =>
            {
                var locations = MovableLocations(a, systemDriveRoot);
                long bytes = locations.Sum(l => l.SizeBytes ?? 0);
                return new Recommendation(a, locations, bytes);
            })
            .Where(r => r.Locations.Count > 0 && r.Bytes > 0)
            .OrderByDescending(r => r.Bytes)
            .Where(NotAlreadyRecommended())
            .Take(max)
            .ToList();
    }

    /// <summary>Skips a recommendation whose folders overlap one already listed (the same folder counted for two apps).</summary>
    private static Func<Recommendation, bool> NotAlreadyRecommended()
    {
        var taken = new List<string>();
        return r =>
        {
            var paths = r.Locations.Select(l => PathSafety.Normalize(l.Path)).ToList();
            if (paths.Any(p => taken.Any(t => PathSafety.IsSameOrUnder(p, t) || PathSafety.IsSameOrUnder(t, p)))) return false;
            taken.AddRange(paths);
            return true;
        };
    }

    /// <summary>Drives a folder can be moved to: ready, internal, NTFS or ReFS, and not the folder's own drive.</summary>
    public static IReadOnlyList<VolumeDetails> EligibleTargetDrives(string sourcePath, IEnumerable<VolumeDetails> volumes)
    {
        var sourceRoot = Path.GetPathRoot(PathSafety.Normalize(sourcePath)) ?? string.Empty;
        return volumes
            .Where(v => v.IsReady && v.DriveType == DriveType.Fixed && v.SupportsLinks)
            .Where(v => !string.Equals(v.Root, sourceRoot, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(v => v.FreeBytes)
            .ToList();
    }

    /// <summary>The eligible drive with the most free space, or null when there is none.</summary>
    public static VolumeDetails? DefaultTargetDrive(string sourcePath, IEnumerable<VolumeDetails> volumes) =>
        EligibleTargetDrives(sourcePath, volumes).FirstOrDefault();

    /// <summary>
    /// Where a folder goes on the target drive: &lt;drive&gt;\Apps\&lt;app&gt;\&lt;folder&gt;, or &lt;drive&gt;\Apps\&lt;app&gt;
    /// when the folder already carries the app's name. A number is added if that place is taken.
    /// </summary>
    public static string TargetFor(InstalledApp app, AppLocation location, string driveRoot, string folderName = "Apps")
    {
        var appFolder = SanitizeFolderName(app.Name);
        var leaf = SanitizeFolderName(Path.GetFileName(PathSafety.Normalize(location.Path)));
        // Program folders go into the protected container, whatever folder name is set for other moves.
        if (FileSystem.ProtectedContainer.IsSystemLocation(location.Path)) folderName = FileSystem.ProtectedContainer.FolderName;
        var root = Path.Combine(EnsureRoot(driveRoot), SanitizeFolderName(folderName));
        var candidate = Comparable(leaf) == Comparable(appFolder)
            ? Path.Combine(root, appFolder)
            : Path.Combine(root, appFolder, leaf);
        return Unique(candidate);
    }

    /// <summary>"Demo App", "DemoApp" and "demo-app" compare equal.</summary>
    private static string Comparable(string name) =>
        new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        return string.IsNullOrEmpty(cleaned) ? "App" : cleaned;
    }

    private static string Unique(string path)
    {
        bool Taken(string p) => File.Exists(p) || (Directory.Exists(p) && Directory.EnumerateFileSystemEntries(p).Any());
        if (!Taken(path)) return path;
        for (int i = 2; i < 1000; i++)
        {
            var next = $"{path} ({i})";
            if (!Taken(next)) return next;
        }
        return $"{path} ({Guid.NewGuid():N})";
    }

    private static string EnsureRoot(string driveRoot)
    {
        var r = driveRoot.Trim();
        if (r.Length == 2 && r[1] == ':') r += "\\";
        return r;
    }

    private static bool SameRoot(string path, string root) =>
        string.Equals(Path.GetPathRoot(path), EnsureRoot(root), StringComparison.OrdinalIgnoreCase);
}
