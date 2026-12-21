using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;

namespace SpaceShift.Core.Cleanup;

public sealed class CacheDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Rating { get; set; } = "safe";
    public string Note { get; set; } = string.Empty;
    public bool ContentsOnly { get; set; } = true;
    public int MinAgeHours { get; set; }
    public List<string> Processes { get; set; } = new();
    public List<string> Paths { get; set; } = new();
}

internal sealed class CacheDefinitionsFile
{
    public int Version { get; set; }
    public List<CacheDefinition> Items { get; set; } = new();
}

public enum CleanupKind { Cache, Leftover }

/// <summary>Something that can be cleaned: a known cache, or a folder no installed app seems to use.</summary>
public sealed class CleanupItem
{
    public required string Id { get; init; }
    public required CleanupKind Kind { get; init; }
    public required string Name { get; init; }
    public required string Note { get; init; }
    public required Rating Rating { get; init; }
    public required IReadOnlyList<string> Paths { get; init; }
    public bool ContentsOnly { get; init; }
    public int MinAgeHours { get; init; }
    public IReadOnlyList<string> Processes { get; init; } = [];
    public long Bytes { get; set; }
    public long Files { get; set; }
    public DateTime? LastModifiedUtc { get; init; }

    /// <summary>Programs from <see cref="Processes"/> that are running now.</summary>
    public IReadOnlyList<string> RunningProcesses { get; set; } = [];
}

public sealed record CleanupResult(long BytesRemoved, int ItemsRemoved, int ItemsSkipped, string? Error);

/// <summary>Finds caches and leftovers, measures them, and removes them (to the Recycle Bin by default).</summary>
public static class Cleaner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlyList<CacheDefinition> BuiltInCaches()
    {
        using var stream = typeof(Cleaner).Assembly.GetManifestResourceStream("SpaceShift.Core.Cleanup.cleanup.json")
                           ?? throw new InvalidOperationException("The built-in cleanup list is missing.");
        return (JsonSerializer.Deserialize<CacheDefinitionsFile>(stream, JsonOptions) ?? new()).Items;
    }

    /// <summary>The known caches that exist on this PC, measured.</summary>
    public static IReadOnlyList<CleanupItem> FindCaches(IEnumerable<CacheDefinition>? definitions = null, CancellationToken ct = default)
    {
        var items = new List<CleanupItem>();
        foreach (var d in definitions ?? BuiltInCaches())
        {
            var paths = d.Paths.SelectMany(ExpandGlob).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count == 0) continue;
            var item = new CleanupItem
            {
                Id = d.Id, Kind = CleanupKind.Cache, Name = d.Name, Note = d.Note,
                Rating = d.Rating.Equals("caution", StringComparison.OrdinalIgnoreCase) ? Rating.Caution : Rating.Safe,
                Paths = paths, ContentsOnly = d.ContentsOnly, MinAgeHours = d.MinAgeHours, Processes = d.Processes,
            };
            Measure(item, ct);
            if (item.Bytes > 0) items.Add(item);
        }
        return items.OrderByDescending(i => i.Bytes).ToList();
    }

    /// <summary>Measures what would be removed (respecting the minimum file age) and which programs are in the way.</summary>
    public static void Measure(CleanupItem item, CancellationToken ct = default)
    {
        long bytes = 0, files = 0;
        var cutoff = DateTime.UtcNow.AddHours(-item.MinAgeHours);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var path in item.Paths)
        {
            try
            {
                foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (item.MinAgeHours > 0 && file.LastWriteTimeUtc > cutoff) continue;
                    bytes += file.Length;
                    files++;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        item.Bytes = bytes;
        item.Files = files;
        item.RunningProcesses = RunningProcesses(item.Processes);
    }

    public static IReadOnlyList<string> RunningProcesses(IEnumerable<string> names)
    {
        var running = new List<string>();
        foreach (var name in names)
        {
            var processes = Process.GetProcessesByName(name);
            if (processes.Length > 0) running.Add(name);
            foreach (var p in processes) p.Dispose();
        }
        return running;
    }

    /// <summary>
    /// Removes an item. Folders a program is using are skipped, never forced.
    /// With <paramref name="recycle"/> everything goes to the Recycle Bin (space is freed when it's emptied).
    /// </summary>
    public static CleanupResult Clean(CleanupItem item, bool recycle, CancellationToken ct = default)
    {
        var running = RunningProcesses(item.Processes);
        if (running.Count > 0)
            return new CleanupResult(0, 0, 0, "Close " + string.Join(", ", running) + " first.");

        foreach (var path in item.Paths)
        {
            if (!PathSafety.IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
                && !PathSafety.IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
                && !PathSafety.IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                && !PathSafety.IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))
                && !PathSafety.IsSameOrUnder(path, Path.GetTempPath()))
                return new CleanupResult(0, 0, 0, $"{path} is outside the folders SpaceShift cleans.");
        }

        long before = item.Bytes;
        int removed = 0, skipped = 0;
        var cutoff = DateTime.UtcNow.AddHours(-item.MinAgeHours);
        foreach (var path in item.Paths)
        {
            ct.ThrowIfCancellationRequested();
            var targets = new List<string>();
            if (item.ContentsOnly)
            {
                try
                {
                    foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
                    {
                        if (item.MinAgeHours > 0 && NewestWrite(entry) > cutoff) { skipped++; continue; }
                        targets.Add(entry.FullName);
                    }
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
            }
            else
            {
                targets.Add(path);
            }

            foreach (var batch in targets.Chunk(200))
            {
                if (recycle)
                {
                    RecycleBin.Send(batch);
                }
                else
                {
                    foreach (var t in batch)
                    {
                        try
                        {
                            if (Directory.Exists(t)) TreeOps.DeleteTree(t);
                            else if (File.Exists(t)) { File.SetAttributes(t, FileAttributes.Normal); File.Delete(t); }
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
                foreach (var t in batch)
                {
                    if (Directory.Exists(t) || File.Exists(t)) skipped++;
                    else removed++;
                }
            }
        }

        Measure(item, ct);
        return new CleanupResult(Math.Max(0, before - item.Bytes), removed, skipped, null);
    }

    private static DateTime NewestWrite(FileSystemInfo entry)
    {
        if (entry is FileInfo f) return f.LastWriteTimeUtc;
        var newest = entry.LastWriteTimeUtc;
        try
        {
            foreach (var file in ((DirectoryInfo)entry).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                if (file.LastWriteTimeUtc > newest) newest = file.LastWriteTimeUtc;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return newest;
    }

    /// <summary>Expands environment variables and * in any folder name of a path.</summary>
    public static IEnumerable<string> ExpandGlob(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern);
        if (!expanded.Contains('*'))
        {
            yield return expanded;
            yield break;
        }
        var parts = expanded.Split('\\');
        var current = new List<string> { parts[0] + "\\" };
        foreach (var part in parts.Skip(1).Where(p => p.Length > 0))
        {
            var next = new List<string>();
            foreach (var dir in current)
            {
                if (!Directory.Exists(dir)) continue;
                if (part.Contains('*'))
                {
                    try { next.AddRange(Directory.EnumerateDirectories(dir, part)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                else
                {
                    next.Add(Path.Combine(dir, part));
                }
            }
            current = next;
        }
        foreach (var path in current) yield return path;
    }
}

/// <summary>Sends files and folders to the Recycle Bin with no dialogs (errors are left for the caller to detect).</summary>
public static class RecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040, FOF_NOERRORUI = 0x0400, FOF_NOCONFIRMMKDIR = 0x0200;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    public static int Send(IEnumerable<string> paths)
    {
        var list = paths.Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (list.Count == 0) return 0;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = string.Join('\0', list) + "\0\0",
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_NOCONFIRMMKDIR),
        };
        return SHFileOperationW(ref op);
    }
}
