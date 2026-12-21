using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Tests;

public class MoveEngineTests
{
    [Fact]
    public async Task Move_copies_links_and_removes_the_original()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("other-drive", "Apps", "app");
        var before = SampleTree.Create(source);

        var result = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.True(Junction.IsLink(source));
        Assert.Equal(PathSafety.Normalize(target), Junction.GetTarget(source), ignoreCase: true);
        Assert.Equal(before, SampleTree.Snapshot(source));   // read through the link
        Assert.Equal(before, SampleTree.Snapshot(target));   // the real data
        Assert.False(Directory.Exists(source + ".fsbak-" + result.OperationId));
        Assert.True(Directory.Exists(Path.Combine(target, "empty")));
        Assert.True(File.GetAttributes(Path.Combine(target, "locked.txt")).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(OperationState.Completed, fx.Journal.Get(result.OperationId)!.State);
    }

    [Fact]
    public async Task Move_with_hashes_and_kept_backup_keeps_the_original_aside()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);
        var options = EngineFixture.TestOptions with { Verify = VerifyMode.Hashes, KeepBackup = true };

        var result = await fx.Engine().MoveAsync(source, target, options);

        Assert.Equal(OperationState.Completed, result.State);
        var backup = source + ".fsbak-" + result.OperationId;
        Assert.Equal(before, SampleTree.Snapshot(backup));
        Assert.Equal(before, SampleTree.Snapshot(source));
    }

    [Fact]
    public async Task Move_is_rejected_when_the_target_is_not_empty_and_nothing_changes()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("busy");
        var before = SampleTree.Create(source);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "someone-elses.txt"), "x");

        var result = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);

        Assert.Equal(OperationState.Rejected, result.State);
        Assert.False(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.True(File.Exists(Path.Combine(target, "someone-elses.txt")));
    }

    [Fact]
    public async Task Move_is_rejected_on_the_same_drive_unless_allowed()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        SampleTree.Create(source);

        var result = await fx.Engine().MoveAsync(source, fx.Area.P("moved"), new MoveOptions());

        Assert.Equal(OperationState.Rejected, result.State);
        Assert.Contains(result.Preflight!.Failures, c => c.Name == "Different drive");
    }

    [Fact]
    public async Task Moving_an_already_moved_folder_is_rejected()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        SampleTree.Create(source);
        await fx.Engine().MoveAsync(source, fx.Area.P("moved"), EngineFixture.TestOptions);

        var again = await fx.Engine().MoveAsync(source, fx.Area.P("moved-again"), EngineFixture.TestOptions);

        Assert.Equal(OperationState.Rejected, again.State);
        Assert.Contains(again.Preflight!.Failures, c => c.Name == "Not already moved");
    }

    [Theory]
    [InlineData("after-copy")]
    [InlineData("after-verify")]
    [InlineData("after-rename")]
    [InlineData("after-link")]
    [InlineData("after-test")]
    public async Task A_failure_at_any_step_rolls_back_to_the_untouched_original(string point)
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);

        var result = await fx.Engine(new FailAt(point)).MoveAsync(source, target, EngineFixture.TestOptions);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.False(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(target));
        Assert.False(Directory.Exists(source + ".fsbak-" + result.OperationId));
    }

    [Fact]
    public async Task Cancelling_during_the_copy_rolls_back()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions, ct: cts.Token);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Bring_back_restores_a_real_folder_with_changes_made_after_the_move()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        SampleTree.Create(source);
        var move = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);
        // The app keeps working through the link and writes new data.
        File.WriteAllText(Path.Combine(source, "written-after-move.txt"), "new data");
        var expected = SampleTree.Snapshot(target);

        var back = await fx.Engine().BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.Completed, back.State);
        Assert.False(Junction.IsLink(source));
        Assert.Equal(expected, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(target));
        Assert.Equal(OperationState.BroughtBack, fx.Journal.Get(move.OperationId)!.State);
    }

    [Fact]
    public async Task Bring_back_removes_the_empty_folders_the_move_created()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var drive = fx.Area.P("drive");
        Directory.CreateDirectory(drive);
        SampleTree.Create(source);
        var move = await fx.Engine().MoveAsync(source, Path.Combine(drive, "Apps", "Demo App", "app"), EngineFixture.TestOptions);

        var back = await fx.Engine().BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.Completed, back.State);
        Assert.True(Directory.Exists(drive));                          // not created by the move: kept
        Assert.False(Directory.Exists(Path.Combine(drive, "Apps")));  // created by the move and now empty: removed
    }

    [Theory]
    [InlineData("bringback-after-copy")]
    [InlineData("bringback-after-verify")]
    [InlineData("bringback-after-unlink")]
    [InlineData("bringback-after-swap")]
    public async Task A_failed_bring_back_leaves_the_move_working(string point)
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);
        var move = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);

        var back = await fx.Engine(new FailAt(point)).BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.RolledBack, back.State);
        Assert.True(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.Equal(before, SampleTree.Snapshot(target));
        Assert.Equal(OperationState.Completed, fx.Journal.Get(move.OperationId)!.State);
    }
}
