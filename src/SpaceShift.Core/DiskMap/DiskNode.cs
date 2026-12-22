namespace SpaceShift.Core.DiskMap;

public enum DiskNodeKind : byte
{
    File,
    Folder,
    /// <summary>Used space no readable file explains: restore points, other accounts, Windows' own records.</summary>
    Hidden,
    /// <summary>Something deleted from the map: it takes space in the Recycle Bin until that is emptied.</summary>
    Recycled,
}

/// <summary>A file or folder on a scanned drive. There can be a million of these, so they hold only what the map needs.</summary>
public sealed class DiskNode
{
    private static readonly DiskNode[] None = [];

    internal DiskNode(DiskNode? parent, string name, DiskNodeKind kind)
    {
        Parent = parent;
        Name = name;
        Kind = kind;
    }

    public DiskNode? Parent { get; }

    /// <summary>The file or folder name; for the top, the drive ("C:\").</summary>
    public string Name { get; }

    public DiskNodeKind Kind { get; }

    /// <summary>Space taken on the disk. A file with several names (a hard link) counts once.</summary>
    public long Bytes { get; internal set; }

    /// <summary>What the file says its size is. Cloud-only and compressed files take less on the disk.</summary>
    public long Length { get; internal set; }

    /// <summary>Files in this folder and everything below it; 1 for a file.</summary>
    public int Files { get; internal set; }

    /// <summary>Windows refused to list this folder.</summary>
    public bool IsUnreadable { get; internal set; }

    /// <summary>The same file is already counted under another name.</summary>
    public bool IsCountedElsewhere { get; internal set; }

    /// <summary>Biggest first.</summary>
    public IReadOnlyList<DiskNode> Children => Items;

    internal DiskNode[] Items { get; set; } = None;

    internal long FileId { get; set; }

    public bool IsFolder => Kind == DiskNodeKind.Folder;

    public string Path
    {
        get
        {
            if (Parent is null) return Name;
            var parts = new Stack<string>();
            var node = this;
            for (; node.Parent is not null; node = node.Parent) parts.Push(node.Name);
            return node.Name.TrimEnd('\\') + "\\" + string.Join('\\', parts);
        }
    }

    public bool IsSameOrUnder(DiskNode folder)
    {
        for (var node = this; node is not null; node = node.Parent)
            if (ReferenceEquals(node, folder)) return true;
        return false;
    }

    public override string ToString() => $"{Path} ({Bytes:N0})";
}

/// <summary>All files with one extension. The extension is lower-case with its dot, or empty for files without one.</summary>
public sealed record FileTypeTotal(string Extension, long Bytes, long Files);
