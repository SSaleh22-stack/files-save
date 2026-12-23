using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Rules;
using SpaceShift.Core.Scanning;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.Tests;

public class PathSafetyTests
{
    public static TheoryData<string> ProtectedPaths()
    {
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        return new TheoryData<string>
        {
            F(Environment.SpecialFolder.Windows),
            Path.Combine(F(Environment.SpecialFolder.Windows), "System32"),
            F(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(F(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
            F(Environment.SpecialFolder.UserProfile),
            Path.GetDirectoryName(F(Environment.SpecialFolder.UserProfile))!,
            F(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(F(Environment.SpecialFolder.LocalApplicationData), "Packages", "SomeApp_123"),
            F(Environment.SpecialFolder.MyDocuments),
            @"C:\",
            @"\\server\share\folder",
            @"D:\System Volume Information\x",
        };
    }

    [Theory]
    [MemberData(nameof(ProtectedPaths))]
    public void Protected_paths_are_refused(string path)
    {
        Assert.True(PathSafety.IsProtected(path, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void Ordinary_app_folders_are_allowed()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.False(PathSafety.IsProtected(Path.Combine(programFiles, "Contoso Widget Studio"), out _));
        Assert.False(PathSafety.IsProtected(Path.Combine(local, "Discord"), out _));
        Assert.False(PathSafety.IsProtected(@"D:\Games\Library", out _));
    }

    [Fact]
    public void IsSameOrUnder_does_not_match_a_sibling_with_the_same_prefix()
    {
        Assert.True(PathSafety.IsSameOrUnder(@"C:\Apps\Tool\bin", @"C:\Apps\Tool"));
        Assert.False(PathSafety.IsSameOrUnder(@"C:\Apps\Toolbox", @"C:\Apps\Tool"));
    }
}

public class SizerTests
{
    [Fact]
    public void Measure_counts_files_and_skips_links_inside_the_tree()
    {
        using var area = new TempArea();
        var root = area.P("tree");
        SampleTree.Create(root);
        var outside = area.P("big-outside");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "big.bin"), new byte[5_000_000]);
        Junction.Create(Path.Combine(root, "link"), outside);

        var size = FolderSizer.Measure(root);

        Assert.Equal(6, size.Files);
        Assert.InRange(size.Bytes, 300_000, 400_000);   // the 5 MB behind the link is not counted
    }
}

public class DataFolderFinderTests
{
    [Fact]
    public void Finds_a_publisher_and_product_folder_as_likely()
    {
        using var area = new TempArea();
        var roaming = area.P("Roaming");
        Directory.CreateDirectory(Path.Combine(roaming, "Contoso", "Widget Studio"));
        Directory.CreateDirectory(Path.Combine(roaming, "Contoso", "Other Product"));
        var finder = new DataFolderFinder(RulesDatabase.Empty, [(roaming, LocationKind.RoamingData)]);
        var app = new InstalledApp
        {
            Id = "test", Name = "Contoso Widget Studio 3.2.1 (x64)", Publisher = "Contoso, Inc.",
            Kind = AppKind.Desktop, Scope = AppScope.Machine,
        };

        finder.Populate(app);

        var location = Assert.Single(app.Locations);
        Assert.Equal(Confidence.Likely, location.Confidence);
        Assert.EndsWith(@"Contoso\Widget Studio", location.Path);
    }

    [Fact]
    public void A_rule_marks_its_folders_confirmed()
    {
        using var area = new TempArea();
        var data = area.P("FabrikamData");
        Directory.CreateDirectory(data);
        var json = "{ \"apps\": [ { \"id\": \"fabrikam\", \"match\": { \"name\": \"^Fabrikam\" }, \"rating\": \"safe\", " +
                   "\"locations\": [ { \"kind\": \"roamingData\", \"path\": \"" + data.Replace("\\", "\\\\") + "\" } ] } ] }";
        var finder = new DataFolderFinder(RulesDatabase.FromJson(json), []);
        var app = new InstalledApp { Id = "t", Name = "Fabrikam Notes", Kind = AppKind.Desktop, Scope = AppScope.User };

        finder.Populate(app);

        var location = Assert.Single(app.Locations);
        Assert.Equal(Confidence.Confirmed, location.Confidence);
        Assert.Equal("fabrikam", app.RuleId);
    }

    [Fact]
    public void A_name_match_does_not_replace_a_confirmed_folder_inside_it()
    {
        using var area = new TempArea();
        var local = area.P("Local");
        var data = Path.Combine(local, "Contoso", "Browser", "User Data");
        Directory.CreateDirectory(data);
        var json = "{ \"apps\": [ { \"id\": \"browser\", \"match\": { \"name\": \"^Contoso Browser$\" }, \"rating\": \"caution\", " +
                   "\"locations\": [ { \"kind\": \"localData\", \"path\": \"" + data.Replace("\\", "\\\\") + "\" } ] } ] }";
        var finder = new DataFolderFinder(RulesDatabase.FromJson(json), [(local, LocationKind.LocalData)]);
        var app = new InstalledApp { Id = "t", Name = "Contoso Browser", Publisher = "Contoso LLC", Kind = AppKind.Desktop, Scope = AppScope.Machine };

        finder.Populate(app);

        var location = Assert.Single(app.Locations);
        Assert.Equal(Confidence.Confirmed, location.Confidence);
        Assert.EndsWith(@"Contoso\Browser\User Data", location.Path);
    }

    [Theory]
    [InlineData("Contoso Widget Studio 3.2.1 (x64)", "Contoso Widget Studio")]
    [InlineData("Python 3.14.0 (64-bit)", "Python")]
    [InlineData("Adobe Photoshop 2026", "Adobe Photoshop 2026")]
    public void CleanName_drops_versions_and_architecture(string raw, string expected) =>
        Assert.Equal(expected, DataFolderFinder.CleanName(raw));

    [Fact]
    public void The_built_in_rules_load()
    {
        var rules = RulesDatabase.LoadBuiltIn();
        Assert.True(rules.Rules.Count >= 10);
        Assert.All(rules.Rules, r => Assert.False(string.IsNullOrWhiteSpace(r.Id)));
        Assert.Equal(rules.Rules.Count, rules.Rules.Select(r => r.Id).Distinct().Count());
    }
}

public class HealthTests
{
    [Fact]
    public async Task Health_reports_a_missing_target_and_a_replaced_link()
    {
        using var fx = new EngineFixture();
        var a = fx.Area.P("a");
        var b = fx.Area.P("b");
        SampleTree.Create(a);
        SampleTree.Create(b);
        var moveA = await fx.Engine().MoveAsync(a, fx.Area.P("moved-a"), EngineFixture.TestOptions);
        var moveB = await fx.Engine().MoveAsync(b, fx.Area.P("moved-b"), EngineFixture.TestOptions);

        Directory.Move(fx.Area.P("moved-a"), fx.Area.P("moved-a-gone"));   // drive unplugged
        Junction.Delete(b);
        Directory.CreateDirectory(b);                                     // an update reinstalled the app

        var items = HealthChecker.Check(fx.Journal).ToDictionary(i => i.Move.Id);

        Assert.Equal(LinkHealth.TargetMissing, items[moveA.OperationId].Status);
        Assert.Equal(LinkHealth.ReplacedByFolder, items[moveB.OperationId].Status);
    }
}

public class InventoryIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Scanning_this_PC_finds_installed_apps_with_locations()
    {
        var apps = new AppInventory().Scan();

        Assert.NotEmpty(apps);
        Assert.Contains(apps, a => a.Kind == AppKind.Desktop && a.Locations.Count > 0);
        Assert.All(apps, a => Assert.False(string.IsNullOrWhiteSpace(a.Name)));
    }
}
