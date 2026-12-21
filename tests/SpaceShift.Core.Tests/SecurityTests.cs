using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Tests;

/// <summary>Runs an action (an attacker's move) at a named point, then fails the operation there.</summary>
public sealed class ActAndFailAt(string point, Action action) : IFaultInjector
{
    public void Hit(string p)
    {
        if (p != point) return;
        action();
        throw new IOException("Injected failure at " + p);
    }
}

public class SecurityTests : IDisposable
{
    private readonly EngineFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [Fact]
    public async Task A_target_folder_swapped_for_a_link_to_the_original_never_gets_the_original_deleted()
    {
        var programs = _fx.Area.P("Programs");
        var src = Path.Combine(programs, "Tool");
        var before = SampleTree.Create(src);
        var apps = _fx.Area.P("D", "Apps");
        var dst = Path.Combine(apps, "Tool");
        Directory.CreateDirectory(apps);

        // After the copy, an attacker swaps D\Apps for a link to the folder that holds the original,
        // so "D\Apps\Tool" now leads to the original. Rolling back must not delete it.
        var attack = new ActAndFailAt("after-copy", () =>
        {
            Directory.Move(apps, apps + "-old");
            Junction.Create(apps, programs);
        });
        var result = await _fx.Engine(attack).MoveAsync(src, dst, EngineFixture.TestOptions);

        Assert.NotEqual(OperationState.Completed, result.State);
        Assert.Equal(before, SampleTree.Snapshot(src));
        Junction.Delete(apps);
    }

    [Fact]
    public void A_copy_keeps_the_originals_effective_permissions_whatever_the_target_drive_allows()
    {
        var src = _fx.Area.P("Locked", "App");
        SampleTree.Create(src);
        var dst = _fx.Area.P("Open", "App");
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);

        TreeOps.Copy(src, dst, preservePermissions: true, null, CancellationToken.None);

        var target = new DirectoryInfo(dst).GetAccessControl(AccessControlSections.Access);
        Assert.True(target.AreAccessRulesProtected);
        static HashSet<string> Rules(DirectorySecurity s) => s.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Select(r => $"{r.IdentityReference}|{r.AccessControlType}|{(int)r.FileSystemRights}").ToHashSet();
        var source = new DirectoryInfo(src).GetAccessControl(AccessControlSections.Access);
        Assert.True(Rules(source).SetEquals(Rules(target)));
    }

    [Fact]
    public void Preflight_refuses_a_target_reached_through_a_link()
    {
        var src = _fx.Area.P("App");
        SampleTree.Create(src);
        var real = _fx.Area.P("Real");
        Directory.CreateDirectory(real);
        var link = _fx.Area.P("Link");
        Junction.Create(link, real);

        var result = PreflightChecker.Check(src, Path.Combine(link, "App"), EngineFixture.TestOptions);

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, c => c.Name == "No links on the way");
        Junction.Delete(link);
    }

    [Fact]
    public void A_pinned_folder_must_be_reached_without_links()
    {
        var real = _fx.Area.P("Real", "Inside");
        Directory.CreateDirectory(real);
        var link = _fx.Area.P("Link");
        Junction.Create(link, _fx.Area.P("Real"));

        using (PinnedDirectory.Open(real)) { }
        Assert.Throws<IOException>(() => PinnedDirectory.Open(Path.Combine(link, "Inside")));
        Assert.Throws<IOException>(() => PinnedDirectory.Open(link));
        Junction.Delete(link);
    }

    [Fact]
    public void A_pinned_folder_cannot_be_renamed_while_held()
    {
        var folder = _fx.Area.P("Held");
        Directory.CreateDirectory(folder);
        using (PinnedDirectory.Open(folder))
        {
            Assert.ThrowsAny<IOException>(() => Directory.Move(folder, folder + "-moved"));
        }
        Directory.Move(folder, folder + "-moved");
    }

    [Fact]
    public void Deleting_never_follows_a_link_in_the_path()
    {
        var victim = _fx.Area.P("Victim");
        var before = SampleTree.Create(Path.Combine(victim, "Data"));
        var link = _fx.Area.P("Link");
        Junction.Create(link, victim);

        Assert.Throws<IOException>(() => TreeOps.DeleteTree(Path.Combine(link, "Data")));
        Assert.Equal(before, SampleTree.Snapshot(Path.Combine(victim, "Data")));
        Junction.Delete(link);
    }

    [Fact]
    public void Admin_only_check_tells_program_files_from_a_user_folder()
    {
        Assert.True(ProtectedContainer.IsAdminOnly(new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), out _));
        Assert.False(ProtectedContainer.IsAdminOnly(new DirectoryInfo(_fx.Area.Root), out var why));
        Assert.NotEmpty(why);
    }

    [Fact]
    public void A_tree_is_admin_only_only_when_every_folder_in_it_is()
    {
        var windowsNt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows NT");
        if (Directory.Exists(windowsNt)) Assert.Null(ProtectedContainer.FirstChangeableByOthers(windowsNt));

        var mine = _fx.Area.P("Mine", "Sub");
        Directory.CreateDirectory(mine);
        Assert.NotNull(ProtectedContainer.FirstChangeableByOthers(_fx.Area.P("Mine")));
    }

    [Fact]
    public void Program_folders_are_planned_into_the_protected_container()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.True(ProtectedContainer.IsSystemLocation(Path.Combine(pf, "Some App")));
        Assert.False(ProtectedContainer.IsSystemLocation(_fx.Area.Root));
        var app = new Models.InstalledApp { Id = "x", Name = "Some App", Kind = Models.AppKind.Desktop, Scope = Models.AppScope.Machine };
        var location = new Models.AppLocation
        {
            Kind = Models.LocationKind.Program, Path = Path.Combine(pf, "Some App"), Confidence = Models.Confidence.Confirmed, Source = "t",
        };
        var target = Planning.MovePlanner.TargetFor(app, location, @"Q:\");
        Assert.StartsWith(@"Q:\Program Files (Moved)\", target);
    }

    [Fact]
    public async Task The_installed_helper_only_takes_program_folders_into_its_container()
    {
        var src = _fx.Area.P("Tool");
        SampleTree.Create(src);
        await using var pair = await HelperPair.StartAsync(_fx.Area.P("h", "journal.db"), HelperPolicy.Installed);

        var ex = await Assert.ThrowsAsync<HelperException>(() =>
            pair.Connection.MoveAsync(src, _fx.Area.P("D", "Tool"), new MoveOptions(), 1, null, CancellationToken.None));
        Assert.Contains("Program Files", ex.Message);
    }

    [Fact]
    public async Task The_helper_refuses_targets_outside_its_container_and_existing_targets()
    {
        var src = _fx.Area.P("Tool");
        SampleTree.Create(src);
        var container = _fx.Area.P("Container");
        await using var pair = await HelperPair.StartAsync(_fx.Area.P("h", "journal.db"), HelperPair.TestPolicy(container));

        await Assert.ThrowsAsync<HelperException>(() =>
            pair.Connection.MoveAsync(src, _fx.Area.P("Elsewhere", "Tool"), EngineFixture.TestOptions, 1, null, CancellationToken.None));

        var existing = Path.Combine(container, "Tool");
        Directory.CreateDirectory(existing);
        await Assert.ThrowsAsync<HelperException>(() =>
            pair.Connection.MoveAsync(src, existing, EngineFixture.TestOptions, 2, null, CancellationToken.None));
        Assert.Empty(pair.HelperJournal.List());
    }

    [Fact]
    public async Task An_overlong_message_is_refused()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 5000) + "\nshort\n"));
        var reader = new BoundedLineReader(stream, maxBytes: 1000);
        await Assert.ThrowsAsync<HelperException>(() => reader.ReadLineAsync(CancellationToken.None));

        using var ok = new MemoryStream(Encoding.UTF8.GetBytes("one\ntwo"));
        var lines = new BoundedLineReader(ok, maxBytes: 1000);
        Assert.Equal("one", await lines.ReadLineAsync(CancellationToken.None));
        Assert.Equal("two", await lines.ReadLineAsync(CancellationToken.None));
        Assert.Null(await lines.ReadLineAsync(CancellationToken.None));
    }
}
