using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.ExternalDrives;

public enum FileGroup { Media, Documents, Programs, Other }

public sealed record DriveItem(string Path, bool IsFolder, long Bytes);

/// <summary>What fills a drive: by kind of file, and the biggest folders and files at its top level.</summary>
public sealed record DriveContentsReport(IReadOnlyDictionary<FileGroup, long> ByGroup, IReadOnlyList<DriveItem> Items, long Files, long Bytes, int Unreadable);

/// <summary>Measures what is on a drive. Read-only; links are not followed.</summary>
public static class DriveContents
{
    private static readonly EnumerationOptions Shallow = new() { IgnoreInaccessible = false, AttributesToSkip = 0 };

    private static readonly Dictionary<string, FileGroup> Groups = Build(
        (FileGroup.Media, "jpg jpeg jpe png gif bmp tif tiff webp heic heif avif raw cr2 cr3 nef arw dng orf rw2 psd svg " +
                          "mp4 m4v mov avi mkv wmv webm flv mpg mpeg m2ts mts ts 3gp vob srt mp3 m4a aac wav flac ogg opus wma aiff mid m4b"),
        (FileGroup.Documents, "pdf doc docx dot dotx rtf odt txt md epub mobi xls xlsx xlsm csv ods ppt pptx pps ppsx odp key pages numbers one vsdx htm html xml json tex pub accdb mdb pst eml msg"),
        (FileGroup.Programs, "exe msi msix appx msixbundle dll sys apk ipa dmg pkg deb rpm iso img vhd vhdx wim esd squashfs vmdk zip rar 7z gz tgz xz bz2 zst tar cab jar bat cmd ps1 bin"));

    private static Dictionary<string, FileGroup> Build(params (FileGroup Group, string Extensions)[] groups) =>
        groups.SelectMany(g => g.Extensions.Split(' ').Select(e => ("." + e, g.Group)))
            .ToDictionary(x => x.Item1, x => x.Group, StringComparer.OrdinalIgnoreCase);

    public static FileGroup GroupOf(string fileName) =>
        Groups.TryGetValue(Path.GetExtension(fileName), out var group) ? group : FileGroup.Other;

    /// <param name="progress">Files counted so far.</param>
    public static DriveContentsReport Measure(string root, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        var byGroup = Enum.GetValues<FileGroup>().ToDictionary(g => g, _ => 0L);
        var items = new List<DriveItem>();
        long files = 0, total = 0;
        int unreadable = 0;

        long Add(FileInfo file)
        {
            byGroup[GroupOf(file.Name)] += file.Length;
            total += file.Length;
            if (++files % 500 == 0) progress?.Report(files);
            return file.Length;
        }

        long Folder(DirectoryInfo top)
        {
            long bytes = 0;
            var pending = new Stack<DirectoryInfo>();
            pending.Push(top);
            while (pending.Count > 0)
            {
                foreach (var entry in Entries(pending.Pop(), ref unreadable, ct))
                {
                    if (entry is FileInfo file) bytes += Add(file);
                    else if (entry is DirectoryInfo dir) pending.Push(dir);
                }
            }
            return bytes;
        }

        // The top level itself must be readable; an unplugged drive is an error, not an empty drive.
        foreach (var entry in new DirectoryInfo(root).GetFileSystemInfos("*", Shallow))
        {
            ct.ThrowIfCancellationRequested();
            if (entry is FileInfo file) items.Add(new DriveItem(file.FullName, false, Add(file)));
            else if (entry is DirectoryInfo dir && !IsLink(dir)) items.Add(new DriveItem(dir.FullName, true, Folder(dir)));
        }
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"{root} was disconnected.");
        progress?.Report(files);
        return new DriveContentsReport(byGroup, items.Where(i => i.Bytes > 0).OrderByDescending(i => i.Bytes).ToList(), files, total, unreadable);
    }

    /// <summary>A folder's files and real folders (no links); counts the folder as unreadable when Windows refuses.</summary>
    internal static List<FileSystemInfo> Entries(DirectoryInfo folder, ref int unreadable, CancellationToken ct)
    {
        var entries = new List<FileSystemInfo>();
        try
        {
            foreach (var entry in folder.EnumerateFileSystemInfos("*", Shallow))
            {
                ct.ThrowIfCancellationRequested();
                if (entry is not DirectoryInfo dir || !IsLink(dir)) entries.Add(entry);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            unreadable++;
        }
        return entries;
    }

    private static bool IsLink(DirectoryInfo dir) => dir.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
