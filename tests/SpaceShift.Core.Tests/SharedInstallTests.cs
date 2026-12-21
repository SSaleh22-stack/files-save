using SpaceShift.Core.Models;
using SpaceShift.Core.Planning;
using SpaceShift.Core.Rules;
using SpaceShift.Core.Scanning;

namespace SpaceShift.Core.Tests;

public class SharedInstallTests
{
    private static InstalledApp App(string name, string folder, long size)
    {
        var app = new InstalledApp
        {
            Id = name, Name = name, Kind = AppKind.Desktop, Scope = AppScope.Machine, InstallLocation = folder, Rating = Rating.Caution,
        };
        app.Locations.Add(new AppLocation { Kind = LocationKind.Program, Path = folder, Confidence = Confidence.Confirmed, Source = "test", SizeBytes = size });
        return app;
    }

    [Fact]
    public void Two_differently_named_apps_in_the_same_folder_block_each_other()
    {
        var a = App("Suite Notes - en-us", @"Q:\Programs\Suite", 100);
        var b = App("Suite Notes - ar-sa", @"Q:\Programs\Suite", 100);
        var alone = App("Lone Tool", @"Q:\Programs\Lone", 100);

        AppInventory.MarkSharedFolders([a, b, alone]);

        Assert.StartsWith("Also used by:", a.Locations[0].BlockedReason);
        Assert.Contains("ar-sa", a.Locations[0].BlockedReason);
        Assert.StartsWith("Also used by:", b.Locations[0].BlockedReason);
        Assert.Null(alone.Locations[0].BlockedReason);
    }

    [Fact]
    public void The_same_folder_is_never_recommended_twice()
    {
        var a = App("First", @"Q:\Programs\Same", 500);
        var b = App("Second", @"Q:\Programs\Same", 500);
        a.Rating = b.Rating = Rating.Safe;

        var picks = MovePlanner.Recommend([a, b], @"Q:\", max: 4);

        Assert.Single(picks);
    }

    [Fact]
    public void Office_click_to_run_products_are_not_movable()
    {
        var rules = RulesDatabase.LoadBuiltIn();
        foreach (var name in new[] { "Microsoft OneNote - en-us", "Microsoft 365 Apps for business - en-us", "Microsoft Visio - en-us" })
        {
            var rule = rules.FindFor(new InstalledApp { Id = name, Name = name, Kind = AppKind.Desktop, Scope = AppScope.Machine });
            Assert.NotNull(rule);
            Assert.Equal(Rating.NotMovable, RulesDatabase.ParseRating(rule!.Rating));
        }
    }
}
