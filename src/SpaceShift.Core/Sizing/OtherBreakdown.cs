using System.Runtime.InteropServices;
using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.Sizing;

public enum OtherKind
{
    /// <summary>C:\Windows: Windows itself, its updates and components.</summary>
    Windows,
    PageFile,
    HibernationFile,
    SwapFile,
    RecycleBin,
    /// <summary>Another account's user folder.</summary>
    OtherAccount,
    /// <summary>Phone Link's copy of a phone's files (CrossDevice).</summary>
    PhoneLink,
    /// <summary>A folder (or big file) no installed app claims.</summary>
    Folder,
    /// <summary>What's left: restore points, system data and files that can't be read.</summary>
    Unexplained,
    /// <summary>Everything below the biggest items, added up.</summary>
    Smaller,
}

public sealed record OtherItem(OtherKind Kind, string? Path, long Bytes, int Count = 1);

/// <summary>
/// Explains a drive's "Other" space: everything used that isn't an app, its data or the user's Windows folders.
/// Sizes count what is on the disk: cloud-only placeholders (OneDrive, Phone Link) count as nothing.
/// Read-only: it only lists and measures.
/// </summary>
public static class OtherBreakdown
{
    public const long MinItemBytes = 100L * 1024 * 1024;

    /// <param name="attributed">Folders already counted as apps, app data or user folders; they are skipped.</param>
    /// <param name="otherBytes">The drive's "Other" total, to work out what couldn't be read.</param>
    public static IReadOnlyList<OtherItem> Compute(string driveRoot, IEnumerable<string> attributed, long otherBytes,
        IProgress<string>? progress = null, CancellationToken ct = default, int top = 12)
    {
        var root = driveRoot.Length == 2 ? driveRoot + "\\" : driveRoot;
        var skip = new HashSet<string>(attributed.Select(Key), StringComparer.OrdinalIgnoreCase);
        var items = new List<OtherItem>();

        // Big files at the root: virtual memory, hibernation, and anything else large.
        foreach (var file in SafeFiles(root))
        {
            var kind = file.Name.ToLowerInvariant() switch
            {
                "pagefile.sys" => OtherKind.PageFile,
                "hiberfil.sys" => OtherKind.HibernationFile,
                "swapfile.sys" => OtherKind.SwapFile,
                _ => OtherKind.Folder,
            };
            if (kind != OtherKind.Folder || file.Length >= MinItemBytes) items.Add(new OtherItem(kind, file.FullName, file.Length));
        }

        long recycle = RecycleBinBytes(root);
        if (recycle > 0) items.Add(new OtherItem(OtherKind.RecycleBin, null, recycle));

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        var splitOneLevel = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        }.Where(p => !string.IsNullOrEmpty(p)).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        void Add(OtherKind kind, string path)
        {
            progress?.Report(path);
            long bytes = Measure(path, skip, ct);
            if (bytes > 0) items.Add(new OtherItem(kind, path, bytes));
        }

        void Children(string folder, Action<DirectoryInfo> each)
        {
            foreach (var child in SafeDirectories(folder))
            {
                ct.ThrowIfCancellationRequested();
                if (skip.Contains(Key(child.FullName))) continue;
                each(child);
            }
        }

        Children(root, top1 =>
        {
            var path = top1.FullName;
            var name = top1.Name;
            if (name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
                || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) return;

            if (PathSafety.AreSame(path, windows)) Add(OtherKind.Windows, path);
            else if (users is not null && PathSafety.AreSame(path, users))
            {
                Children(path, account =>
                {
                    if (!PathSafety.AreSame(account.FullName, profile))
                    {
                        Add(OtherKind.OtherAccount, account.FullName);
                        return;
                    }
                    // The user's own folder: what isn't an app's data or a Windows folder, piece by piece.
                    Children(account.FullName, part =>
                    {
                        if (appData is not null && PathSafety.AreSame(part.FullName, appData))
                            Children(part.FullName, side => Children(side.FullName, entry => Add(OtherKind.Folder, entry.FullName)));
                        else
                            Add(part.Name.Equals("CrossDevice", StringComparison.OrdinalIgnoreCase) ? OtherKind.PhoneLink : OtherKind.Folder, part.FullName);
                    });
                });
            }
            else if (splitOneLevel.Contains(Key(path))) Children(path, entry => Add(OtherKind.Folder, entry.FullName));
            else Add(OtherKind.Folder, path);
        });

        var significant = items.Where(i => i.Bytes >= MinItemBytes || i.Kind != OtherKind.Folder).OrderByDescending(i => i.Bytes).ToList();
        var shown = significant.Take(top).ToList();
        var rest = items.Except(shown).ToList();
        if (rest.Count > 0 && rest.Sum(i => i.Bytes) > 0)
            shown.Add(new OtherItem(OtherKind.Smaller, null, rest.Sum(i => i.Bytes), rest.Count));

        long explained = items.Sum(i => i.Bytes);
        if (otherBytes - explained >= MinItemBytes)
            shown.Add(new OtherItem(OtherKind.Unexplained, null, otherBytes - explained));
        return shown;
    }

    /// <summary>Size on disk of a folder, skipping links, the given folders, and cloud-only placeholders.</summary>
    public static long Measure(string folder, IReadOnlySet<string> skip, CancellationToken ct)
    {
        const FileAttributes CloudOnly = (FileAttributes)0x400000 | (FileAttributes)0x40000 | FileAttributes.Offline;
        long bytes = 0;
        var pending = new Stack<string>();
        pending.Push(folder);
        // Links to folders are skipped, but not files: cloud placeholders (OneDrive, Phone Link) are reparse points too.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options))
                {
                    if (entry is FileInfo file)
                    {
                        // Files a sync provider manages may be only partly on this disk: ask Windows how much is really here.
                        bool special = (file.Attributes & (CloudOnly | FileAttributes.ReparsePoint)) != 0;
                        bytes += special ? OnDiskBytes(file.FullName) : file.Length;
                    }
                    else if (IsLink(entry))
                    {
                        // A link to another folder: what it points to is counted where it really is.
                    }
                    else if (!skip.Contains(Key(entry.FullName)))
                    {
                        pending.Push(entry.FullName);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return bytes;
    }

    private static string Key(string path) => PathSafety.Normalize(path).TrimEnd('\\');

    /// <summary>
    /// A junction or symbolic link (it has a target). Cloud folders (OneDrive, Phone Link) are reparse points too,
    /// but hold real files and are measured.
    /// </summary>
    private static bool IsLink(FileSystemInfo entry)
    {
        if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        try { return entry.LinkTarget is not null; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static IEnumerable<FileInfo> SafeFiles(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<DirectoryInfo> SafeDirectories(string folder)
    {
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => !IsLink(d))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string name, out uint high);

    /// <summary>Bytes a file really takes on the disk (0 for a file that is only in the cloud).</summary>
    private static long OnDiskBytes(string path)
    {
        uint low = GetCompressedFileSizeW(path, out uint high);
        return low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? 0 : ((long)high << 32) | low;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);

    /// <summary>What the Recycle Bin holds on this drive, for all users Windows lets us see.</summary>
    public static long RecycleBinBytes(string driveRoot)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(driveRoot, ref info) == 0 ? info.i64Size : 0;
    }
}
