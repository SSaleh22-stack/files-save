using System.Runtime.InteropServices;
using SpaceShift.Core.DiskMap;
using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.Tests;

public class DiskMapTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    private string File(string relative, int bytes)
    {
        var path = _area.P(relative.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private DiskNode Scan(bool once = true) => DiskScanner.ScanFolder(_area.Root, 4, once, null, default).Root;

    private static DiskNode Find(DiskNode top, params string[] names) =>
        names.Aggregate(top, (node, name) => node.Children.Single(c => c.Name == name));

    // ---- scanning

    [Fact]
    public void Every_file_is_found_and_folders_add_up_biggest_first()
    {
        File("small/a.txt", 10_000);
        File("big/deep/er/b.bin", 500_000);
        var arabic = File("big/صورة العائلة.jpg", 90_000);
        for (int i = 0; i < 1500; i++) File($"many/file {i} with a rather long name to fill the buffer.dat", 1); // More than one read.

        var top = Scan();

        Assert.Equal(1503, top.Files);
        Assert.Equal(601_500, top.Length);
        Assert.Equal(top.Children.Sum(c => c.Bytes), top.Bytes);
        Assert.Equal("big", top.Children[0].Name);
        Assert.True(top.Children.Zip(top.Children.Skip(1)).All(p => p.First.Bytes >= p.Second.Bytes));
        Assert.Equal(1500, Find(top, "many").Files);
        Assert.Equal(500_000, Find(top, "big", "deep", "er", "b.bin").Length);
        Assert.Equal(arabic, Find(top, "big", "صورة العائلة.jpg").Path);
    }

    [Fact]
    public void Linked_folders_are_left_out_and_a_file_with_two_names_counts_once()
    {
        using var elsewhere = new TempArea();
        System.IO.File.WriteAllBytes(elsewhere.P("outside.bin"), new byte[300_000]);
        Junction.Create(_area.P("link"), elsewhere.Root);
        var file = File("a/one.bin", 200_000);
        Directory.CreateDirectory(_area.P("b"));
        Assert.True(CreateHardLinkW(_area.P("b", "two.bin"), file, IntPtr.Zero));

        var top = Scan();
        Assert.DoesNotContain(top.Children, c => c.Name == "link");
        var (one, two) = (Find(top, "a", "one.bin"), Find(top, "b", "two.bin"));
        Assert.True(one.Bytes >= 200_000);
        Assert.Equal((0L, true), (two.Bytes, two.IsCountedElsewhere));
        Assert.Equal(one.Bytes, top.Bytes);

        Assert.Equal(one.Bytes * 2, Scan(once: false).Bytes);
    }

    [Fact]
    public void A_missing_folder_is_an_error_and_a_scan_can_be_stopped()
    {
        Assert.Throws<IOException>(() => DiskScanner.ScanFolder(_area.P("nope"), 2, true, null, default));
        File("a/b.txt", 1);
        Assert.ThrowsAny<OperationCanceledException>(() => DiskScanner.ScanFolder(_area.Root, 2, true, null, new CancellationToken(true)));
    }

    [Fact]
    public void Used_space_no_file_explains_is_shown_as_hidden()
    {
        File("a.bin", 100_000);
        var top = Scan();
        long seen = top.Bytes;
        DiskScanner.AddHidden(top, seen + 5_000_000);
        Assert.Equal((DiskNodeKind.Hidden, 5_000_000L), (top.Children[0].Kind, top.Children[0].Bytes));
        Assert.Equal(seen + 5_000_000, top.Bytes);
        Assert.DoesNotContain(DiskScanner.Types(top), t => t.Bytes == 5_000_000);

        // Files can grow while the drive is read: never less than nothing.
        var again = Scan();
        DiskScanner.AddHidden(again, 1);
        Assert.Single(again.Children);
    }

    [Fact]
    public void Types_are_added_up_whatever_their_case()
    {
        File("x/a.JPG", 50_000);
        File("b.jpg", 50_000);
        File("c.mp4", 400_000);
        File("README", 10_000);
        File("d.this-is-not-a-file-type", 10_000);
        var top = Scan();

        var types = DiskScanner.Types(top);
        Assert.Equal([".mp4", ".jpg", ""], types.Select(t => t.Extension));
        Assert.Equal([1L, 2, 2], types.Select(t => t.Files));
        Assert.Equal(top.Bytes, types.Sum(t => t.Bytes));
        Assert.Equal(1, Assert.Single(DiskScanner.Types(Find(top, "x"))).Files);

        var colors = new FileTypeColors(types);
        Assert.Equal(colors.Of(".jpg"), colors.Of(Find(top, "x", "a.JPG")));
        Assert.NotEqual(colors.Of(".jpg"), colors.Of(".mp4"));
        Assert.Equal(FileTypeColors.Other, colors.Of(".unknown"));
    }

    // ---- map

    private static DiskNode Folder(DiskNode? parent, string name, Func<DiskNode, IEnumerable<DiskNode>> items)
    {
        var folder = new DiskNode(parent, name, DiskNodeKind.Folder);
        folder.Items = items(folder).ToArray();
        return folder;
    }

    private static DiskNode Sample(int seed)
    {
        var random = new Random(seed);
        DiskNode Make(DiskNode? parent, string name, int depth) => Folder(parent, name, self => Enumerable.Range(0, 12).Select(i =>
            depth > 0 && i % 3 == 0 ? Make(self, "folder" + i, depth - 1)
                : new DiskNode(self, $"file{i}.bin", DiskNodeKind.File) { Bytes = (long)Math.Pow(10, random.Next(3, 9)) * random.Next(1, 10), Files = 1 }));
        var top = Make(null, @"Q:\", 3);
        DiskScanner.AddUp(top, false, default);
        return top;
    }

    [Theory]
    [InlineData(900, 400, 1.0)]
    [InlineData(1400, 300, 1.5)]
    [InlineData(37, 211, 1.0)]
    [InlineData(1, 1, 1.0)]
    public void Blocks_stay_inside_their_folder_and_never_overlap(int width, int height, double scale)
    {
        for (int seed = 0; seed < 8; seed++)
        {
            var map = Treemap.Layout(Sample(seed), width, height, scale);
            var tileOf = map.Tiles.ToDictionary(t => t.Node);
            Assert.All(map.Tiles.Skip(1), t =>
            {
                var folder = tileOf[t.Node.Parent!];
                Assert.True(t.Width > 0 && t.Height > 0);
                Assert.True(t.X >= folder.X && t.Y >= folder.Y + folder.Header && t.X + t.Width <= folder.X + folder.Width && t.Y + t.Height <= folder.Y + folder.Height);
            });
            foreach (var siblings in map.Tiles.Skip(1).GroupBy(t => t.Node.Parent))
            {
                var list = siblings.ToList();
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                        Assert.False(list[i].X < list[j].X + list[j].Width && list[j].X < list[i].X + list[i].Width
                                     && list[i].Y < list[j].Y + list[j].Height && list[j].Y < list[i].Y + list[i].Height);
            }
        }
    }

    [Fact]
    public void A_block_is_as_big_as_its_share_and_is_found_by_pointing_at_it()
    {
        var top = Folder(null, @"Q:\", self => [.. new long[] { 600, 300, 100 }.Select((b, i) => new DiskNode(self, i + ".bin", DiskNodeKind.File) { Bytes = b, Files = 1 })]);
        DiskScanner.AddUp(top, false, default);
        var map = Treemap.Layout(top, 1000, 500);

        double room = 998 * (500 - 17 - 1);
        foreach (var tile in map.Tiles.Skip(1))
        {
            Assert.InRange(tile.Width * tile.Height / room, tile.Node.Bytes / 1000.0 - 0.01, tile.Node.Bytes / 1000.0 + 0.01);
            Assert.Same(tile.Node, map.At(tile.X, tile.Y)!.Value.Node);
            Assert.Same(tile.Node, map.At(tile.X + tile.Width - 1, tile.Y + tile.Height - 1)!.Value.Node);
        }
        Assert.Same(top, map.At(500, 5)!.Value.Node); // The strip with the folder's name.
        Assert.Null(map.At(-1, 5));
        Assert.Null(map.At(1000, 5));
    }

    [Fact]
    public void Drawing_fills_every_pixel_and_fades_what_is_not_picked_out()
    {
        var map = Treemap.Layout(Sample(1), 300, 200);
        var all = map.Draw(_ => 0xFFFFFF);
        var faded = map.Draw(_ => 0xFFFFFF, _ => true);
        Assert.Equal(300 * 200 * 4, all.Length);
        Assert.All(Enumerable.Range(0, 300 * 200), i => Assert.Equal(255, all[i * 4 + 3]));
        var leaf = map.Tiles.Where(t => t.IsLeaf).MaxBy(t => t.Width * t.Height);
        int middle = ((leaf.Y + leaf.Height / 2) * 300 + leaf.X + leaf.Width / 2) * 4;
        Assert.True(all[middle] > 3 * faded[middle]);
    }

    [Fact]
    public void Folders_nested_thousands_deep_are_no_problem()
    {
        var top = new DiskNode(null, @"Q:\", DiskNodeKind.Folder);
        var at = top;
        for (int i = 0; i < 20_000; i++)
        {
            var next = new DiskNode(at, "d", DiskNodeKind.Folder);
            at.Items = [next];
            at = next;
        }
        at.Items = [new DiskNode(at, "f.bin", DiskNodeKind.File) { Bytes = 10, Length = 10, Files = 1 }];
        DiskScanner.AddUp(top, true, default);
        Assert.Equal((10L, 1), (top.Bytes, top.Files));
        Assert.Equal(10, Assert.Single(DiskScanner.Types(top)).Bytes);
        Assert.NotEmpty(Treemap.Layout(top, 800, 400).Tiles);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string link, string existing, IntPtr security);
}
