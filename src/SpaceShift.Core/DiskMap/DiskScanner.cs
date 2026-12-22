using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.DiskMap;

public readonly record struct DiskScanProgress(long Files, long Bytes);

public sealed record DiskScan(DiskNode Root, long TotalBytes, long FreeBytes, int UnreadableFolders, TimeSpan Took)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
}

/// <summary>
/// Lists every file on a drive with the space it takes. Read-only. Links to folders are not followed and
/// cloud-only files are not downloaded. Windows gives names, sizes and file ids per folder in one call,
/// so files don't have to be opened one by one.
/// </summary>
public static class DiskScanner
{
    public static DiskScan Scan(string root, IProgress<DiskScanProgress>? progress = null, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var volume = Volumes.Get(root);
        // A disk that has to move its head (or a USB stick) gets slower, not faster, with many readers.
        int readers = volume.DriveType == DriveType.Fixed ? Math.Clamp(Environment.ProcessorCount, 2, 8) : 2;
        // Only NTFS promises that an id belongs to exactly one file.
        var (top, unreadable) = ScanFolder(root, readers, countLinksOnce: volume.Format == "NTFS", progress, ct);

        if (System.IO.Path.GetPathRoot(root) != root) return new DiskScan(top, volume.TotalBytes, volume.FreeBytes, unreadable, clock.Elapsed);
        volume = Volumes.Get(root);
        if (!volume.IsReady) throw new DirectoryNotFoundException($"{root} was disconnected.");
        AddHidden(top, volume.TotalBytes - volume.FreeBytes);
        return new DiskScan(top, volume.TotalBytes, volume.FreeBytes, unreadable, clock.Elapsed);
    }

    /// <summary>Adds the used space that no listed file explains, so the map shows the whole of it.</summary>
    internal static void AddHidden(DiskNode top, long usedBytes)
    {
        long hidden = usedBytes - top.Bytes;
        if (hidden <= 0) return;
        top.Items = Sorted([.. top.Items, new DiskNode(top, string.Empty, DiskNodeKind.Hidden) { Bytes = hidden, Length = hidden }]);
        top.Bytes += hidden;
        top.Length += hidden;
    }

    internal static (DiskNode Root, int Unreadable) ScanFolder(string root, int readers, bool countLinksOnce,
        IProgress<DiskScanProgress>? progress, CancellationToken ct)
    {
        var top = new DiskNode(null, root, DiskNodeKind.Folder);
        // Read the top level first: an unplugged or locked drive is an error, not an empty drive.
        if (!Read(top, new byte[BufferSize], out int error)) throw new IOException(new Win32Exception(error).Message);

        var waiting = new ConcurrentStack<DiskNode>(top.Items.Where(i => i.IsFolder));
        int open = waiting.Count, unreadable = 0;
        long files = 0, bytes = 0, reported = 0;
        Count(top);

        void Count(DiskNode folder)
        {
            long f = 0, b = 0;
            foreach (var item in folder.Items)
            {
                if (item.IsFolder) continue;
                f++;
                b += item.Bytes;
            }
            long all = Interlocked.Add(ref files, f), sum = Interlocked.Add(ref bytes, b);
            long now = Environment.TickCount64, last = Interlocked.Read(ref reported);
            if (progress is not null && now - last > 150 && Interlocked.CompareExchange(ref reported, now, last) == last)
                progress.Report(new DiskScanProgress(all, sum));
        }

        void Work()
        {
            var buffer = new byte[BufferSize];
            var wait = new SpinWait();
            while (Volatile.Read(ref open) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (!waiting.TryPop(out var folder))
                {
                    wait.SpinOnce(); // Another reader may still find more folders.
                    continue;
                }
                wait.Reset();
                if (!Read(folder, buffer, out _))
                {
                    folder.IsUnreadable = true;
                    Interlocked.Increment(ref unreadable);
                }
                Count(folder);
                foreach (var item in folder.Items)
                {
                    if (!item.IsFolder) continue;
                    Interlocked.Increment(ref open);
                    waiting.Push(item);
                }
                Interlocked.Decrement(ref open);
            }
        }

        var work = Enumerable.Range(0, readers).Select(_ => Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        try
        {
            Task.WaitAll(work, CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            ct.ThrowIfCancellationRequested();
            throw new IOException(ex.InnerException!.Message, ex.InnerException);
        }
        AddUp(top, countLinksOnce, ct);
        return (top, unreadable);
    }

    /// <summary>Counts each file once, adds folders up and puts the biggest first. No recursion: folders can be nested very deep.</summary>
    internal static void AddUp(DiskNode top, bool countLinksOnce, CancellationToken ct)
    {
        var folders = new List<DiskNode>();
        var pending = new Stack<DiskNode>();
        var seen = new HashSet<long>();
        pending.Push(top);
        while (pending.TryPop(out var folder))
        {
            if (folders.Count % 1000 == 0) ct.ThrowIfCancellationRequested();
            folders.Add(folder);
            // In name order, so the same name of a linked file is the one that counts on every scan
            // (System32 before WinSxS, which keeps the spare names).
            Array.Sort(folder.Items, static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            for (int i = folder.Items.Length - 1; i >= 0; i--)
                if (folder.Items[i].IsFolder) pending.Push(folder.Items[i]);
            if (!countLinksOnce) continue;
            foreach (var item in folder.Items)
            {
                if (item.IsFolder || item.FileId is 0 or -1 || seen.Add(item.FileId)) continue;
                item.IsCountedElsewhere = true;
                item.Bytes = 0;
            }
        }
        for (int i = folders.Count - 1; i >= 0; i--)
        {
            var folder = folders[i];
            long bytes = 0, length = 0;
            int files = 0;
            foreach (var item in folder.Items)
            {
                bytes += item.Bytes;
                if (!item.IsCountedElsewhere) length += item.Length;
                files += item.Files;
            }
            (folder.Bytes, folder.Length, folder.Files) = (bytes, length, files);
            folder.Items = Sorted(folder.Items);
        }
    }

    internal static DiskNode[] Sorted(DiskNode[] items)
    {
        Array.Sort(items, static (a, b) => b.Bytes.CompareTo(a.Bytes) is not 0 and var bySize ? bySize : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    /// <summary>Space by file extension in a folder, biggest first.</summary>
    public static IReadOnlyList<FileTypeTotal> Types(DiskNode folder, CancellationToken ct = default)
    {
        var totals = new Dictionary<string, (long Bytes, long Files)>(StringComparer.OrdinalIgnoreCase);
        var bySpan = totals.GetAlternateLookup<ReadOnlySpan<char>>();
        var pending = new Stack<DiskNode>();
        pending.Push(folder);
        while (pending.TryPop(out var node))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var item in node.Items.Length > 0 || node.IsFolder ? node.Items : [node])
            {
                if (item.IsFolder)
                {
                    pending.Push(item);
                    continue;
                }
                if (item.Kind != DiskNodeKind.File) continue;
                ref var total = ref CollectionsMarshal.GetValueRefOrAddDefault(bySpan, ExtensionOf(item.Name), out _);
                total.Bytes += item.Bytes;
                total.Files++;
            }
        }
        return totals.Select(t => new FileTypeTotal(t.Key.ToLowerInvariant(), t.Value.Bytes, t.Value.Files))
            .OrderByDescending(t => t.Bytes).ThenBy(t => t.Extension, StringComparer.Ordinal).ToList();
    }

    /// <summary>".jpg", or empty when there is none (or it's too long to be a real file type).</summary>
    public static ReadOnlySpan<char> ExtensionOf(string name)
    {
        var extension = System.IO.Path.GetExtension(name.AsSpan());
        return extension.Length is > 1 and <= 16 ? extension : default;
    }

    // ---- reading one folder

    private const int BufferSize = 64 * 1024;
    private const uint FILE_LIST_DIRECTORY = 0x1, SYNCHRONIZE = 0x100000;
    private const int ERROR_NO_MORE_FILES = 18, ERROR_FILE_NOT_FOUND = 2, ERROR_NOT_SUPPORTED = 50, ERROR_INVALID_PARAMETER = 87;
    private const int FileIdBothDirectoryInfo = 10, FileFullDirectoryInfo = 14;
    private const uint NameSurrogate = 0x20000000; // Reparse tags that point somewhere else: junctions, symbolic links, mounted drives.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000, CloudOnly = (FileAttributes)0x400000 | RecallOnOpen | FileAttributes.Offline;

    /// <summary>Fills in a folder's files and subfolders. False when Windows refuses; what was read until then is kept.</summary>
    private static bool Read(DiskNode folder, byte[] buffer, out int error)
    {
        var items = new List<DiskNode>();
        using var handle = NativeMethods.CreateFileW(@"\\?\" + folder.Path, FILE_LIST_DIRECTORY | SYNCHRONIZE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE, IntPtr.Zero, NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_FLAG_BACKUP_SEMANTICS | NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            error = Marshal.GetLastPInvokeError();
            return false;
        }

        int kind = FileIdBothDirectoryInfo;
        while (true)
        {
            if (!GetFileInformationByHandleEx(handle, kind, buffer, buffer.Length))
            {
                error = Marshal.GetLastPInvokeError();
                if (kind == FileIdBothDirectoryInfo && items.Count == 0 && error is (ERROR_NOT_SUPPORTED or ERROR_INVALID_PARAMETER))
                {
                    kind = FileFullDirectoryInfo; // Some file systems have no file ids.
                    continue;
                }
                folder.Items = items.ToArray();
                return error is ERROR_NO_MORE_FILES or ERROR_FILE_NOT_FOUND;
            }
            Parse(folder, buffer, kind == FileIdBothDirectoryInfo, items);
        }
    }

    /// <summary>Reads FILE_ID_BOTH_DIR_INFO or FILE_FULL_DIR_INFO records.</summary>
    private static void Parse(DiskNode folder, ReadOnlySpan<byte> data, bool hasId, List<DiskNode> items)
    {
        while (true)
        {
            int next = MemoryMarshal.Read<int>(data);
            var attributes = (FileAttributes)MemoryMarshal.Read<uint>(data[56..]);
            var name = MemoryMarshal.Cast<byte, char>(data.Slice(hasId ? 104 : 68, MemoryMarshal.Read<int>(data[60..])));
            if (name is not "." and not "..")
            {
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    // For a link this field holds the kind of link. Folders that exist only in the cloud are left alone too.
                    bool elsewhere = attributes.HasFlag(FileAttributes.ReparsePoint) && (MemoryMarshal.Read<uint>(data[64..]) & NameSurrogate) != 0;
                    if (!elsewhere && !attributes.HasFlag(RecallOnOpen)) items.Add(new DiskNode(folder, name.ToString(), DiskNodeKind.Folder));
                }
                else
                {
                    var file = new DiskNode(folder, name.ToString(), DiskNodeKind.File)
                    {
                        Length = MemoryMarshal.Read<long>(data[40..]),
                        Bytes = MemoryMarshal.Read<long>(data[48..]),
                        FileId = hasId ? MemoryMarshal.Read<long>(data[96..]) : 0,
                        Files = 1,
                    };
                    // Files Windows itself compressed are listed as taking nothing. There are only a few hundred, so ask.
                    if (file.Bytes == 0 && file.Length > 1024 && (attributes & CloudOnly) == 0)
                    {
                        uint low = GetCompressedFileSizeW(@"\\?\" + file.Path, out uint high);
                        if (low != uint.MaxValue) file.Bytes = ((long)high << 32) + low;
                    }
                    items.Add(file);
                }
            }
            if (next == 0) return;
            data = data[next..];
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string file, out uint high);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, [Out] byte[] info, int size);
}
