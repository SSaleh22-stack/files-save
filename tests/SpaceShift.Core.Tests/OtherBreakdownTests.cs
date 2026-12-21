using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.Tests;

public class OtherBreakdownTests : IDisposable
{
    private readonly TempArea _area = new();

    public void Dispose() => _area.Dispose();

    private string File(string relative, int bytes)
    {
        var path = _area.P(relative.Split('\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void Measuring_skips_counted_folders_and_links()
    {
        File(@"Tools\a.bin", 1000);
        File(@"Tools\App\b.bin", 5000);   // counted as an app already
        File(@"Elsewhere\c.bin", 7000);
        Junction.Create(_area.P("Tools", "Link"), _area.P("Elsewhere"));

        var skip = new HashSet<string>([PathSafety.Normalize(_area.P("Tools", "App"))], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(1000, OtherBreakdown.Measure(_area.P("Tools"), skip, CancellationToken.None));
        Junction.Delete(_area.P("Tools", "Link"));
    }

    [Fact]
    public void Small_folders_are_added_up_and_what_cant_be_read_is_shown_last()
    {
        File(@"One\x.bin", 2000);
        File(@"Two\y.bin", 3000);

        var items = OtherBreakdown.Compute(_area.Root, [], otherBytes: 500L * 1024 * 1024);

        var smaller = Assert.Single(items, i => i.Kind == OtherKind.Smaller);
        Assert.Equal(5000, smaller.Bytes);
        Assert.Equal(2, smaller.Count);
        var last = items[^1];
        Assert.Equal(OtherKind.Unexplained, last.Kind);
        Assert.Equal(500L * 1024 * 1024 - 5000, last.Bytes);
    }

    [Fact]
    public void Folders_already_counted_dont_show_up()
    {
        File(@"Counted\x.bin", 4000);
        File(@"Not\y.bin", 1000);

        var items = OtherBreakdown.Compute(_area.Root, [_area.P("Counted")], otherBytes: 0);

        Assert.Equal(1000, items.Sum(i => i.Bytes));
    }
}
