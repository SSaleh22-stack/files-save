using SpaceShift.Core.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpaceShift.Core.Scanning;

/// <summary>Lists Microsoft Store (MSIX) apps installed for the current user.</summary>
public static class StoreAppScanner
{
    public static IReadOnlyList<InstalledApp> Scan()
    {
        var results = new List<InstalledApp>();
        IEnumerable<Package> packages;
        try
        {
            packages = new PackageManager().FindPackagesForUser(string.Empty);
        }
        catch (Exception)
        {
            return results;
        }

        foreach (var package in packages)
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage || package.IsBundle) continue;
                if (package.SignatureKind == PackageSignatureKind.System) continue;
                // Runtimes, language packs and Windows plumbing have no Start menu entry.
                if (!HasStartMenuEntry(package)) continue;

                var id = package.Id;
                var name = Try(() => package.DisplayName);
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    name = id.Name;

                var v = id.Version;
                results.Add(new InstalledApp
                {
                    Id = "store:" + id.FamilyName,
                    Name = name,
                    Publisher = Try(() => package.PublisherDisplayName),
                    Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    Kind = AppKind.Store,
                    Scope = AppScope.User,
                    InstallDate = Try(() => (DateOnly?)DateOnly.FromDateTime(package.InstalledDate.LocalDateTime)),
                    InstallLocation = Try(() => package.InstalledPath) ?? Try(() => package.InstalledLocation.Path),
                    PackageFamilyName = id.FamilyName,
                    IconSource = Try(() => ResolveLogo(package.Logo)),
                });
            }
            catch (Exception)
            {
                // A package that can't be read; skip it.
            }
        }
        return results;
    }

    /// <summary>
    /// The package logo is declared without its scale qualifier (Assets\StoreLogo.png) while the files on disk
    /// carry one (StoreLogo.scale-100.png). Finds the file that exists.
    /// </summary>
    internal static string? ResolveLogo(Uri? logo)
    {
        if (logo is null || !logo.IsFile) return null;
        var path = logo.LocalPath;
        if (File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path);
        if (dir is null || !Directory.Exists(dir)) return null;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var candidates = Directory.EnumerateFiles(dir, stem + ".*" + ext).ToList();
        string[] preferred = [".scale-200", ".targetsize-48", ".scale-150", ".scale-100", ".targetsize-32"];
        foreach (var p in preferred)
        {
            var hit = candidates.FirstOrDefault(c => Path.GetFileName(c).Contains(p, StringComparison.OrdinalIgnoreCase)
                                                     && !c.Contains("contrast-", StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return candidates.FirstOrDefault(c => !c.Contains("contrast-", StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasStartMenuEntry(Package package)
    {
        try { return package.GetAppListEntries().Count > 0; }
        catch (Exception) { return true; } // can't tell: keep it
    }

    private static T? Try<T>(Func<T> get)
    {
        try { return get(); }
        catch (Exception) { return default; }
    }
}
