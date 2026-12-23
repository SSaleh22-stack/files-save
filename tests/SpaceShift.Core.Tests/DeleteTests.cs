using SpaceShift.Core.DiskMap;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.Tests;

/// <summary>What the disk map may delete. No test here deletes a real file or puts anything in the Recycle Bin.</summary>
public class DeleteTests : IDisposable
{
    private readonly EngineFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private sealed class FakeFolders(string path) : IKnownFolderApi
    {
        public string? GetPath(UserFolder folder) => path;
        public void SetPath(UserFolder folder, string p) => throw new NotSupportedException();
        public string DefaultPath(UserFolder folder) => path;
    }

    private static DiskNode Node(string path, bool folder = false, long bytes = 1000)
    {
        var root = Path.GetPathRoot(path)!;
        var node = new DiskNode(null, root, DiskNodeKind.Folder);
        var parts = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            node = new DiskNode(node, parts[i], folder || i < parts.Length - 1 ? DiskNodeKind.Folder : DiskNodeKind.File) { Bytes = bytes, Length = bytes };
        return node;
    }

    private DeleteBlock Block(string path, bool folder = false, string userFolders = @"Q:\Mine\Documents", string app = @"Q:\Tools\SpaceShift") =>
        DeleteRules.FindBlock(Node(path, folder), _fx.Journal, new FakeFolders(userFolders), app);

    private string File(params string[] parts)
    {
        var path = _fx.Area.P(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void An_ordinary_file_or_folder_can_be_deleted()
    {
        var file = File("downloads", "صورة قديمة.jpg");
        Assert.Equal(DeleteBlock.None, Block(file));
        Assert.Equal(DeleteBlock.None, Block(Path.GetDirectoryName(file)!, folder: true));
    }

    [Fact]
    public void Windows_accounts_and_programs_are_never_deleted()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var drive = Path.GetPathRoot(windows)!;
        Assert.Equal(DeleteBlock.System, Block(drive, folder: true));
        Assert.Equal(DeleteBlock.System, Block(windows, folder: true));
        Assert.Equal(DeleteBlock.System, Block(Path.Combine(windows, "System32", "kernel32.dll")));
        Assert.Equal(DeleteBlock.System, Block(drive + "pagefile.sys"));
        Assert.Equal(DeleteBlock.System, Block(drive + @"System Volume Information\x"));
        Assert.Equal(DeleteBlock.System, Block(drive + @"$Recycle.Bin\S-1-5-21\$R123.txt"));
        Assert.Equal(DeleteBlock.System, Block(Path.Combine(profile, "AppData", "Roaming"), folder: true));
        foreach (var path in new[] { profile, Path.GetDirectoryName(profile)!, Path.Combine(profile, "AppData"), Path.Combine(profile, "AppData", "Local") })
            Assert.NotEqual(DeleteBlock.None, Block(path, folder: true));
        Assert.Equal(DeleteBlock.Program, Block(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Some App", "app.exe")));
        Assert.Equal(DeleteBlock.Phone, Block(Path.Combine(profile, "CrossDevice", "My phone", "storage", "DCIM", "1.jpg")));

        var hidden = new DiskNode(Node(drive, true), "", DiskNodeKind.Hidden);
        var recycled = new DiskNode(Node(drive + "x", true), "old.txt", DiskNodeKind.Recycled);
        Assert.All([hidden, recycled], n => Assert.Equal(DeleteBlock.System, DeleteRules.FindBlock(n, _fx.Journal, new FakeFolders(@"Q:\"), @"Q:\")));
    }

    [Fact]
    public void Folders_the_person_or_the_app_depends_on_are_kept_but_not_what_is_in_them()
    {
        var file = File("home", "Documents", "old.docx");
        var documents = _fx.Area.P("home", "Documents");
        Assert.Equal(DeleteBlock.UserFolder, Block(documents, true, userFolders: documents));
        Assert.Equal(DeleteBlock.UserFolder, Block(_fx.Area.P("home"), true, userFolders: documents));
        Assert.Equal(DeleteBlock.None, Block(file, userFolders: documents));

        Assert.Equal(DeleteBlock.SpaceShift, Block(file, app: _fx.Area.P("home")));
        Assert.Equal(DeleteBlock.SpaceShift, Block(_fx.Area.P("home"), true, app: documents));
        Assert.Equal(DeleteBlock.SpaceShift, Block(AppDataFolder.PathOf("journal.db")));
    }

    [Fact]
    public void Moved_folders_and_their_links_are_kept_until_they_are_brought_back()
    {
        File("apps", "Game", "game.exe");
        File("old", "keep.txt");
        var move = _fx.Journal.Create(OperationKind.Move, _fx.Area.P("old", "Game"), _fx.Area.P("apps", "Game"), new MoveOptions());
        _fx.Journal.Advance(move.Id, OperationState.Completed);

        Assert.Equal(DeleteBlock.Moved, Block(_fx.Area.P("apps", "Game"), true));
        Assert.Equal(DeleteBlock.Moved, Block(_fx.Area.P("apps"), true));
        Assert.Equal(DeleteBlock.Moved, Block(_fx.Area.P("apps", "Game", "game.exe")));
        Assert.Equal(DeleteBlock.Moved, Block(_fx.Area.P("old"), true)); // Holds the link.
        Assert.Equal(DeleteBlock.None, Block(_fx.Area.P("old", "keep.txt")));

        _fx.Journal.Advance(move.Id, OperationState.BroughtBack);
        Assert.Equal(DeleteBlock.None, Block(_fx.Area.P("apps"), true));
    }

    [Fact]
    public void Moving_a_Store_app_to_a_drive_protects_the_app_not_the_whole_drive()
    {
        var file = File("mine", "old.zip");
        var drive = Path.GetPathRoot(file)!;
        var move = _fx.Journal.Create(OperationKind.MoveStoreApp, @"Q:\WindowsApps\Some.App", drive, new MoveOptions());
        _fx.Journal.Advance(move.Id, OperationState.Completed);
        Assert.Equal(DeleteBlock.None, Block(file));
        Assert.Equal(DeleteBlock.Moved, Block(drive + @"WindowsApps\Some.Apppp.exe"));
    }

    [Fact]
    public void Something_that_changed_since_the_scan_is_left_alone()
    {
        Assert.Equal(DeleteBlock.Changed, Block(_fx.Area.P("gone.txt")));
        Assert.Equal(DeleteBlock.Changed, Block(File("a.txt"), folder: true));
        Directory.CreateDirectory(_fx.Area.P("real"));
        Junction.Create(_fx.Area.P("now-a-link"), _fx.Area.P("real"));
        Assert.Equal(DeleteBlock.Changed, Block(_fx.Area.P("now-a-link"), folder: true));
    }

    [Theory]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("%TEMP%")]
    public void A_name_that_could_mean_another_file_is_left_alone(string name)
    {
        File("name");
        Assert.Equal(DeleteBlock.OddName, Block(_fx.Area.Root + "\\" + name));
    }

    // ---- recycle bin

    [Fact]
    public void Only_what_fits_the_recycle_bin_is_deleted()
    {
        const long GB = 1L << 30;
        var bin = new RecycleBinSpace(10 * GB, 8 * GB);
        Assert.Equal(DeleteBlock.None, DeleteRules.FindBlock(Node(@"Q:\a.iso", bytes: GB), bin));
        Assert.Equal(DeleteBlock.TooBig, DeleteRules.FindBlock(Node(@"Q:\a.iso", bytes: 10 * GB), bin));
        Assert.Equal(DeleteBlock.NoRecycleBin, DeleteRules.FindBlock(Node(@"Q:\a.iso", bytes: 1), RecycleBinSpace.None));
        Assert.False(DeleteRules.FindWarnings(Node(@"Q:\a.iso", bytes: GB), bin).HasFlag(DeleteWarnings.MakesRoom));
        Assert.True(DeleteRules.FindWarnings(Node(@"Q:\a.iso", bytes: 3 * GB), bin).HasFlag(DeleteWarnings.MakesRoom));

        // A file that is mostly "holes" or compressed takes little, but Windows goes by its full size.
        var sparse = Node(@"Q:\disk.vhdx", bytes: 1);
        sparse.Length = 100 * GB;
        Assert.Equal(DeleteBlock.TooBig, DeleteRules.FindBlock(sparse, bin));
    }

    [Fact]
    public async Task Nothing_is_touched_when_the_recycle_bin_cannot_take_it()
    {
        var file = File("big", "a.bin");
        System.IO.File.WriteAllBytes(file, new byte[5000]);
        foreach (var path in new[] { file, _fx.Area.P("big") })
            foreach (var bin in new[] { RecycleBinSpace.None, new RecycleBinSpace(5000, 0) })
            {
                Assert.Equal(RecycleOutcome.NotRecyclable, (await SafeRecycler.RecycleAsync(path, _ => bin)).Outcome);
                Assert.True(System.IO.File.Exists(file));
            }
        Assert.Equal(RecycleOutcome.Failed, (await SafeRecycler.RecycleAsync(_fx.Area.P("missing.txt"))).Outcome);
    }

    // ---- the map afterwards

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_recycled_item_moves_into_the_recycle_bin_on_the_map_and_totals_stay(bool hasBin)
    {
        File("a", "big", "1.bin");
        File("a", "big", "2.bin");
        File("a", "small.txt");
        File("b", "other.bin");
        if (hasBin) File("$Recycle.Bin", "S-1", "$R1.txt");
        foreach (var (path, size) in new[] { (_fx.Area.P("a", "big", "1.bin"), 90_000), (_fx.Area.P("b", "other.bin"), 50_000) }) System.IO.File.WriteAllBytes(path, new byte[size]);
        var top = DiskScanner.ScanFolder(_fx.Area.Root, 2, true, null, default).Root;
        var a = top.Children.Single(c => c.Name == "a");
        var big = a.Children.Single(c => c.Name == "big");
        var (bytes, files, length, own) = (top.Bytes, top.Files, top.Length, big.Bytes);
        Assert.Equal("a", top.Children.First(c => c.Name is "a" or "b").Name);

        var recycled = DeleteRules.MarkRecycled(big);

        Assert.Equal((bytes, files, length), (top.Bytes, top.Files, top.Length));
        Assert.Equal("small.txt", Assert.Single(a.Children).Name);
        Assert.Equal("b", top.Children.First(c => c.Name is "a" or "b").Name); // The order follows the new sizes.
        Assert.Equal((DiskNodeKind.Recycled, own), (recycled.Kind, recycled.Bytes));
        Assert.Contains(recycled, recycled.Parent!.Children);
        Assert.Equal("$Recycle.Bin", recycled.Parent.Name);
        void AddsUp(DiskNode folder)
        {
            Assert.Equal(folder.Children.Sum(c => c.Bytes), folder.Bytes);
            Assert.Equal(folder.Children.Sum(c => c.Files), folder.Files);
            foreach (var c in folder.Children.Where(c => c.IsFolder)) AddsUp(c);
        }
        AddsUp(top);
        Assert.NotEmpty(Treemap.Layout(top, 400, 300).Tiles);
    }
}
