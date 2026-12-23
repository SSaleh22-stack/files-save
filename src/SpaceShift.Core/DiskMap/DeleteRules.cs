using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.DiskMap;

/// <summary>Why something on the disk map can't be deleted from there.</summary>
public enum DeleteBlock
{
    None,
    /// <summary>Windows, a whole drive, or a folder the PC or an account needs.</summary>
    System,
    /// <summary>Desktop, Documents and the like, or a folder that holds one of them.</summary>
    UserFolder,
    /// <summary>In Program Files: apps are uninstalled, not deleted.</summary>
    Program,
    /// <summary>A folder SpaceShift moved; a link elsewhere points at it.</summary>
    Moved,
    SpaceShift,
    /// <summary>Phone Link shows a phone's files here: deleting one deletes it on the phone.</summary>
    Phone,
    /// <summary>A name Windows' own tools would misread as another file.</summary>
    OddName,
    /// <summary>Not what was scanned any more.</summary>
    Changed,
    /// <summary>The drive has no Recycle Bin.</summary>
    NoRecycleBin,
    /// <summary>Bigger than the Recycle Bin.</summary>
    TooBig,
}

[Flags]
public enum DeleteWarnings
{
    None = 0,
    /// <summary>In OneDrive: it also goes from the cloud and other devices.</summary>
    Cloud = 1,
    /// <summary>An app keeps its data here.</summary>
    AppData = 2,
    /// <summary>The Recycle Bin is nearly full: Windows removes its oldest things to make room.</summary>
    MakesRoom = 4,
}

/// <summary>Decides what may be deleted from the disk map. When in doubt the answer is no.</summary>
public static class DeleteRules
{
    /// <summary>Everything that can be known without a look at the Recycle Bin.</summary>
    public static DeleteBlock FindBlock(DiskNode node, OperationJournal journal, IKnownFolderApi? folders = null, string? appDirectory = null)
    {
        if (node.Parent is null || node.Kind is not (DiskNodeKind.File or DiskNodeKind.Folder)) return DeleteBlock.System;
        return FindBlock(node.Path, node.IsFolder, journal, folders, appDirectory);
    }

    /// <param name="afterUninstall">What an uninstalled app left behind: folders in Program Files are allowed.</param>
    /// <param name="exceptMove">A move of the uninstalled app itself, whose folder may go.</param>
    internal static DeleteBlock FindBlock(string path, bool isFolder, OperationJournal journal, IKnownFolderApi? folders, string? appDirectory,
        bool afterUninstall = false, long? exceptMove = null)
    {
        // "name." and "name " mean "name" to most of Windows, and %TEMP% is a legal file name.
        if (Path.GetFullPath(path) != path || Environment.ExpandEnvironmentVariables(path) != path) return DeleteBlock.OddName;

        bool Holds(string? other) => !string.IsNullOrEmpty(other) && PathSafety.IsSameOrUnder(other, path);
        bool IsIn(string? other) => !string.IsNullOrEmpty(other) && PathSafety.IsSameOrUnder(path, other);

        var app = appDirectory ?? AppContext.BaseDirectory;
        if (Holds(app) || IsIn(app) || Holds(AppDataFolder.Path) || IsIn(AppDataFolder.Path)) return DeleteBlock.SpaceShift;

        foreach (var op in journal.List(100_000))
        {
            if (op.Kind is not (OperationKind.Move or OperationKind.MoveStoreApp) || op.Id == exceptMove
                || op.State is OperationState.BroughtBack or OperationState.RolledBack or OperationState.Rejected or OperationState.Removed) continue;
            // A Store app move names only the drive; Windows keeps the app in WindowsApps there.
            var target = op.Kind == OperationKind.MoveStoreApp ? Path.Combine(op.Target, "WindowsApps") : op.Target;
            if (Holds(target) || IsIn(target) || Holds(op.Source)) return DeleteBlock.Moved;
        }

        folders ??= new WindowsKnownFolders();
        if (Enum.GetValues<UserFolder>().Any(f => Holds(folders.GetPath(f)))) return DeleteBlock.UserFolder;
        if (CloudFolders().Any(Holds)) return DeleteBlock.UserFolder;

        var phone = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CrossDevice");
        if (Holds(phone) || IsIn(phone)) return DeleteBlock.Phone;

        if (PathSafety.IsProtected(path, out _)) return DeleteBlock.System;
        if (!afterUninstall && (IsIn(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || IsIn(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))))
            return DeleteBlock.Program;

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex is FileNotFoundException or DirectoryNotFoundException ? DeleteBlock.Changed : DeleteBlock.System;
        }
        // pagefile.sys, hiberfil.sys, the boot files.
        if (Path.GetDirectoryName(path) == Path.GetPathRoot(path) && attributes.HasFlag(FileAttributes.System)) return DeleteBlock.System;
        if (attributes.HasFlag(FileAttributes.Directory) != isFolder) return DeleteBlock.Changed;
        if (isFolder && Junction.IsLink(path)) return DeleteBlock.Changed; // It was a real folder when it was scanned.
        return DeleteBlock.None;
    }

    /// <summary>Whether the Recycle Bin can take it.</summary>
    public static DeleteBlock FindBlock(DiskNode node, RecycleBinSpace bin) =>
        bin.Capacity <= 0 ? DeleteBlock.NoRecycleBin : bin.CanTake(Math.Max(node.Length, node.Bytes)) ? DeleteBlock.None : DeleteBlock.TooBig;

    public static DeleteWarnings FindWarnings(DiskNode node, RecycleBinSpace bin)
    {
        var path = node.Path;
        var warnings = DeleteWarnings.None;
        if (CloudFolders().Any(c => PathSafety.IsSameOrUnder(path, c))) warnings |= DeleteWarnings.Cloud;
        var appData = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        if (!string.IsNullOrEmpty(appData) && PathSafety.IsSameOrUnder(path, appData) && !PathSafety.IsSameOrUnder(path, Path.GetTempPath())
            || PathSafety.IsSameOrUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))) warnings |= DeleteWarnings.AppData;
        if (bin.MustMakeRoom(Math.Max(node.Length, node.Bytes))) warnings |= DeleteWarnings.MakesRoom;
        return warnings;
    }

    private static IEnumerable<string> CloudFolders() =>
        new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable)
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p)).Select(p => p!).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Moves a recycled item on the map into the drive's Recycle Bin, where it still takes space until that is emptied.
    /// Lists are replaced, never changed in place, because the map may be drawing from them.
    /// </summary>
    public static DiskNode MarkRecycled(DiskNode node)
    {
        var parent = node.Parent ?? throw new ArgumentException("The drive itself can't be recycled.", nameof(node));
        var top = parent;
        while (top.Parent is not null) top = top.Parent;

        parent.Items = parent.Items.Where(i => !ReferenceEquals(i, node)).ToArray();
        Add(parent, -node.Bytes, -node.Length, -node.Files);

        var bin = top.Items.FirstOrDefault(i => i.IsFolder && i.Name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase));
        if (bin is null) top.Items = [.. top.Items, bin = new DiskNode(top, "$Recycle.Bin", DiskNodeKind.Folder)];
        var recycled = new DiskNode(bin, node.Name, DiskNodeKind.Recycled) { Bytes = node.Bytes, Length = node.Length, Files = node.Files };
        bin.Items = [.. bin.Items, recycled];
        Add(bin, node.Bytes, node.Length, node.Files);
        return recycled;

        static void Add(DiskNode from, long bytes, long length, int files)
        {
            for (var folder = from; folder is not null; folder = folder.Parent)
            {
                folder.Bytes += bytes;
                folder.Length += length;
                folder.Files += files;
                folder.Items = DiskScanner.Sorted([.. folder.Items]);
            }
        }
    }
}
