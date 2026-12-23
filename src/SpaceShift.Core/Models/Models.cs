namespace SpaceShift.Core.Models;

/// <summary>How an app was installed.</summary>
public enum AppKind { Desktop, Store }

/// <summary>Whether an app is installed for everyone or only for the current user.</summary>
public enum AppScope { Machine, User }

/// <summary>What a folder holds for an app.</summary>
public enum LocationKind { Program, RoamingData, LocalData, SharedData, Cache, UserFiles, Other }

/// <summary>How sure the app is that a folder belongs to an app.</summary>
public enum Confidence
{
    /// <summary>From the app's own registry entry, its package, or a community rule.</summary>
    Confirmed,
    /// <summary>From matching folder names against the app and publisher names.</summary>
    Likely,
}

/// <summary>Whether an app can be moved, as shown to the user.</summary>
public enum Rating { Safe, Caution, NotMovable, Moved }

/// <summary>One folder where an app keeps files.</summary>
public sealed class AppLocation
{
    public required LocationKind Kind { get; init; }
    public required string Path { get; init; }
    public required Confidence Confidence { get; init; }

    /// <summary>Where this location came from: "registry", "package", "rule:&lt;id&gt;" or "name match".</summary>
    public required string Source { get; init; }

    /// <summary>Where the folder really is when it has already been replaced by a link.</summary>
    public string? LinkTarget { get; init; }

    public bool IsLink => LinkTarget is not null;

    /// <summary>Size on disk in bytes, once measured.</summary>
    public long? SizeBytes { get; set; }

    /// <summary>Why this folder must not be moved even though it belongs to the app (for example, it also holds other apps).</summary>
    public string? BlockedReason { get; set; }
}

/// <summary>An installed application and the folders it uses.</summary>
public sealed class InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public required AppKind Kind { get; init; }
    public required AppScope Scope { get; init; }
    public DateOnly? InstallDate { get; init; }
    public string? InstallLocation { get; init; }
    public string? UninstallCommand { get; init; }

    /// <summary>Windows doesn't offer to uninstall it (Microsoft Edge, for example).</summary>
    public bool CannotBeRemoved { get; init; }

    public long? EstimatedSizeBytes { get; init; }
    public string? PackageFamilyName { get; init; }
    public string? RegistryKey { get; init; }

    /// <summary>
    /// Where the app's icon is: for desktop apps the registry DisplayIcon value ("path,index"),
    /// for Store apps the path of the package logo image.
    /// </summary>
    public string? IconSource { get; init; }

    public List<AppLocation> Locations { get; } = new();

    public Rating Rating { get; set; } = Rating.Caution;
    public string? RatingReason { get; set; }
    public string? RuleId { get; set; }

    /// <summary>Total measured size of all locations, or null until every location is measured.</summary>
    public long? TotalSizeBytes =>
        Locations.Count > 0 && Locations.All(l => l.SizeBytes.HasValue)
            ? Locations.Sum(l => l.SizeBytes!.Value)
            : null;
}
