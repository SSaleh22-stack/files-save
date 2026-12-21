using System.Net;
using System.Text;
using SpaceShift.Core.Cleanup;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Games;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Rules;
using SpaceShift.Core.UserFolders;
using Microsoft.Data.Sqlite;

namespace SpaceShift.Core.Tests;

/// <summary>A pretend Known Folder API: Windows' real folders are never touched by tests.</summary>
public sealed class FakeKnownFolders(string profile) : IKnownFolderApi
{
    public Dictionary<UserFolder, string> Paths { get; } =
        Enum.GetValues<UserFolder>().ToDictionary(f => f, f => Path.Combine(profile, f.ToString()));

    public int SetCalls { get; private set; }

    public string? GetPath(UserFolder folder) => Paths[folder];

    public void SetPath(UserFolder folder, string path)
    {
        SetCalls++;
        Paths[folder] = path;
    }

    public string DefaultPath(UserFolder folder) => Path.Combine(profile, folder.ToString());
}

public class UserFolderMoverTests : IDisposable
{
    private readonly EngineFixture _fx = new();
    private readonly FakeKnownFolders _api;
    private readonly string _documents;
    private static readonly MoveOptions Options = new() { SkipOpenFileCheck = true };

    public UserFolderMoverTests()
    {
        _api = new FakeKnownFolders(_fx.Area.P("profile"));
        _documents = _api.DefaultPath(UserFolder.Documents);
        SampleTree.Create(_documents);
    }

    public void Dispose() => _fx.Dispose();

    private UserFolderMover Mover(IFaultInjector? faults = null) => new(_fx.Journal, _api, faults);

    [Fact]
    public async Task Move_points_windows_at_the_copy_and_removes_the_old_folder()
    {
        var before = SampleTree.Snapshot(_documents);
        var target = _fx.Area.P("D", "Sara", "Documents");

        var result = await Mover().MoveAsync(UserFolder.Documents, target, Options);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal(PathSafety.Normalize(target), _api.Paths[UserFolder.Documents]);
        Assert.Equal(before, SampleTree.Snapshot(target));
        Assert.False(Directory.Exists(_documents));
        Assert.False(Junction.IsLink(target));
        var op = _fx.Journal.Get(result.OperationId)!;
        Assert.Equal(OperationKind.MoveUserFolder, op.Kind);
        Assert.Equal("Documents", op.Tag);
    }

    [Fact]
    public async Task A_failure_after_verifying_rolls_back_and_changes_nothing()
    {
        var before = SampleTree.Snapshot(_documents);
        var target = _fx.Area.P("D", "Documents");

        var result = await Mover(new FailAt("uf-after-redirect")).MoveAsync(UserFolder.Documents, target, Options);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal(_documents, _api.Paths[UserFolder.Documents]);
        Assert.Equal(before, SampleTree.Snapshot(_documents));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task A_crash_after_redirecting_is_finished_by_recovery()
    {
        var target = _fx.Area.P("D", "Documents");
        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            Mover(new FailAt("uf-after-redirect", crash: true)).MoveAsync(UserFolder.Documents, target, Options));

        var items = Mover().Recover();

        Assert.Single(items);
        Assert.Equal(OperationState.Completed, items[0].To);
        Assert.Equal(PathSafety.Normalize(target), _api.Paths[UserFolder.Documents]);
        Assert.False(Directory.Exists(_documents));
    }

    [Fact]
    public async Task A_crash_while_copying_is_rolled_back_by_recovery()
    {
        var before = SampleTree.Snapshot(_documents);
        var target = _fx.Area.P("D", "Documents");
        await Assert.ThrowsAsync<SimulatedCrashException>(() =>
            Mover(new FailAt("uf-after-copy", crash: true)).MoveAsync(UserFolder.Documents, target, Options));

        var items = Mover().Recover();

        Assert.Equal(OperationState.RolledBack, items.Single().To);
        Assert.Equal(_documents, _api.Paths[UserFolder.Documents]);
        Assert.Equal(before, SampleTree.Snapshot(_documents));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Bring_back_returns_the_folder_to_the_profile()
    {
        var before = SampleTree.Snapshot(_documents);
        var target = _fx.Area.P("D", "Documents");
        var move = await Mover().MoveAsync(UserFolder.Documents, target, Options);

        var back = await Mover().BringBackAsync(move.OperationId);

        Assert.Equal(OperationState.Completed, back.State);
        Assert.Equal(_documents, _api.Paths[UserFolder.Documents]);
        Assert.Equal(before, SampleTree.Snapshot(_documents));
        Assert.False(Directory.Exists(target));
        Assert.Equal(OperationState.BroughtBack, _fx.Journal.Get(move.OperationId)!.State);
    }

    [Fact]
    public void Checks_refuse_a_target_that_is_not_empty_or_inside_the_folder()
    {
        var busy = _fx.Area.P("D", "Busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy, "x.txt"), "x");

        Assert.False(Mover().Check(UserFolder.Documents, busy, Options).Passed);
        Assert.False(Mover().Check(UserFolder.Documents, Path.Combine(_documents, "inside"), Options).Passed);
        Assert.False(Mover().Check(UserFolder.Documents, _documents, Options).Passed);
        Assert.True(Mover().Check(UserFolder.Documents, _fx.Area.P("D", "Fresh"), Options).Passed);
    }

    [Fact]
    public void Suggested_target_is_drive_user_folder()
    {
        var target = UserFolderMover.SuggestTarget(UserFolder.Pictures, "E:");
        Assert.StartsWith(@"E:\", target);
        Assert.EndsWith(@"\Pictures", target);
    }
}

public class CleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "SpaceShiftTests-" + Guid.NewGuid().ToString("N")[..8]);

    public CleanupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { TreeOps.DeleteTree(_root); } catch { /* best effort */ }
    }

    [Fact]
    public void Built_in_cache_list_loads_and_every_item_is_complete()
    {
        var caches = Cleaner.BuiltInCaches();
        Assert.True(caches.Count >= 10);
        Assert.All(caches, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.NotEmpty(c.Paths);
            Assert.Contains(c.Rating, new[] { "safe", "caution" });
        });
        Assert.Equal(caches.Count, caches.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Glob_expands_a_star_in_a_middle_folder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "User Data", "Default", "Cache"));
        Directory.CreateDirectory(Path.Combine(_root, "User Data", "Profile 1", "Cache"));
        Directory.CreateDirectory(Path.Combine(_root, "User Data", "Profile 2"));

        var found = Cleaner.ExpandGlob(Path.Combine(_root, "User Data", "*", "Cache")).Where(Directory.Exists).ToList();

        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void Cleaning_empties_the_folder_but_keeps_recent_files()
    {
        var cache = Path.Combine(_root, "Cache");
        Directory.CreateDirectory(Path.Combine(cache, "old"));
        File.WriteAllBytes(Path.Combine(cache, "old", "a.bin"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(cache, "old.bin"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(cache, "new.bin"), new byte[1000]);
        var longAgo = DateTime.UtcNow.AddDays(-5);
        File.SetLastWriteTimeUtc(Path.Combine(cache, "old", "a.bin"), longAgo);
        Directory.SetLastWriteTimeUtc(Path.Combine(cache, "old"), longAgo);
        File.SetLastWriteTimeUtc(Path.Combine(cache, "old.bin"), longAgo);

        var item = new CleanupItem
        {
            Id = "t", Kind = CleanupKind.Cache, Name = "Test", Note = "", Rating = Rating.Safe,
            Paths = [cache], ContentsOnly = true, MinAgeHours = 24,
        };
        Cleaner.Measure(item);
        Assert.Equal(8000, item.Bytes);

        var result = Cleaner.Clean(item, recycle: false);

        Assert.Null(result.Error);
        Assert.Equal(8000, result.BytesRemoved);
        Assert.True(Directory.Exists(cache));
        Assert.True(File.Exists(Path.Combine(cache, "new.bin")));
        Assert.False(File.Exists(Path.Combine(cache, "old.bin")));
        Assert.False(Directory.Exists(Path.Combine(cache, "old")));
    }

    [Fact]
    public void Cleaning_refuses_folders_outside_the_known_places()
    {
        var item = new CleanupItem
        {
            Id = "t", Kind = CleanupKind.Cache, Name = "Test", Note = "", Rating = Rating.Safe,
            Paths = [@"Z:\Somewhere\Else"], ContentsOnly = true,
        };
        Assert.NotNull(Cleaner.Clean(item, recycle: false).Error);
    }

    [Fact]
    public void Leftovers_skip_folders_that_belong_to_installed_apps()
    {
        var roaming = Path.Combine(_root, "Roaming");
        foreach (var name in new[] { "Spotify", "Old Tool", "Microsoft Thing", "AcmeData" })
        {
            var dir = Path.Combine(roaming, name);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "data.bin"), new byte[2048]);
            File.SetLastWriteTimeUtc(Path.Combine(dir, "data.bin"), DateTime.UtcNow.AddYears(-1));
            Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow.AddYears(-1));
        }
        var apps = new List<InstalledApp>
        {
            new() { Id = "1", Name = "Spotify", Publisher = "Spotify AB", Kind = AppKind.Desktop, Scope = AppScope.User },
            new() { Id = "2", Name = "Acme Studio", Publisher = "Acme Corporation", Kind = AppKind.Desktop, Scope = AppScope.User,
                    Locations = { new AppLocation { Kind = LocationKind.RoamingData, Path = Path.Combine(roaming, "AcmeData"), Confidence = Confidence.Confirmed, Source = "test" } } },
        };

        var found = new LeftoverFinder(apps, [roaming], TimeSpan.FromDays(30), minBytes: 1024).Find();

        Assert.Equal(["Old Tool"], found.Select(f => f.Name).ToArray());
        Assert.All(found, f => Assert.Equal(Rating.Caution, f.Rating));
    }

    [Fact]
    public void Name_tokens_ignore_short_and_common_words()
    {
        var tokens = LeftoverFinder.Tokens("Adobe Systems Inc.").ToList();
        Assert.Contains("adobe", tokens);
        Assert.DoesNotContain("systems", tokens);
        Assert.DoesNotContain("inc", tokens);
    }
}

public class GameLibraryTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    private const string LibraryFolders = """
        "libraryfolders"
        {
            "0"
            {
                "path"		"C:\\Program Files (x86)\\Steam"
                "label"		""
                "apps"
                {
                    "228980"		"500000"
                }
            }
            "1"
            {
                "path"		"E:\\SteamLibrary"
                "apps" { }
            }
        }
        """;

    [Fact]
    public void Reads_steam_library_folders()
    {
        var paths = GameLibraryScanner.ParseSteamLibraryFolders(LibraryFolders);
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"E:\SteamLibrary"], paths.ToArray());
    }

    [Fact]
    public void Reads_the_older_library_folders_format()
    {
        var paths = GameLibraryScanner.ParseSteamLibraryFolders("""
            "LibraryFolders"
            {
                "TimeNextStatsReport"  "1234"
                "1"  "D:\\Games\\Steam"
            }
            """);
        Assert.Equal([@"D:\Games\Steam"], paths.ToArray());
    }

    [Fact]
    public void Scans_a_fake_steam_install()
    {
        var steam = _area.P("Steam");
        var apps = Path.Combine(steam, "steamapps");
        Directory.CreateDirectory(Path.Combine(apps, "common", "Space Game"));
        File.WriteAllText(Path.Combine(apps, "libraryfolders.vdf"),
            "\"libraryfolders\" { \"0\" { \"path\" \"" + steam.Replace("\\", "\\\\") + "\" } }");
        File.WriteAllText(Path.Combine(apps, "appmanifest_42.acf"), """
            "AppState"
            {
                "appid"		"42"
                "name"		"Space Game"
                "installdir"		"Space Game"
                "SizeOnDisk"		"123456789"
            }
            """);

        var libraries = GameLibraryScanner.ScanSteam(steam);

        var game = Assert.Single(Assert.Single(libraries).Games);
        Assert.Equal("Space Game", game.Name);
        Assert.Equal(123456789, game.SizeBytes);
        Assert.Equal(Path.Combine(apps, "common", "Space Game"), game.InstallPath);
    }

    [Fact]
    public void Reads_an_epic_manifest()
    {
        var manifests = _area.P("Manifests");
        Directory.CreateDirectory(manifests);
        File.WriteAllText(Path.Combine(manifests, "ABC.item"),
            """{ "DisplayName": "Racing Game", "InstallLocation": "D:\\Epic\\RacingGame", "InstallSize": 5000000000 }""");
        File.WriteAllText(Path.Combine(manifests, "broken.item"), "{ not json");

        var library = GameLibraryScanner.ScanEpic(manifests)!;

        var game = Assert.Single(library.Games);
        Assert.Equal("Racing Game", game.Name);
        Assert.Equal(5_000_000_000, game.SizeBytes);
    }
}

public class RulesUpdateTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    private static string RulesJson(int version) =>
        $$"""{ "version": {{version}}, "apps": [ { "id": "x", "name": "X", "match": { "name": "^X$" }, "rating": "safe", "locations": [] } ] }""";

    [Fact]
    public void A_signature_checks_out_only_for_the_signed_bytes()
    {
        var (privatePem, publicKey) = RulesUpdater.CreateKey();
        var data = Encoding.UTF8.GetBytes(RulesJson(5));
        var signature = RulesUpdater.Sign(data, privatePem);

        Assert.True(RulesUpdater.Verify(data, signature, publicKey));
        data[10] ^= 1;
        Assert.False(RulesUpdater.Verify(data, signature, publicKey));
        Assert.False(RulesUpdater.Verify(data, "not base64!", publicKey));
    }

    [Fact]
    public void The_published_rules_file_is_signed_by_the_project_key()
    {
        var root = RepoRoot();
        var data = File.ReadAllBytes(Path.Combine(root, "rules", "apps.json"));
        var signature = File.ReadAllText(Path.Combine(root, "rules", "apps.json.sig")).Trim();
        Assert.True(RulesUpdater.Verify(data, signature, RulesUpdater.PublicKey),
            "rules/apps.json changed without being signed again: run 'sshift sign-rules rules/apps.json --key <private.pem>'.");
        Assert.Equal(RulesDatabase.LoadBuiltIn().Version, RulesDatabase.FromJson(Encoding.UTF8.GetString(data)).Version);
    }

    [Fact]
    public async Task Downloads_only_newer_signed_rules()
    {
        var (privatePem, publicKey) = RulesUpdater.CreateKey();
        var cache = _area.P("cache");

        var newer = Encoding.UTF8.GetBytes(RulesJson(99));
        using (var http = new HttpClient(new FakeServer(newer, RulesUpdater.Sign(newer, privatePem))))
        {
            var result = await RulesUpdater.CheckAsync(http, 1, "https://example.test/", cache, publicKey);
            Assert.True(result.Updated);
            Assert.Equal(99, result.Version);
        }
        Assert.Equal(99, RulesUpdater.LoadBest(cache, publicKey).Version);

        var (otherPem, _) = RulesUpdater.CreateKey();
        var forged = Encoding.UTF8.GetBytes(RulesJson(200));
        using (var http = new HttpClient(new FakeServer(forged, RulesUpdater.Sign(forged, otherPem))))
        {
            var result = await RulesUpdater.CheckAsync(http, 99, "https://example.test/", cache, publicKey);
            Assert.False(result.Updated);
            Assert.NotNull(result.Error);
        }
        Assert.Equal(99, RulesUpdater.LoadBest(cache, publicKey).Version);
    }

    [Fact]
    public void Unsigned_cached_rules_are_ignored()
    {
        var cache = _area.P("cache2");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, "apps.json"), RulesJson(500));
        File.WriteAllText(Path.Combine(cache, "apps.json.sig"), "AAAA");

        Assert.Equal(RulesDatabase.LoadBuiltIn().Version, RulesUpdater.LoadBest(cache).Version);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SpaceShift.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }

    private sealed class FakeServer(byte[] rules, string signature) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            HttpContent content = path.EndsWith(".sig") ? new StringContent(signature) : new ByteArrayContent(rules);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}

public class ProblemReportTests
{
    [Fact]
    public void Report_link_hides_the_user_profile_and_is_prefilled()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var url = ProblemReport.BuildIssueUrl("Move failed", "It broke", $"IOException at {profile}\\AppData\\Local\\Thing",
            "https://github.com/example/repo/issues/new");

        Assert.StartsWith("https://github.com/example/repo/issues/new?labels=bug&title=Move%20failed&body=", url);
        var body = Uri.UnescapeDataString(url);
        Assert.DoesNotContain(profile, body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("%USERPROFILE%", body);
        Assert.Contains("SpaceShift", body);
    }
}

public class JournalUpgradeTests
{
    [Fact]
    public void A_journal_from_an_older_version_gains_the_tag_column()
    {
        using var area = new TempArea();
        var path = area.P("old.db");
        using (var db = new SqliteConnection($"Data Source={path};Pooling=false"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE operations (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, source TEXT NOT NULL, target TEXT NOT NULL,
                    staging TEXT, related_id INTEGER, state TEXT NOT NULL, options TEXT NOT NULL,
                    target_preexisted INTEGER NOT NULL DEFAULT 0, bytes INTEGER, files INTEGER,
                    source_volume TEXT, target_volume TEXT,
                    error TEXT, created_utc TEXT NOT NULL, updated_utc TEXT NOT NULL);
                CREATE TABLE steps (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, operation_id INTEGER NOT NULL REFERENCES operations(id),
                    at_utc TEXT NOT NULL, state TEXT NOT NULL, message TEXT);
                INSERT INTO operations (kind, source, target, state, options, created_utc, updated_utc)
                VALUES ('Move', 'C:\\A', 'D:\\A', 'Completed', '{}', '2026-01-01T00:00:00.0000000Z', '2026-01-01T00:00:00.0000000Z');
                """;
            cmd.ExecuteNonQuery();
        }

        using var journal = new OperationJournal(path);
        var old = journal.Get(1)!;
        Assert.Null(old.Tag);
        var created = journal.Create(OperationKind.MoveUserFolder, @"C:\U\Documents", @"D:\U\Documents", new MoveOptions(), tag: "Documents");
        Assert.Equal("Documents", journal.Get(created.Id)!.Tag);
    }
}
