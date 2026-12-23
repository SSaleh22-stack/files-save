using System.ComponentModel;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Uninstalling;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.Tests;

/// <summary>Uninstalling and what is left behind. No test here runs a real uninstaller or puts anything in the Recycle Bin.</summary>
public class UninstallTests : IDisposable
{
    private readonly EngineFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    // ---- the uninstaller's command line

    private static UninstallCommand? Parse(string line, params string[] files) =>
        UninstallCommand.Parse(line, f => files.Contains(f, StringComparer.OrdinalIgnoreCase));

    [Theory]
    [InlineData(@"""C:\Program Files\Git\unins000.exe""", @"C:\Program Files\Git\unins000.exe", "")]
    [InlineData(@"C:\Program Files\Huawei\OSD\uninst.exe", @"C:\Program Files\Huawei\OSD\uninst.exe", "")]
    [InlineData(@"C:\Users\me\Discord\Update.exe --uninstall", @"C:\Users\me\Discord\Update.exe", "--uninstall")]
    [InlineData(@"""C:\Edge\setup.exe"" --uninstall --name=""a b""", @"C:\Edge\setup.exe", @"--uninstall --name=""a b""")]
    [InlineData(@"C:\Old.exe files\App\remove.EXE /x", @"C:\Old.exe files\App\remove.EXE", "/x")]
    public void The_program_and_its_arguments_are_told_apart(string line, string program, string arguments)
    {
        Assert.Equal(new UninstallCommand(program, arguments, false), Parse(line, program));
        Assert.Null(Parse(line)); // Nothing there: missing, not guessed.
    }

    [Fact]
    public void A_path_without_quotes_never_starts_a_program_named_like_its_first_word()
    {
        Assert.Null(Parse(@"C:\Program Files\App\remove.exe", @"C:\Program.exe", @"C:\Program"));
    }

    [Theory]
    [InlineData("MsiExec.exe /I{109CFC56-C9D1-4063-848B-DF3808915511}")]
    [InlineData("msiexec /x {109CFC56-C9D1-4063-848B-DF3808915511} /qb")]
    [InlineData(@"""C:\Windows\System32\msiexec.exe"" /X{109CFC56-C9D1-4063-848B-DF3808915511}")]
    public void Windows_Installer_is_asked_to_remove_not_to_repair(string line)
    {
        var command = Parse(line)!;
        Assert.True(command.IsWindowsInstaller);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), command.Program);
        Assert.Equal("/X{109CFC56-C9D1-4063-848B-DF3808915511}", command.Arguments);
    }

    [Fact]
    public void A_bare_name_means_Windows_own_program_and_anything_else_is_refused()
    {
        var rundll = Path.Combine(Environment.SystemDirectory, "rundll32.exe");
        Assert.Equal(rundll, Parse("rundll32.exe dfshim.dll,ShArpMaintain x", rundll)!.Program);
        foreach (var line in new[] { "", "   ", @"""C:\a.exe", @"..\a.exe", @"C:\a.js", "http://x/a.exe" })
            Assert.Null(UninstallCommand.Parse(line, _ => true));
    }

    // ---- running it

    private sealed class Fake(Func<bool> exited, int? code = null) : AppUninstaller.IRunning
    {
        public bool HasExited => exited();
        public int? ExitCode => code;
        public void Dispose() { }
    }

    private const string Msi = "MsiExec.exe /X{109CFC56-C9D1-4063-848B-DF3808915511}";

    private static InstalledApp App(string name, string? install = null, string? publisher = null, string? uninstall = Msi, string? icon = null, bool fixedInPlace = false) => new()
    {
        Id = "win32:hkcu64:" + name, Name = name, Publisher = publisher, Kind = AppKind.Desktop, Scope = AppScope.User,
        InstallLocation = install, UninstallCommand = uninstall, IconSource = icon, CannotBeRemoved = fixedInPlace,
    };

    private static Task<UninstallResult> Run(InstalledApp app, Func<UninstallCommand, AppUninstaller.IRunning?> start, Func<bool> listed,
        List<UninstallStage>? stages = null, CancellationToken ct = default) =>
        AppUninstaller.RunAsync(app, start, _ => listed(), TimeSpan.FromMilliseconds(5), stages is null ? null : new Now(stages), ct);

    private sealed class Now(List<UninstallStage> stages) : IProgress<UninstallStage>
    {
        public void Report(UninstallStage value) => stages.Add(value);
    }

    [Fact]
    public async Task It_waits_for_an_uninstaller_that_goes_on_in_another_program()
    {
        int looks = 0;
        var stages = new List<UninstallStage>();
        var result = await Run(App("Tool"), _ => new Fake(() => true), () => ++looks < 8, stages);
        Assert.Equal(UninstallOutcome.Uninstalled, result.Outcome);
        Assert.Equal([UninstallStage.Running, UninstallStage.Closed, UninstallStage.Finishing], stages);
    }

    [Theory]
    [InlineData(1602, UninstallOutcome.Cancelled)]
    [InlineData(1603, UninstallOutcome.Failed)]
    [InlineData(1618, UninstallOutcome.Failed)]
    [InlineData(1605, UninstallOutcome.Uninstalled)]
    public async Task Windows_Installers_answer_is_understood(int code, UninstallOutcome expected) =>
        Assert.Equal(expected, (await Run(App("Tool"), _ => new Fake(() => true, code), () => true)).Outcome);

    [Fact]
    public async Task A_restart_that_is_needed_is_reported() =>
        Assert.Equal(new UninstallResult(UninstallOutcome.Uninstalled, null, true), await Run(App("Tool"), _ => new Fake(() => true, 3010), () => false));

    [Fact]
    public async Task Saying_no_or_stopping_the_wait_leaves_the_app_listed()
    {
        Assert.Equal(UninstallOutcome.Cancelled, (await Run(App("Tool"), _ => throw new Win32Exception(1223), () => true)).Outcome);
        Assert.Equal(UninstallOutcome.Failed, (await Run(App("Tool"), _ => throw new Win32Exception(5), () => true)).Outcome);
        using var stop = new CancellationTokenSource(50);
        Assert.Equal(UninstallOutcome.StillInstalled, (await Run(App("Tool"), _ => new Fake(() => false), () => true, ct: stop.Token)).Outcome);
    }

    [Fact]
    public async Task Nothing_is_started_when_there_is_no_uninstaller_or_Windows_does_not_offer_it()
    {
        foreach (var app in new[] { App("A", uninstall: null), App("B", uninstall: @"Q:\gone\uninstall.exe"), App("C", fixedInPlace: true) })
            Assert.Equal(UninstallOutcome.NoUninstaller, (await Run(app, _ => throw new InvalidOperationException("started"), () => true)).Outcome);
    }

    [Fact]
    public void An_app_that_cannot_be_looked_up_counts_as_still_installed()
    {
        Assert.False(Scanning.Win32AppScanner.IsListed(App("SpaceShift test " + Guid.NewGuid())));
        Assert.True(Scanning.Win32AppScanner.IsListed(new InstalledApp { Id = "demo", Name = "Demo", Kind = AppKind.Desktop, Scope = AppScope.User }));
    }

    // ---- what is left behind

    private string Dir(params string[] parts)
    {
        var path = _fx.Area.P(parts);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "file.dat"), "12345");
        return path;
    }

    private sealed class NoFolders : IKnownFolderApi
    {
        public string? GetPath(UserFolder folder) => @"Q:\Mine\" + folder;
        public void SetPath(UserFolder folder, string p) => throw new NotSupportedException();
        public string DefaultPath(UserFolder folder) => @"Q:\Mine\" + folder;
    }

    private AppTraceFinder Finder(InstalledApp app, InstalledApp[]? others = null, Func<string, bool>? service = null) => new(app, others ?? [], _fx.Journal,
        new TracePlaces([(_fx.Area.P("Roaming"), LocationKind.RoamingData), (_fx.Area.P("Local"), LocationKind.LocalData)],
            [_fx.Area.P("Programs")], _fx.Area.P("me"), [(_fx.Area.P("Start"), true)]),
        new NoFolders(), @"Q:\Tools\SpaceShift", service ?? (_ => false));

    private string[] Found(InstalledApp app, params InstalledApp[] others) =>
        Finder(app, others).Find().Traces.Select(t => Path.GetRelativePath(_fx.Area.Root, t.Path)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void Its_folders_are_found_by_its_name_its_install_folder_and_its_program()
    {
        var install = Dir("Programs", "VideoLAN", "VLC");
        Dir("Roaming", "vlc");
        Dir("Local", "VideoLAN", "VLC");
        Dir("Local", "vlc-updater");
        Dir("me", ".vlc");
        Dir("Roaming", "Something else");
        var app = App("VLC media player", install, "VideoLAN", icon: Path.Combine(install, "vlc.exe") + ",0");

        Assert.Equal([@"Local\VideoLAN\VLC", @"Local\vlc-updater", @"me\.vlc", @"Programs\VideoLAN\VLC", @"Roaming\vlc"], Found(app), StringComparer.OrdinalIgnoreCase);
        // Only what is surely the app's is selected from the start.
        Assert.Equal([install], Finder(app).Find().Traces.Where(t => t.IsSuggested).Select(t => t.Path));
    }

    [Fact]
    public void Nothing_another_installed_app_uses_is_shown()
    {
        var shared = Dir("Programs", "Suite");
        Dir("Roaming", "Suite One");
        Dir("Roaming", "Maker");
        Dir("Local", "Tool");
        var app = App("Suite One", shared, "Maker");
        Assert.Contains(@"Programs\Suite", Found(app));

        Assert.Equal([@"Roaming\Suite One"], Found(app, App("Suite Two", shared)));
        Assert.Equal([@"Roaming\Suite One"], Found(app, App("Inside", Path.Combine(shared, "inner"))));
        // The same name (another version, or for all users), and a name that is another app's maker.
        Assert.Empty(Found(App("Tool 1.2.3"), App("Tool 2.0.1")));
        Assert.Empty(Found(App("Maker Hub", publisher: "Maker"), App("Other", publisher: "Maker")));
        Assert.Equal([@"Local\Tool"], Found(App("Tool"), App("Tool Agent", publisher: "Tool")));
    }

    [Fact]
    public void An_app_that_lived_inside_a_removed_one_does_not_keep_its_folders()
    {
        var browser = Dir("Programs", "Browser One");
        var data = Dir("Local", "Browser One");
        var site = App("My site", Path.Combine(data, "site"), uninstall: $"\"{browser}\\one.exe\" --remove");
        Assert.Equal([@"Local\Browser One", @"Programs\Browser One"], Found(App("Browser One", browser), site));
        File.WriteAllText(Path.Combine(browser, "one.exe"), "x"); // The browser is still there, so the site works.
        Assert.Equal([@"Programs\Browser One"], Found(App("Browser One", browser), site));
    }

    [Theory]
    [InlineData("Microsoft", "Microsoft")]
    [InlineData("Docker Desktop", "Docker")]
    [InlineData("Git", "Git")]
    [InlineData(@"..\..\outside", null)]
    [InlineData("App", null)]
    public void Names_many_things_share_lead_nowhere(string name, string? publisher)
    {
        Dir("Roaming", "Microsoft");
        Dir("Roaming", "Desktop");
        Dir("Local", "App");
        Dir("outside");
        Dir("me", ".git");
        Assert.Empty(Found(App(name, publisher: publisher)));
    }

    [Fact]
    public void An_install_folder_that_is_not_the_apps_own_is_left_alone()
    {
        Assert.Empty(Found(App("Handy Unzipper", Dir("Tools"))));
        Assert.Empty(Found(App("Dev Tools", Dir("Tools"))));
        Assert.Empty(Found(App("Maker Reader", Dir("Programs", "Maker"), "Maker")));
        Assert.Empty(Found(App("Everything", _fx.Area.P("Programs"))));
        Assert.Empty(Found(App("Everything", _fx.Area.Root)));
        Assert.Empty(Found(App("Windows thing", Environment.GetFolderPath(Environment.SpecialFolder.Windows))));

        // Its own, but outside the usual places: shown, not selected. C:\xampp holds people's websites.
        var trace = Assert.Single(Finder(App("XAMPP", Dir("xampp"))).Find().Traces);
        Assert.True(trace.MayHoldOwnFiles);
        Assert.False(trace.IsSuggested);
    }

    [Fact]
    public void Links_and_folders_a_service_still_runs_from_are_left_alone()
    {
        var real = Dir("elsewhere");
        Directory.CreateDirectory(_fx.Area.P("Roaming"));
        Junction.Create(_fx.Area.P("Roaming", "Tool"), real);
        Assert.Empty(Found(App("Tool")));
        Assert.Empty(Finder(App("Runner", Dir("Programs", "Runner")), service: _ => true).Find().Traces);
    }

    [Fact]
    public void Only_shortcuts_that_led_to_the_app_and_lead_nowhere_now_are_found()
    {
        var install = Dir("Programs", "Tool");
        File.WriteAllText(Path.Combine(install, "still-here.exe"), "x");
        Directory.CreateDirectory(_fx.Area.P("Start", "Tool"));
        void Shortcut(string name, string target) => ShortcutTarget.Write(_fx.Area.P("Start", "Tool", name), target);
        Shortcut("Tool.lnk", Path.Combine(install, "tool.exe"));
        Shortcut("Works.lnk", Path.Combine(install, "still-here.exe"));
        Shortcut("Other.lnk", _fx.Area.P("Programs", "Other", "other.exe"));
        File.WriteAllText(_fx.Area.P("Start", "Tool", "broken.lnk"), "not a shortcut");
        Assert.Equal([@"Programs\Tool", @"Start\Tool\Tool.lnk"], Found(App("Tool", install)));

        // Installed into a folder many apps share: only a shortcut with the app's own name.
        ShortcutTarget.Write(_fx.Area.P("Start", "Neighbour.lnk"), _fx.Area.P("Programs", "neighbour.exe"));
        ShortcutTarget.Write(_fx.Area.P("Start", "Loose.lnk"), _fx.Area.P("Programs", "loose.exe"));
        Assert.Equal([@"Start\Loose.lnk"], Found(App("Loose", _fx.Area.P("Programs"))));
    }

    // ---- removing it

    private static Task<IReadOnlyList<RecycleResult>> Recycle(IReadOnlyList<string> paths)
    {
        foreach (var p in paths)
        {
            if (Directory.Exists(p)) Directory.Delete(p, true);
            else File.Delete(p);
        }
        return Task.FromResult<IReadOnlyList<RecycleResult>>(paths.Select(_ => new RecycleResult(RecycleOutcome.Recycled)).ToList());
    }

    private Operation Moved(string source, string target, string? tag = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        Junction.Create(source, target);
        var move = _fx.Journal.Create(OperationKind.Move, source, target, new MoveOptions(), tag: tag);
        _fx.Journal.Advance(move.Id, OperationState.Completed);
        return move;
    }

    [Fact]
    public async Task A_folder_SpaceShift_moved_goes_with_its_link_and_its_move_is_closed()
    {
        var link = _fx.Area.P("Programs", "Game");
        var target = Dir("other drive", "Game");
        var move = Moved(link, target);
        var finder = Finder(App("Game", link));
        var trace = Assert.Single(finder.Find().Traces);
        Assert.Equal((target, link, true), (trace.Path, trace.LinkPath, trace.IsSuggested));

        var result = Assert.Single(await TraceRemover.RemoveAsync([trace], finder, _fx.Journal, Recycle));
        Assert.Equal(TraceOutcome.Removed, result.Outcome);
        Assert.False(Directory.Exists(target) || Path.Exists(link));
        Assert.Equal(OperationState.Removed, _fx.Journal.Get(move.Id)!.State);
        Assert.Empty(HealthChecker.Check(_fx.Journal));
        Assert.Empty(_fx.Journal.Unfinished());
        var cleanup = _fx.Journal.List().First();
        Assert.Equal((OperationKind.Cleanup, "Game", target), (cleanup.Kind, cleanup.Tag, cleanup.Source));
    }

    [Fact]
    public void A_folder_moved_with_administrator_rights_is_reported_and_left_to_the_helper()
    {
        var link = _fx.Area.P("Programs", "Game");
        var move = Moved(link, Dir("other drive", "Game"), Elevation.ElevatedTag.For(7));
        var scan = Finder(App("Game", link)).Find();
        Assert.Empty(scan.Traces);
        Assert.Equal(move.Id, Assert.Single(scan.AdminMoves).Id);
    }

    [Fact]
    public async Task Everything_is_checked_again_right_before_it_goes()
    {
        var app = App("Tool");
        var kept = Dir("Roaming", "Tool");
        var gone = Dir("Local", "Tool");
        var traces = Finder(app).Find().Traces;
        Assert.Equal(2, traces.Count);
        Directory.Delete(gone, true);

        // The app was installed again meanwhile, under another entry.
        var results = await TraceRemover.RemoveAsync(traces, Finder(app, [App("Tool 3.0.1")]), _fx.Journal, _ => throw new InvalidOperationException("recycled"));
        Assert.Equal(TraceOutcome.NoLongerSafe, results.Single(r => r.Trace.Path == kept).Outcome);
        Assert.Equal(TraceOutcome.AlreadyGone, results.Single(r => r.Trace.Path == gone).Outcome);
        Assert.Empty(_fx.Journal.List());
    }

    [Fact]
    public async Task Several_things_are_never_deleted_for_good_when_the_recycle_bin_cannot_take_them()
    {
        var paths = new[] { Dir("one"), Dir("two"), _fx.Area.P("missing") };
        var results = await SafeRecycler.RecycleAsync(paths, _ => RecycleBinSpace.None);
        Assert.Equal([RecycleOutcome.NotRecyclable, RecycleOutcome.NotRecyclable], results.Take(2).Select(r => r.Outcome));
        Assert.NotEqual(RecycleOutcome.Recycled, results[2].Outcome);
        Assert.True(File.Exists(Path.Combine(paths[0], "file.dat")) && File.Exists(Path.Combine(paths[1], "file.dat")));
    }
}
