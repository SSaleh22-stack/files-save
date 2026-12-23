using System.Text.RegularExpressions;
using System.Xml.Linq;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Planning;
using SpaceShift.Core.Scanning;

namespace SpaceShift.Core.Tests;

public class MovePlannerTests
{
    private static InstalledApp App(string name, Rating rating, params AppLocation[] locations)
    {
        var app = new InstalledApp { Id = name, Name = name, Kind = AppKind.Desktop, Scope = AppScope.User, Rating = rating };
        app.Locations.AddRange(locations);
        return app;
    }

    private static AppLocation Loc(string path, long size, Confidence confidence = Confidence.Confirmed, LocationKind kind = LocationKind.Program) =>
        new() { Kind = kind, Path = path, Confidence = confidence, Source = "test", SizeBytes = size };

    [Fact]
    public void Recommends_safe_apps_on_the_system_drive_largest_first()
    {
        var apps = new[]
        {
            App("Small", Rating.Safe, Loc(@"C:\Apps\Small", 100)),
            App("Big", Rating.Safe, Loc(@"C:\Apps\Big", 5_000), Loc(@"C:\Data\Big", 1_000, kind: LocationKind.LocalData)),
            App("Risky", Rating.Caution, Loc(@"C:\Apps\Risky", 9_000)),
            App("Elsewhere", Rating.Safe, Loc(@"D:\Apps\Elsewhere", 9_000)),
            App("Guess", Rating.Safe, Loc(@"C:\Apps\Guess", 9_000, Confidence.Likely)),
        };

        var recs = MovePlanner.Recommend(apps, @"C:\");

        Assert.Equal(["Big", "Small"], recs.Select(r => r.App.Name));
        Assert.Equal(6_000, recs[0].Bytes);
    }

    [Fact]
    public void Blocked_and_linked_folders_are_never_movable()
    {
        var blocked = Loc(@"C:\Shared", 10);
        blocked.BlockedReason = "Also holds other apps";
        var linked = new AppLocation { Kind = LocationKind.Program, Path = @"C:\Moved", Confidence = Confidence.Confirmed, Source = "t", LinkTarget = @"D:\Moved" };
        var app = App("X", Rating.Safe, blocked, linked, Loc(@"C:\Ok", 10));

        var movable = MovePlanner.MovableLocations(app);

        Assert.Equal([@"C:\Ok"], movable.Select(l => l.Path));
    }

    [Fact]
    public void Target_drives_exclude_the_source_drive_and_non_ntfs_or_removable()
    {
        VolumeDetails V(string root, DriveType type, string format, long free) =>
            new(root, null, type, true, format, null, free, free * 2);
        var volumes = new[]
        {
            V(@"C:\", DriveType.Fixed, "NTFS", 50), V(@"D:\", DriveType.Fixed, "NTFS", 500),
            V(@"E:\", DriveType.Removable, "NTFS", 900), V(@"F:\", DriveType.Fixed, "exFAT", 900),
            V(@"G:\", DriveType.Fixed, "NTFS", 700),
        };

        var drives = MovePlanner.EligibleTargetDrives(@"C:\Apps\X", volumes);

        Assert.Equal([@"G:\", @"D:\"], drives.Select(d => d.Root));
        Assert.Equal(@"G:\", MovePlanner.DefaultTargetDrive(@"C:\Apps\X", volumes)!.Root);
    }

    [Fact]
    public void TargetFor_names_folders_by_app_and_avoids_taken_places()
    {
        using var area = new TempArea();
        var app = App("Contoso Studio", Rating.Safe);
        var program = Loc(@"C:\Program Files\Contoso Studio", 1);
        var data = Loc(@"C:\Users\x\AppData\Local\Contoso\Cache", 1, kind: LocationKind.Cache);
        var drive = area.Root;

        // Program Files folders go into the protected container; other folders into Apps.
        Assert.Equal(Path.Combine(drive, "Program Files (Moved)", "Contoso Studio"), MovePlanner.TargetFor(app, program, drive));
        Assert.Equal(Path.Combine(drive, "Apps", "Contoso Studio"), MovePlanner.TargetFor(app, Loc(@"C:\Tools\ContosoStudio", 1), drive));
        Assert.Equal(Path.Combine(drive, "Apps", "Contoso Studio", "Cache"), MovePlanner.TargetFor(app, data, drive));

        var taken = Path.Combine(drive, "Apps", "Contoso Studio");
        Directory.CreateDirectory(taken);
        File.WriteAllText(Path.Combine(taken, "x.txt"), "someone else");
        Assert.Equal(taken + " (2)", MovePlanner.TargetFor(app, Loc(@"C:\Tools\ContosoStudio", 1), drive));
    }

    [Fact]
    public void SanitizeFolderName_removes_characters_windows_does_not_allow() =>
        Assert.Equal("A_B_ C", MovePlanner.SanitizeFolderName("A:B? C."));
}

public class SharedFolderTests
{
    [Fact]
    public void An_app_installed_straight_into_a_shared_folder_cannot_move_that_folder()
    {
        // Real case: Android Studio installed into D:\Program files, which also holds iTunes.
        var studio = new InstalledApp
        {
            Id = "studio", Name = "Android Studio", Kind = AppKind.Desktop, Scope = AppScope.Machine,
            InstallLocation = @"D:\Program files",
        };
        studio.Locations.Add(new AppLocation { Kind = LocationKind.Program, Path = @"D:\Program files", Confidence = Confidence.Confirmed, Source = "registry" });
        studio.Locations.Add(new AppLocation { Kind = LocationKind.Cache, Path = @"C:\Users\x\AppData\Local\Google\AndroidStudio", Confidence = Confidence.Confirmed, Source = "rule" });
        var itunes = new InstalledApp
        {
            Id = "itunes", Name = "iTunes", Kind = AppKind.Desktop, Scope = AppScope.Machine,
            InstallLocation = @"D:\Program files\iTunes",
        };
        itunes.Locations.Add(new AppLocation { Kind = LocationKind.Program, Path = @"D:\Program files\iTunes", Confidence = Confidence.Confirmed, Source = "registry" });

        AppInventory.MarkSharedFolders([studio, itunes]);

        Assert.NotNull(studio.Locations[0].BlockedReason);
        Assert.Null(studio.Locations[1].BlockedReason);
        Assert.Null(itunes.Locations[0].BlockedReason);
        studio.Rating = Rating.Caution;
        Assert.Equal([@"C:\Users\x\AppData\Local\Google\AndroidStudio"], MovePlanner.MovableLocations(studio).Select(l => l.Path));
    }

    [Theory]
    [InlineData(@"D:\Program files")]
    [InlineData(@"E:\Program Files (x86)")]
    [InlineData(@"D:\ProgramData")]
    [InlineData(@"D:\Users")]
    public void Shared_top_level_folders_on_any_drive_are_protected(string path) =>
        Assert.True(PathSafety.IsProtected(path, out _));

    [Fact]
    public void App_folders_inside_them_are_still_allowed() =>
        Assert.False(PathSafety.IsProtected(@"D:\Program Files\Contoso", out _));
}

/// <summary>Every text key the app uses must exist in both the English and the Arabic resource files.</summary>
public class LocalizationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SpaceShift.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }

    private static HashSet<string> Keys(string resx) =>
        XDocument.Load(resx).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet();

    [Fact]
    public void English_and_Arabic_have_the_same_keys_and_no_empty_values()
    {
        var dir = Path.Combine(RepoRoot(), "src", "SpaceShift.App", "Strings");
        var en = Keys(Path.Combine(dir, "Strings.resx"));
        var ar = Keys(Path.Combine(dir, "Strings.ar.resx"));
        Assert.Empty(en.Except(ar));
        Assert.Empty(ar.Except(en));
        var arValues = XDocument.Load(Path.Combine(dir, "Strings.ar.resx")).Root!.Elements("data")
            .Where(e => string.IsNullOrWhiteSpace((string?)e.Element("value"))).Select(e => (string)e.Attribute("name")!);
        Assert.Empty(arValues);
    }

    [Fact]
    public void Every_key_used_in_xaml_and_code_exists()
    {
        var app = Path.Combine(RepoRoot(), "src", "SpaceShift.App");
        var keys = Keys(Path.Combine(app, "Strings", "Strings.resx"));
        var used = new HashSet<string>();
        var patterns = new[]
        {
            new Regex(@"\{l:Loc Key=([A-Za-z0-9_]+)\}"),
            new Regex(@"L10n\.[TF]\(\s*""([A-Za-z0-9_]+)"""),
            new Regex(@"\(""(Rating_|Kind_|State_|Unit_)[A-Za-z0-9_]*"""),
        };
        foreach (var file in Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".xaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                                                          && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            foreach (var p in patterns.Take(2))
                foreach (Match m in p.Matches(text))
                    if (!m.Groups[1].Value.EndsWith('_')) used.Add(m.Groups[1].Value); // "Kind_" + kind is checked below
        }
        // Keys built from enums at runtime.
        foreach (var kind in Enum.GetNames<LocationKind>()) used.Add("Kind_" + kind);
        foreach (var state in Enum.GetNames<Journal.OperationState>()) used.Add("State_" + state);
        foreach (var folder in Enum.GetNames<UserFolders.UserFolder>()) used.Add("Folder_" + folder);
        foreach (var c in Enum.GetNames<ExternalDrives.DriveConnection>()) used.Add("Ext_Connection_" + c);
        foreach (var f in Enum.GetNames<ExternalDrives.DriveFormat>()) used.Add("Ext_Format_" + f);
        foreach (var o in Enum.GetNames<ExternalDrives.DriveResetOutcome>()) used.Add("Ext_Reset_" + o);
        foreach (var b in Enum.GetNames<ExternalDrives.ResetBlock>().Where(b => b != "None")) used.Add("Ext_Blocked_" + b);
        foreach (var b in Enum.GetNames<DiskMap.DeleteBlock>().Where(b => b != "None")) used.Add("Map_Block_" + b);
        foreach (var o in Enum.GetNames<Uninstalling.UninstallOutcome>().Where(o => o != "Uninstalled")) used.Add("Un_" + o + "Detail");
        foreach (var o in Enum.GetNames<Uninstalling.TraceOutcome>().Where(o => o is not ("Removed" or "AlreadyGone"))) used.Add("Un_Left_" + o);
        foreach (var k in Enum.GetNames<ExternalDrives.SuspicionKind>())
        {
            used.Add("Ext_Suspicion_" + k);
            used.Add("Ext_Suspicion_" + k + "_Detail");
        }
        var helpCount = XDocument.Load(Path.Combine(app, "Strings", "Strings.resx")).Root!.Elements("data")
            .Where(e => (string?)e.Attribute("name") == "Help_Count").Select(e => int.Parse((string)e.Element("value")!)).Single();
        for (int i = 1; i <= helpCount; i++)
        {
            used.Add($"Help_{i}_Title");
            used.Add($"Help_{i}_Body");
        }
        foreach (var cache in Cleanup.Cleaner.BuiltInCaches())
        {
            used.Add("CacheName_" + cache.Id.Replace('-', '_'));
            used.Add("Cache_" + cache.Id.Replace('-', '_'));
        }

        Assert.NotEmpty(used);
        Assert.Empty(used.Where(k => !keys.Contains(k)).OrderBy(k => k));
    }
}
