using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.Tests;

public class JunctionTests
{
    [Fact]
    public void Create_makes_a_link_that_reads_through_to_the_target()
    {
        using var area = new TempArea();
        var target = area.P("target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "a.txt"), "hello");
        var link = area.P("link");

        Junction.Create(link, target);

        Assert.True(Junction.IsLink(link));
        Assert.Equal(PathSafety.Normalize(target), Junction.GetTarget(link), ignoreCase: true);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(link, "a.txt")));
    }

    [Fact]
    public void Delete_removes_only_the_link()
    {
        using var area = new TempArea();
        var target = area.P("target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "a.txt"), "keep me");
        var link = area.P("link");
        Junction.Create(link, target);

        Junction.Delete(link);

        Assert.False(Directory.Exists(link));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(target, "a.txt")));
    }

    [Fact]
    public void Delete_refuses_a_real_folder()
    {
        using var area = new TempArea();
        var real = area.P("real");
        Directory.CreateDirectory(real);

        Assert.Throws<InvalidOperationException>(() => Junction.Delete(real));
        Assert.True(Directory.Exists(real));
    }

    [Fact]
    public void Create_refuses_when_something_is_already_there()
    {
        using var area = new TempArea();
        var target = area.P("target");
        var existing = area.P("existing");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(existing);

        Assert.Throws<IOException>(() => Junction.Create(existing, target));
    }

    [Fact]
    public void GetTarget_is_null_for_a_normal_folder()
    {
        using var area = new TempArea();
        Assert.Null(Junction.GetTarget(area.Root));
        Assert.False(Junction.IsLink(area.Root));
    }

    [Fact]
    public void DeleteTree_never_follows_a_link_inside_the_tree()
    {
        using var area = new TempArea();
        var outside = area.P("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "do not delete");
        var tree = area.P("tree");
        Directory.CreateDirectory(tree);
        Junction.Create(Path.Combine(tree, "link-to-outside"), outside);

        TreeOps.DeleteTree(tree);

        Assert.False(Directory.Exists(tree));
        Assert.True(File.Exists(Path.Combine(outside, "precious.txt")));
    }
}
