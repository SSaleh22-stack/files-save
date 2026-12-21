namespace SpaceShift.Core.Sizing;

/// <summary>Bytes, file and folder counts of a folder tree.</summary>
public sealed record FolderSize(long Bytes, long Files, long Directories, int Inaccessible);

/// <summary>
/// Measures folders. If the folder itself is a link, what it points to is measured;
/// links inside the tree are skipped so nothing is counted twice.
/// </summary>
public static class FolderSizer
{
    private static readonly EnumerationOptions Shallow = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
    };

    public static FolderSize Measure(string path, CancellationToken ct = default)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists) return new FolderSize(0, 0, 0, 0);

        long bytes = 0, files = 0, dirs = 0;
        int inaccessible = 0;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = stack.Pop();
            try
            {
                foreach (var entry in current.EnumerateFileSystemInfos("*", Shallow))
                {
                    if (entry is FileInfo file)
                    {
                        bytes += file.Length;
                        files++;
                    }
                    else if (entry is DirectoryInfo dir)
                    {
                        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint) && dir.LinkTarget is not null) continue;
                        dirs++;
                        stack.Push(dir);
                    }
                }
            }
            catch (UnauthorizedAccessException) { inaccessible++; }
            catch (IOException) { inaccessible++; }
        }
        return new FolderSize(bytes, files, dirs, inaccessible);
    }

    public static Task<FolderSize> MeasureAsync(string path, CancellationToken ct = default) =>
        Task.Run(() => Measure(path, ct), ct);
}
