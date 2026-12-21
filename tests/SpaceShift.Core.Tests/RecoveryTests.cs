using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Tests;

/// <summary>Simulates the process dying at each step (power cut), then runs recovery as the next start would.</summary>
public class RecoveryTests
{
    [Theory]
    [InlineData("after-copy")]
    [InlineData("after-verify")]
    [InlineData("after-rename")]
    [InlineData("after-link")]
    public async Task A_crash_before_the_link_is_tested_recovers_to_the_original(string point)
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);

        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            fx.Engine(new FailAt(point, crash: true)).MoveAsync(source, target, EngineFixture.TestOptions));

        var items = fx.Engine().Recover();

        var item = Assert.Single(items);
        Assert.Equal(OperationState.RolledBack, item.To);
        Assert.False(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(target));
        Assert.Empty(fx.Journal.Unfinished());
    }

    [Fact]
    public async Task A_crash_after_the_link_is_tested_finishes_the_move()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);

        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            fx.Engine(new FailAt("after-test", crash: true)).MoveAsync(source, target, EngineFixture.TestOptions));

        var item = Assert.Single(fx.Engine().Recover());

        Assert.Equal(OperationState.Completed, item.To);
        Assert.True(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(source + ".fsbak-" + item.OperationId));
    }

    [Fact]
    public async Task A_crash_after_the_test_with_the_target_drive_missing_changes_nothing()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        SampleTree.Create(source);
        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            fx.Engine(new FailAt("after-test", crash: true)).MoveAsync(source, target, EngineFixture.TestOptions));
        // Simulate the target drive being gone: rename the target away.
        Directory.Move(target, target + "-unplugged");

        var item = Assert.Single(fx.Engine().Recover());

        Assert.Equal(OperationState.NeedsAttention, item.To);
        Assert.True(Junction.IsLink(source));                      // left as it was
        Assert.True(Directory.Exists(source + ".fsbak-" + item.OperationId)); // backup not deleted
    }

    [Theory]
    [InlineData("bringback-after-copy")]
    [InlineData("bringback-after-verify")]
    [InlineData("bringback-after-unlink")]
    public async Task A_crash_while_bringing_back_recovers_to_the_working_move(string point)
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);
        var move = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);

        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            fx.Engine(new FailAt(point, crash: true)).BringBackAsync(move.OperationId));
        var item = Assert.Single(fx.Engine().Recover());

        Assert.Equal(OperationState.RolledBack, item.To);
        Assert.True(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.Equal(OperationState.Completed, fx.Journal.Get(move.OperationId)!.State);
    }

    [Fact]
    public async Task A_crash_after_the_folder_is_back_finishes_bringing_it_back()
    {
        using var fx = new EngineFixture();
        var source = fx.Area.P("app");
        var target = fx.Area.P("moved");
        var before = SampleTree.Create(source);
        var move = await fx.Engine().MoveAsync(source, target, EngineFixture.TestOptions);

        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            fx.Engine(new FailAt("bringback-after-swap", crash: true)).BringBackAsync(move.OperationId));
        var item = Assert.Single(fx.Engine().Recover());

        Assert.Equal(OperationState.Completed, item.To);
        Assert.False(Junction.IsLink(source));
        Assert.Equal(before, SampleTree.Snapshot(source));
        Assert.False(Directory.Exists(target));
        Assert.Equal(OperationState.BroughtBack, fx.Journal.Get(move.OperationId)!.State);
    }

    [Fact]
    public void Recovery_with_nothing_interrupted_does_nothing()
    {
        using var fx = new EngineFixture();
        Assert.Empty(fx.Engine().Recover());
    }
}
