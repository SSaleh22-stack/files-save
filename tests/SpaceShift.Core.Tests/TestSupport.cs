using System.Security.Cryptography;
using System.Text;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Tests;

/// <summary>A throwaway folder under the test output directory (on the same drive as the build).</summary>
public sealed class TempArea : IDisposable
{
    public string Root { get; }

    public TempArea()
    {
        Root = Path.Combine(AppContext.BaseDirectory, "testdata", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
    }

    public string P(params string[] parts) => Path.Combine([Root, .. parts]);

    public void Dispose()
    {
        try { TreeOps.DeleteTree(Root); } catch { /* best effort */ }
    }
}

/// <summary>Fails (or simulates a crash) when the engine reaches a named point.</summary>
public sealed class FailAt(string point, bool crash = false) : IFaultInjector
{
    public void Hit(string p)
    {
        if (p != point) return;
        if (crash) throw new SimulatedCrashException(p);
        throw new IOException("Injected failure at " + p);
    }
}

public static class SampleTree
{
    /// <summary>Creates a varied folder tree and returns relative path → SHA-256 of every file.</summary>
    public static Dictionary<string, string> Create(string root)
    {
        Directory.CreateDirectory(root);
        var files = new Dictionary<string, byte[]>
        {
            ["readme.txt"] = Encoding.UTF8.GetBytes("Hello from the sample app"),
            [@"config\settings.json"] = Encoding.UTF8.GetBytes("{\"theme\":\"light\"}"),
            [@"data\cache\blob.bin"] = RandomBytes(300_000, 1),
            [@"data\deep\er\still\file.txt"] = Encoding.UTF8.GetBytes("deep"),
            ["ملف عربي.txt"] = Encoding.UTF8.GetBytes("نص"),
            ["locked.txt"] = Encoding.UTF8.GetBytes("read only"),
        };
        foreach (var (rel, content) in files)
        {
            var path = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }
        Directory.CreateDirectory(Path.Combine(root, "empty"));
        File.SetAttributes(Path.Combine(root, "locked.txt"), FileAttributes.ReadOnly);
        return Snapshot(root);
    }

    public static Dictionary<string, string> Snapshot(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateFiles(root, "*", options).ToDictionary(
            f => Path.GetRelativePath(root, f),
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),
            StringComparer.OrdinalIgnoreCase);
    }

    private static byte[] RandomBytes(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}

/// <summary>A journal and engine in a temp area.</summary>
public sealed class EngineFixture : IDisposable
{
    public TempArea Area { get; } = new();
    public OperationJournal Journal { get; }

    public static readonly MoveOptions TestOptions = new() { AllowSameVolume = true };

    public EngineFixture()
    {
        Journal = new OperationJournal(Area.P("journal", "journal.db"));
    }

    public MoveEngine Engine(IFaultInjector? faults = null) => new(Journal, faults);

    public void Dispose()
    {
        Journal.Dispose();
        Area.Dispose();
    }
}
