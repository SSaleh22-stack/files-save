using System.Security.AccessControl;
using System.Security.Cryptography;

namespace FilesSave.Core.FileSystem;

public sealed record CopyStats(long Files, long Directories, long Bytes, int Links, int PermissionWarnings);

public sealed record VerifyResult(bool Ok, long FilesChecked, IReadOnlyList<string> Problems);

/// <summary>Copy, verify and delete whole folder trees. Links inside a tree are recreated or removed, never followed.</summary>
public static class TreeOps
{
    private static readonly EnumerationOptions Shallow = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    private static bool IsLinkEntry(FileSystemInfo entry) =>
        entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;

    /// <summary>
    /// Copies <paramref name="source"/> into <paramref name="target"/> (created if needed), keeping attributes,
    /// timestamps and, when asked, explicit permissions. Reports bytes copied so far.
    /// </summary>
    public static CopyStats Copy(string source, string target, bool preservePermissions, IProgress<long>? progress, CancellationToken ct)
    {
        long files = 0, dirs = 0, bytes = 0;
        int links = 0, permissionWarnings = 0;
        var directoryPairs = new List<(DirectoryInfo Src, string Dst)>();

        var root = new DirectoryInfo(source);
        Directory.CreateDirectory(target);
        directoryPairs.Add((root, target));

        var stack = new Stack<(DirectoryInfo Src, string Dst)>();
        stack.Push((root, target));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (src, dst) = stack.Pop();
            foreach (var entry in src.EnumerateFileSystemInfos("*", Shallow))
            {
                ct.ThrowIfCancellationRequested();
                var dstPath = System.IO.Path.Combine(dst, entry.Name);

                if (IsLinkEntry(entry))
                {
                    RecreateLink(entry, dstPath);
                    links++;
                    continue;
                }

                if (entry is DirectoryInfo dir)
                {
                    Directory.CreateDirectory(dstPath);
                    directoryPairs.Add((dir, dstPath));
                    dirs++;
                    stack.Push((dir, dstPath));
                }
                else if (entry is FileInfo file)
                {
                    // CopyFile keeps attributes, the last-write time and alternate data streams.
                    File.Copy(file.FullName, dstPath, overwrite: false);
                    TrySetFileTimes(file, dstPath);
                    if (preservePermissions && !TryCopyPermissions(file.FullName, dstPath, isDirectory: false))
                        permissionWarnings++;
                    files++;
                    bytes += file.Length;
                    progress?.Report(bytes);
                }
            }
        }

        // Folder times and attributes last, because adding children changes them.
        for (int i = directoryPairs.Count - 1; i >= 0; i--)
        {
            var (src, dst) = directoryPairs[i];
            if (preservePermissions && !TryCopyPermissions(src.FullName, dst, isDirectory: true))
                permissionWarnings++;
            try
            {
                var info = new DirectoryInfo(dst);
                info.CreationTimeUtc = src.CreationTimeUtc;
                info.LastWriteTimeUtc = src.LastWriteTimeUtc;
                info.Attributes = src.Attributes & ~FileAttributes.ReparsePoint;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return new CopyStats(files, dirs, bytes, links, permissionWarnings);
    }

    /// <summary>Checks that every file and folder under <paramref name="source"/> exists in <paramref name="target"/> with the same size (and content, with hashes).</summary>
    public static VerifyResult Verify(string source, string target, bool compareHashes, CancellationToken ct)
    {
        const int maxProblems = 50;
        var problems = new List<string>();
        long checkedFiles = 0;

        var stack = new Stack<(DirectoryInfo Src, string Dst, string Rel)>();
        stack.Push((new DirectoryInfo(source), target, string.Empty));
        while (stack.Count > 0 && problems.Count < maxProblems)
        {
            ct.ThrowIfCancellationRequested();
            var (src, dst, rel) = stack.Pop();
            if (!Directory.Exists(dst))
            {
                problems.Add($"Missing folder: {(rel.Length == 0 ? "(root)" : rel)}");
                continue;
            }
            foreach (var entry in src.EnumerateFileSystemInfos("*", Shallow))
            {
                ct.ThrowIfCancellationRequested();
                var relPath = rel.Length == 0 ? entry.Name : rel + "\\" + entry.Name;
                var dstPath = System.IO.Path.Combine(dst, entry.Name);

                if (IsLinkEntry(entry))
                {
                    var copy = entry is DirectoryInfo ? (FileSystemInfo)new DirectoryInfo(dstPath) : new FileInfo(dstPath);
                    if (!copy.Exists || copy.LinkTarget is null) problems.Add($"Missing link: {relPath}");
                }
                else if (entry is DirectoryInfo dir)
                {
                    stack.Push((dir, dstPath, relPath));
                }
                else if (entry is FileInfo file)
                {
                    var copy = new FileInfo(dstPath);
                    if (!copy.Exists) problems.Add($"Missing file: {relPath}");
                    else if (copy.Length != file.Length) problems.Add($"Size differs: {relPath}");
                    else if (compareHashes && !SameContent(file.FullName, dstPath)) problems.Add($"Content differs: {relPath}");
                    checkedFiles++;
                }
                if (problems.Count >= maxProblems) break;
            }
        }
        return new VerifyResult(problems.Count == 0, checkedFiles, problems);
    }

    /// <summary>
    /// Deletes a folder tree. A link (at the root or inside) is removed as a link, never followed.
    /// Read-only attributes are cleared first.
    /// </summary>
    public static void DeleteTree(string path)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists) return;
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            root.Delete(recursive: false);
            return;
        }
        foreach (var entry in root.EnumerateFileSystemInfos("*", Shallow))
        {
            if (entry is DirectoryInfo dir)
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) dir.Delete(recursive: false);
                else DeleteTree(dir.FullName);
            }
            else
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete();
            }
        }
        if (root.Attributes.HasFlag(FileAttributes.ReadOnly))
            root.Attributes &= ~FileAttributes.ReadOnly;
        root.Delete(recursive: false);
    }

    /// <summary>Number of entries directly inside a folder.</summary>
    public static int CountEntries(string path) => Directory.EnumerateFileSystemEntries(path).Count();

    private static void RecreateLink(FileSystemInfo entry, string dstPath)
    {
        var linkTarget = entry.LinkTarget!;
        if (linkTarget.StartsWith(@"\??\", StringComparison.Ordinal)) linkTarget = linkTarget[4..];

        if (entry is DirectoryInfo)
        {
            bool absoluteLocal = System.IO.Path.IsPathRooted(linkTarget) && !linkTarget.StartsWith(@"\\", StringComparison.Ordinal);
            if (absoluteLocal && Directory.Exists(linkTarget))
                Junction.Create(dstPath, linkTarget);
            else
                Directory.CreateSymbolicLink(dstPath, linkTarget);
        }
        else
        {
            File.CreateSymbolicLink(dstPath, linkTarget);
        }
    }

    private static void TrySetFileTimes(FileInfo source, string dstPath)
    {
        try
        {
            File.SetCreationTimeUtc(dstPath, source.CreationTimeUtc);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Copies the access rules of a file or folder when they were set on it directly (inheritance turned off).
    /// Inherited permissions come from the new parent folder, as they would after any copy.
    /// </summary>
    private static bool TryCopyPermissions(string src, string dst, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                var srcSecurity = new DirectoryInfo(src).GetAccessControl(AccessControlSections.Access);
                if (!srcSecurity.AreAccessRulesProtected) return true;
                var dstSecurity = new DirectorySecurity();
                dstSecurity.SetSecurityDescriptorBinaryForm(srcSecurity.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
                new DirectoryInfo(dst).SetAccessControl(dstSecurity);
            }
            else
            {
                var srcSecurity = new FileInfo(src).GetAccessControl(AccessControlSections.Access);
                if (!srcSecurity.AreAccessRulesProtected) return true;
                var dstSecurity = new FileSecurity();
                dstSecurity.SetSecurityDescriptorBinaryForm(srcSecurity.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
                new FileInfo(dst).SetAccessControl(dstSecurity);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or PrivilegeNotHeldException)
        {
            return false;
        }
    }

    private static bool SameContent(string a, string b)
    {
        static byte[] Hash(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            return SHA256.HashData(stream);
        }
        return Hash(a).AsSpan().SequenceEqual(Hash(b));
    }
}
