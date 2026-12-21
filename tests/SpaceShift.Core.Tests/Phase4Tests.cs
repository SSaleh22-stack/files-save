using System.IO.Pipes;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Microsoft.Data.Sqlite;

namespace SpaceShift.Core.Tests;

/// <summary>The app and the helper talking over a real named pipe, both inside the test process.</summary>
public sealed class HelperPair : IAsyncDisposable
{
    public const string Token = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    private readonly NamedPipeClientStream _client;
    private readonly Task _host;

    public HelperConnection Connection { get; }
    public OperationJournal HelperJournal { get; }

    private HelperPair(NamedPipeClientStream client, Task host, HelperConnection connection, OperationJournal helperJournal)
    {
        _client = client;
        _host = host;
        Connection = connection;
        HelperJournal = helperJournal;
    }

    /// <summary>Lets the helper work in temporary folders: any source, targets inside <paramref name="container"/>.</summary>
    public static HelperPolicy TestPolicy(string container) => new()
    {
        IsAllowedSource = _ => true, ContainerFor = _ => container, SecureContainer = false, AllowSameVolume = true,
        RequireAdminOnlySource = false,
    };

    public static async Task<HelperPair> StartAsync(string helperJournalPath, HelperPolicy policy, IFaultInjector? faults = null, string token = Token)
    {
        var name = "SpaceShift-" + Guid.NewGuid().ToString("N");
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var waiting = server.WaitForConnectionAsync();
        await client.ConnectAsync(5000);
        await waiting;
        var journal = new OperationJournal(helperJournalPath);
        var host = Task.Run(() => new HelperHost(client, journal, Token, policy, faults).RunAsync());
        var connection = await HelperConnection.OpenAsync(server, token, CancellationToken.None);
        return new HelperPair(client, host, connection, journal);
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        await _host.WaitAsync(TimeSpan.FromSeconds(10));
        await _client.DisposeAsync();
        HelperJournal.Dispose();
    }
}

public class ElevatedHelperTests : IDisposable
{
    private readonly EngineFixture _fx = new();
    private readonly string _helperJournal;

    private readonly HelperPolicy _policy;

    public ElevatedHelperTests()
    {
        _helperJournal = _fx.Area.P("helper-data", "journal.db");
        _policy = HelperPair.TestPolicy(_fx.Area.P("D"));
    }

    public void Dispose() => _fx.Dispose();

    [Fact]
    public async Task A_move_runs_in_the_helper_and_History_gets_a_copy()
    {
        var src = _fx.Area.P("Program Files", "Tool");
        var before = SampleTree.Create(src);
        var dst = _fx.Area.P("D", "Apps", "Tool");

        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        var ops = new ElevatedOperations(_fx.Journal, pair.Connection);
        var progress = new List<MoveProgress>();
        var result = await ops.MoveAsync(src, dst, EngineFixture.TestOptions, new InlineProgress<MoveProgress>(progress.Add));

        Assert.Equal(OperationState.Completed, result.State);
        Assert.True(Junction.IsLink(src));
        Assert.Equal(before, SampleTree.Snapshot(dst));
        Assert.NotEmpty(progress);

        var local = _fx.Journal.Get(result.OperationId)!;
        var helperId = ElevatedTag.HelperId(local.Tag);
        Assert.NotNull(helperId);
        var remote = pair.HelperJournal.Get(helperId!.Value)!;
        Assert.Equal(ElevatedTag.Mirror(local.Id), remote.Tag);
        Assert.Equal(OperationState.Completed, local.State);
        Assert.Equal(pair.HelperJournal.Steps(remote.Id).Count, _fx.Journal.Steps(local.Id).Count);
    }

    [Fact]
    public async Task Bring_back_through_the_helper_restores_the_folder()
    {
        var src = _fx.Area.P("Program Files", "Tool");
        var before = SampleTree.Create(src);
        var dst = _fx.Area.P("D", "Apps", "Tool");

        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        var ops = new ElevatedOperations(_fx.Journal, pair.Connection);
        var move = await ops.MoveAsync(src, dst, EngineFixture.TestOptions);
        var back = await ops.BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.Completed, back.State);
        Assert.False(Junction.IsLink(src));
        Assert.Equal(before, SampleTree.Snapshot(src));
        Assert.False(Directory.Exists(dst));
        Assert.Equal(OperationState.BroughtBack, _fx.Journal.Get(move.OperationId)!.State);
    }

    [Fact]
    public async Task Editing_the_apps_journal_cannot_steer_the_helper()
    {
        var src = _fx.Area.P("Program Files", "Tool");
        var before = SampleTree.Create(src);
        var dst = _fx.Area.P("D", "Apps", "Tool");
        var victim = _fx.Area.P("Victim");
        SampleTree.Create(victim);

        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        var ops = new ElevatedOperations(_fx.Journal, pair.Connection);
        var move = await ops.MoveAsync(src, dst, EngineFixture.TestOptions);

        // Something running as the user rewrites the app's copy to point at another folder.
        using (var db = new SqliteConnection($"Data Source={_fx.Journal.DatabasePath};Pooling=false"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE operations SET source = $v, target = $v WHERE id = $id;";
            cmd.Parameters.AddWithValue("$v", victim);
            cmd.Parameters.AddWithValue("$id", move.OperationId);
            cmd.ExecuteNonQuery();
        }

        var back = await ops.BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.Completed, back.State);
        Assert.Equal(before, SampleTree.Snapshot(src));
        Assert.True(Directory.Exists(victim));
        Assert.NotEmpty(SampleTree.Snapshot(victim));
    }

    [Fact]
    public async Task The_helper_refuses_protected_folders()
    {
        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var ex = await Assert.ThrowsAsync<HelperException>(() =>
            pair.Connection.MoveAsync(Path.Combine(windows, "System32"), _fx.Area.P("D", "x"), new MoveOptions(), 1, null, CancellationToken.None));
        Assert.Contains("Windows", ex.Message);
        Assert.Empty(pair.HelperJournal.List());
    }

    [Fact]
    public async Task A_crash_in_the_helper_is_recovered_next_time_and_History_updated()
    {
        var src = _fx.Area.P("Program Files", "Tool");
        var before = SampleTree.Create(src);
        var dst = _fx.Area.P("D", "Apps", "Tool");

        long localId;
        await using (var crashing = await HelperPair.StartAsync(_helperJournal, _policy, new FailAt("after-rename", crash: true)))
        {
            var ops = new ElevatedOperations(_fx.Journal, crashing.Connection);
            await Assert.ThrowsAsync<HelperException>(() => ops.MoveAsync(src, dst, EngineFixture.TestOptions));
            localId = _fx.Journal.List().Single().Id;
        }

        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        var items = await new ElevatedOperations(_fx.Journal, pair.Connection).RecoverAsync();

        Assert.Contains(items, i => i.OperationId == localId && i.To == OperationState.RolledBack);
        Assert.Equal(OperationState.RolledBack, _fx.Journal.Get(localId)!.State);
        Assert.Equal(before, SampleTree.Snapshot(src));
        Assert.False(Directory.Exists(dst));
    }

    [Fact]
    public async Task A_copy_the_helper_never_started_is_closed_as_unchanged()
    {
        var mirror = _fx.Journal.Create(OperationKind.Move, _fx.Area.P("a"), _fx.Area.P("b"), new MoveOptions(), tag: ElevatedTag.Pending);

        await using var pair = await HelperPair.StartAsync(_helperJournal, _policy);
        await new ElevatedOperations(_fx.Journal, pair.Connection).RecoverAsync();

        Assert.Equal(OperationState.RolledBack, _fx.Journal.Get(mirror.Id)!.State);
    }

    [Fact]
    public async Task The_app_rejects_a_helper_without_the_right_token()
    {
        await Assert.ThrowsAsync<HelperException>(() => HelperPair.StartAsync(_helperJournal, _policy, token: new string('F', 64)));
    }

    [Fact]
    public void The_apps_own_recovery_leaves_helper_copies_alone()
    {
        var mirror = _fx.Journal.Create(OperationKind.Move, _fx.Area.P("a"), _fx.Area.P("b"), new MoveOptions(), tag: ElevatedTag.Pending);
        _fx.Journal.Advance(mirror.Id, OperationState.Copying, "copying");

        Assert.Empty(_fx.Engine().Recover());
        Assert.Equal(OperationState.Copying, _fx.Journal.Get(mirror.Id)!.State);
    }

    [Fact]
    public void Trust_checks()
    {
        Assert.True(HelperTrust.IsValidPipeName("SpaceShift-" + Guid.NewGuid().ToString("N")));
        Assert.False(HelperTrust.IsValidPipeName(@"SpaceShift-..\..\x"));
        Assert.False(HelperTrust.IsValidPipeName(null));

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.True(HelperTrust.IsUnderProgramFiles(Path.Combine(pf, "SpaceShift")));
        Assert.False(HelperTrust.IsUnderProgramFiles(pf));
        Assert.False(HelperTrust.IsUnderProgramFiles(_fx.Area.Root));

        var dir = Path.Combine(pf, "SpaceShift");
        Assert.True(HelperTrust.IsTrustedApp(Path.Combine(dir, "SpaceShift.exe"), dir));
        Assert.False(HelperTrust.IsTrustedApp(Path.Combine(dir, "other.exe"), dir));
        Assert.False(HelperTrust.IsTrustedApp(_fx.Area.P("SpaceShift.exe"), dir));
        Assert.False(HelperTrust.IsTrustedApp(null, dir));
    }

    [Fact]
    public void Tags_round_trip()
    {
        Assert.Equal(42, ElevatedTag.HelperId(ElevatedTag.For(42)));
        Assert.Equal(7, ElevatedTag.AppId(ElevatedTag.Mirror(7)));
        Assert.Null(ElevatedTag.HelperId(ElevatedTag.Pending));
        Assert.True(ElevatedTag.IsMirror(ElevatedTag.Pending));
        Assert.False(ElevatedTag.IsMirror("Documents"));
    }
}

public class InventoryCacheTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    private static Models.InstalledApp App(string id, long? size = null)
    {
        var app = new Models.InstalledApp { Id = id, Name = "App " + id, Kind = Models.AppKind.Desktop, Scope = Models.AppScope.User, Rating = Models.Rating.Safe };
        app.Locations.Add(new Models.AppLocation
        {
            Kind = Models.LocationKind.Program, Path = @"C:\Apps\" + id, Confidence = Models.Confidence.Confirmed, Source = "test", SizeBytes = size,
        });
        return app;
    }

    [Fact]
    public void A_saved_scan_loads_back_with_its_folders_and_sizes()
    {
        var path = _area.P("inventory.json");
        var snapshot = new Scanning.InventorySnapshot
        {
            SavedUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            Apps = [App("a", 1234)],
            UserFolderBytesByDrive = new() { [@"C:\"] = 99 },
            FirstSeenUtc = new() { ["a"] = DateTime.MinValue },
        };
        Scanning.InventoryCache.Save(snapshot, path);

        var loaded = Scanning.InventoryCache.Load(path)!;
        var app = Assert.Single(loaded.Apps);
        Assert.Equal("a", app.Id);
        Assert.Equal(1234, Assert.Single(app.Locations).SizeBytes);
        Assert.Equal(Models.Rating.Safe, app.Rating);
        Assert.Equal(99, loaded.UserFolderBytesByDrive[@"C:\"]);
    }

    [Fact]
    public void A_damaged_cache_is_ignored()
    {
        var path = _area.P("inventory.json");
        File.WriteAllText(path, "{ not json");
        Assert.Null(Scanning.InventoryCache.Load(path));
        Assert.Null(Scanning.InventoryCache.Load(_area.P("missing.json")));
    }

    [Fact]
    public void Only_apps_that_appear_after_the_first_scan_are_new()
    {
        var now = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
        var first = Scanning.InventoryCache.UpdateFirstSeen(null, [App("a"), App("b")], now.AddDays(-30));
        Assert.Empty(Scanning.InventoryCache.NewApps(first, now));

        var second = Scanning.InventoryCache.UpdateFirstSeen(first, [App("a"), App("b"), App("c")], now.AddDays(-2));
        Assert.Equal(["c"], Scanning.InventoryCache.NewApps(second, now).ToArray());

        // A week later it isn't new any more.
        Assert.Empty(Scanning.InventoryCache.NewApps(second, now.AddDays(8)));
    }

    [Fact]
    public void Sizes_from_the_last_scan_fill_in_until_measured()
    {
        var fresh = new[] { App("a"), App("b") };
        Scanning.InventoryCache.CarryOverSizes(fresh, [App("a", 500)]);
        Assert.Equal(500, fresh[0].Locations[0].SizeBytes);
        Assert.Null(fresh[1].Locations[0].SizeBytes);
    }
}

public class LinkRepairTests : IDisposable
{
    private readonly EngineFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<(Operation Move, string Src, string Dst)> MovedAsync()
    {
        var src = _fx.Area.P("App", "Data");
        SampleTree.Create(src);
        var dst = _fx.Area.P("D", "Apps", "Data");
        var result = await _fx.Engine().MoveAsync(src, dst, EngineFixture.TestOptions);
        Assert.Equal(OperationState.Completed, result.State);
        return (_fx.Journal.Get(result.OperationId)!, src, dst);
    }

    [Fact]
    public async Task A_new_drive_letter_is_followed()
    {
        var (move, src, dst) = await MovedAsync();
        var realRoot = Path.GetPathRoot(dst)!;
        // As if the data was moved while the drive was Q:, and the drive is now the real one.
        var oldTarget = "Q:\\" + dst[realRoot.Length..];
        _fx.Journal.Retarget(move.Id, oldTarget, "\\\\?\\Volume{test}\\", "simulated");
        move = _fx.Journal.Get(move.Id)!;
        var health = new HealthItem(move, LinkHealth.TargetMissing, "simulated");

        var plan = LinkRepair.Plan(health, guid => guid == "\\\\?\\Volume{test}\\" ? realRoot : null);
        Assert.NotNull(plan);
        Assert.Equal(RepairAction.FollowDriveLetter, plan!.Action);

        var result = LinkRepair.Repair(_fx.Journal, move, plan);
        Assert.Equal(OperationState.Completed, result.State);
        Assert.True(PathSafety.AreSame(dst, Junction.GetTarget(src)!));
        Assert.Equal(LinkHealth.Ok, HealthChecker.Inspect(_fx.Journal.Get(move.Id)!).Status);
    }

    [Fact]
    public async Task A_link_pointing_elsewhere_is_pointed_back()
    {
        var (move, src, dst) = await MovedAsync();
        var other = _fx.Area.P("Other");
        Directory.CreateDirectory(other);
        Junction.Delete(src);
        Junction.Create(src, other);

        var health = HealthChecker.Inspect(move);
        Assert.Equal(LinkHealth.PointsElsewhere, health.Status);
        var plan = LinkRepair.Plan(health)!;
        Assert.Equal(RepairAction.PointBack, plan.Action);

        Assert.Equal(OperationState.Completed, LinkRepair.Repair(_fx.Journal, move, plan).State);
        Assert.True(PathSafety.AreSame(dst, Junction.GetTarget(src)!));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public async Task Nothing_is_offered_when_the_data_is_gone()
    {
        var (move, src, dst) = await MovedAsync();
        Junction.Delete(src);
        Directory.CreateDirectory(src); // an update reinstalled the folder
        Assert.Null(LinkRepair.Plan(HealthChecker.Inspect(move)));
    }
}
