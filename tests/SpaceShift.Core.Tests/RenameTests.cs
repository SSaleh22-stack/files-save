using Microsoft.Data.Sqlite;
using SpaceShift.Core.Elevation;

namespace SpaceShift.Core.Tests;

/// <summary>Files Save became SpaceShift: the data of 1.0 must carry over to the new folders.</summary>
public sealed class RenameTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    [Fact]
    public void The_old_user_data_folder_is_renamed_with_everything_in_it()
    {
        Directory.CreateDirectory(_area.P("Local", "FilesSave", "rules"));
        File.WriteAllText(_area.P("Local", "FilesSave", "settings.json"), "{}");

        var folder = AppDataFolder.Resolve(_area.P("Local"));

        Assert.Equal(_area.P("Local", "SpaceShift"), folder);
        Assert.True(File.Exists(_area.P("Local", "SpaceShift", "settings.json")));
        Assert.True(Directory.Exists(_area.P("Local", "SpaceShift", "rules")));
        Assert.False(Directory.Exists(_area.P("Local", "FilesSave")));
    }

    [Fact]
    public void An_existing_new_folder_wins_and_the_old_one_is_left_alone()
    {
        Directory.CreateDirectory(_area.P("Local", "SpaceShift"));
        Directory.CreateDirectory(_area.P("Local", "FilesSave"));

        Assert.Equal(_area.P("Local", "SpaceShift"), AppDataFolder.Resolve(_area.P("Local")));
        Assert.True(Directory.Exists(_area.P("Local", "FilesSave")));
    }

    [Fact]
    public void A_fresh_install_uses_the_new_folder()
    {
        Directory.CreateDirectory(_area.P("Local"));
        Assert.Equal(_area.P("Local", "SpaceShift"), AppDataFolder.Resolve(_area.P("Local")));
    }

    [Fact]
    public void While_the_old_app_has_its_journal_open_the_old_folder_is_used()
    {
        Directory.CreateDirectory(_area.P("Local", "FilesSave"));
        using (new FileStream(_area.P("Local", "FilesSave", "journal.db"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Equal(_area.P("Local", "FilesSave"), AppDataFolder.Resolve(_area.P("Local")));
        }
        // Next start, with the old app closed, the rename goes through.
        Assert.Equal(_area.P("Local", "SpaceShift"), AppDataFolder.Resolve(_area.P("Local")));
    }

    [Fact]
    public void The_helper_takes_over_the_old_journal_and_tidies_up()
    {
        var oldInstall = _area.P("Program Files", "Files Save");
        var oldData = Path.Combine(oldInstall, "data");
        Directory.CreateDirectory(oldData);
        WriteJournal(Path.Combine(oldData, "journal.db"), "admin move 1");
        File.WriteAllText(Path.Combine(oldData, "helper.log"), "old log");
        var newData = _area.P("Program Files", "SpaceShift", "data");
        Directory.CreateDirectory(newData);

        var from = HelperTrust.AdoptOldData(newData, oldInstall, requireAdminOnly: false);

        Assert.Equal(oldData, from);
        Assert.Equal("admin move 1", ReadJournal(Path.Combine(newData, "journal.db")));
        Assert.True(File.Exists(Path.Combine(newData, "helper-files-save.log")));
        Assert.False(Directory.Exists(oldInstall));
    }

    [Fact]
    public void The_helper_never_replaces_a_journal_it_already_has()
    {
        var oldInstall = _area.P("Program Files", "Files Save");
        Directory.CreateDirectory(Path.Combine(oldInstall, "data"));
        WriteJournal(Path.Combine(oldInstall, "data", "journal.db"), "old");
        var newData = _area.P("Program Files", "SpaceShift", "data");
        Directory.CreateDirectory(newData);
        WriteJournal(Path.Combine(newData, "journal.db"), "new");

        Assert.Null(HelperTrust.AdoptOldData(newData, oldInstall, requireAdminOnly: false));
        Assert.Equal("new", ReadJournal(Path.Combine(newData, "journal.db")));
        Assert.Equal("old", ReadJournal(Path.Combine(oldInstall, "data", "journal.db")));
    }

    [Fact]
    public void The_helper_ignores_an_old_folder_that_other_users_can_change()
    {
        // A temporary folder belongs to the current user, not to administrators only.
        var oldInstall = _area.P("Program Files", "Files Save");
        Directory.CreateDirectory(Path.Combine(oldInstall, "data"));
        WriteJournal(Path.Combine(oldInstall, "data", "journal.db"), "planted");
        var newData = _area.P("Program Files", "SpaceShift", "data");
        Directory.CreateDirectory(newData);

        Assert.Null(HelperTrust.AdoptOldData(newData, oldInstall, requireAdminOnly: true));
        Assert.False(File.Exists(Path.Combine(newData, "journal.db")));
    }

    [Fact]
    public void Nothing_happens_without_an_old_journal()
    {
        var newData = _area.P("Program Files", "SpaceShift", "data");
        Directory.CreateDirectory(newData);
        Assert.Null(HelperTrust.AdoptOldData(newData, _area.P("Program Files", "Files Save"), requireAdminOnly: false));
    }

    [Fact]
    public void The_programs_have_file_names_that_differ_on_Windows()
    {
        // Windows ignores case: "spaceshift.exe" and "SpaceShift.exe" would be the same file in the release folder.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SpaceShift.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var names = Directory.GetFiles(Path.Combine(dir!.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(p => System.Xml.Linq.XDocument.Load(p).Descendants("AssemblyName").FirstOrDefault()?.Value
                         ?? Path.GetFileNameWithoutExtension(p))
            .ToList();
        Assert.Contains("SpaceShift", names);
        Assert.Contains("sshift", names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private static void WriteJournal(string path, string value)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE t (v TEXT); INSERT INTO t VALUES ($v);";
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static string? ReadJournal(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT v FROM t";
        return cmd.ExecuteScalar() as string;
    }
}
