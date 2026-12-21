using System.Security.AccessControl;
using System.Security.Cryptography;

namespace SpaceShift.Core.FileSystem;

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
    /// timestamps and, when asked, permissions: the target folder gets the source folder's effective permissions
    /// (inherited ones included, made its own), so the copy is no more open than the original was, whatever the
    /// target drive allows. Every folder is held open while it is copied, so nothing can be swapped for a link.
    /// </summary>
    public static CopyStats Copy(string source, string target, bool preservePermissions, IProgress<long>? progress, CancellationToken ct)
    {
        var stats = new CopyCounter();
        CreateTargetRoot(source, target, preservePermissions);
        CopyDirectory(PathSafety.Normalize(source), PathSafety.Normalize(target), isRoot: true, preservePermissions, progress, stats, ct);
        return new CopyStats(stats.Files, stats.Directories, stats.Bytes, stats.Links, stats.PermissionWarnings);
    }

    private sealed class CopyCounter
    {
        public long Files, Directories, Bytes;
        public int Links, PermissionWarnings;
    }

    private static void CreateTargetRoot(string source, string target, bool preservePermissions)
    {
        var dst = new DirectoryInfo(target);
        if (!preservePermissions)
        {
            dst.Create();
            return;
        }
        var security = EffectivePermissions(source);
        if (dst.Exists) dst.SetAccessControl(security);
        else dst.Create(security);
    }

    /// <summary>The folder's permissions as they apply now, inherited rules turned into its own.</summary>
    internal static DirectorySecurity EffectivePermissions(string folder)
    {
        var source = new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access);
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorBinaryForm(source.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        return security;
    }

    private static void CopyDirectory(string src, string dst, bool isRoot, bool preservePermissions,
        IProgress<long>? progress, CopyCounter stats, CancellationToken ct)
    {
        using var srcPin = PinnedDirectory.Open(src);
        using var dstPin = PinnedDirectory.Open(dst);
        var srcInfo = new DirectoryInfo(src);
        foreach (var entry in srcInfo.EnumerateFileSystemInfos("*", Shallow))
        {
            ct.ThrowIfCancellationRequested();
            var dstPath = System.IO.Path.Combine(dst, entry.Name);

            if (IsLinkEntry(entry))
            {
                RecreateLink(entry, dstPath);
                stats.Links++;
                continue;
            }

            if (entry is DirectoryInfo)
            {
                Directory.CreateDirectory(dstPath);
                stats.Directories++;
                CopyDirectory(entry.FullName, dstPath, isRoot: false, preservePermissions, progress, stats, ct);
            }
            else if (entry is FileInfo file)
            {
                // CopyFileEx keeps attributes, the last-write time and alternate data streams, and copies a
                // symbolic link as a link instead of reading what it points to.
                SafePaths.CopyFileNoFollow(file.FullName, dstPath);
                TrySetFileTimes(file, dstPath);
                if (preservePermissions && !TryCopyPermissions(file.FullName, dstPath, isDirectory: false))
                    stats.PermissionWarnings++;
                stats.Files++;
                stats.Bytes += file.Length;
                progress?.Report(stats.Bytes);
            }
        }

        // Folder permissions, times and attributes last, because adding children changes them.
        if (preservePermissions && !isRoot && !TryCopyPermissions(src, dst, isDirectory: true))
            stats.PermissionWarnings++;
        try
        {
            var info = new DirectoryInfo(dst);
            info.CreationTimeUtc = srcInfo.CreationTimeUtc;
            info.LastWriteTimeUtc = srcInfo.LastWriteTimeUtc;
            info.Attributes = srcInfo.Attributes & ~FileAttributes.ReparsePoint;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Checks that every file and folder under <paramref name="source"/> exists in <paramref name="target"/> with the same size (and content, with hashes).</summary>
    public static VerifyResult Verify(string source, string target, bool compareHashes, CancellationToken ct)
    {
        var problems = new List<string>();
        long checkedFiles = 0;
        VerifyDirectory(PathSafety.Normalize(source), PathSafety.Normalize(target), string.Empty, compareHashes, problems, ref checkedFiles, ct);
        return new VerifyResult(problems.Count == 0, checkedFiles, problems);
    }

    private static void VerifyDirectory(string src, string dst, string rel, bool compareHashes, List<string> problems,
        ref long checkedFiles, CancellationToken ct)
    {
        const int maxProblems = 50;
        if (!Directory.Exists(dst))
        {
            problems.Add($"Missing folder: {(rel.Length == 0 ? "(root)" : rel)}");
            return;
        }
        using var srcPin = PinnedDirectory.Open(src);
        using var dstPin = PinnedDirectory.Open(dst);
        foreach (var entry in new DirectoryInfo(src).EnumerateFileSystemInfos("*", Shallow))
        {
            ct.ThrowIfCancellationRequested();
            if (problems.Count >= maxProblems) return;
            var relPath = rel.Length == 0 ? entry.Name : rel + "\\" + entry.Name;
            var dstPath = System.IO.Path.Combine(dst, entry.Name);

            if (IsLinkEntry(entry))
            {
                var copy = entry is DirectoryInfo ? (FileSystemInfo)new DirectoryInfo(dstPath) : new FileInfo(dstPath);
                if (!copy.Exists || copy.LinkTarget is null) problems.Add($"Missing link: {relPath}");
            }
            else if (entry is DirectoryInfo)
            {
                VerifyDirectory(entry.FullName, dstPath, relPath, compareHashes, problems, ref checkedFiles, ct);
            }
            else if (entry is FileInfo file)
            {
                var copy = new FileInfo(dstPath);
                if (!copy.Exists) problems.Add($"Missing file: {relPath}");
                else if (copy.Length != file.Length) problems.Add($"Size differs: {relPath}");
                else if (compareHashes && !SameContent(file.FullName, dstPath)) problems.Add($"Content differs: {relPath}");
                checkedFiles++;
            }
        }
    }

    /// <summary>
    /// Deletes a folder tree. A link (at the root or inside) is removed as a link, never followed. Each folder is
    /// held open while its contents are deleted, and a folder reached through a link in its path is refused.
    /// Read-only attributes are cleared first.
    /// </summary>
    public static void DeleteTree(string path)
    {
        var normalized = PathSafety.Normalize(path);
        var root = new DirectoryInfo(normalized);
        if (!root.Exists) return;
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            root.Delete(recursive: false);
            return;
        }
        using (PinnedDirectory.Open(normalized))
        {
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
    /// Copies the access rules set on a file or folder itself: all of them when inheritance is turned off, or
    /// its own rules added to what it inherits from the copy's parent (which carries the original's permissions).
    /// </summary>
    private static bool TryCopyPermissions(string src, string dst, bool isDirectory)
    {
        try
        {
            FileSystemSecurity srcSecurity = isDirectory
                ? new DirectoryInfo(src).GetAccessControl(AccessControlSections.Access)
                : new FileInfo(src).GetAccessControl(AccessControlSections.Access);
            FileSystemSecurity dstSecurity;
            if (srcSecurity.AreAccessRulesProtected)
            {
                dstSecurity = isDirectory ? new DirectorySecurity() : new FileSecurity();
                dstSecurity.SetSecurityDescriptorBinaryForm(srcSecurity.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            }
            else
            {
                var own = srcSecurity.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(System.Security.Principal.SecurityIdentifier))
                    .Cast<FileSystemAccessRule>().ToList();
                if (own.Count == 0) return true;
                dstSecurity = isDirectory
                    ? new DirectoryInfo(dst).GetAccessControl(AccessControlSections.Access)
                    : new FileInfo(dst).GetAccessControl(AccessControlSections.Access);
                foreach (var rule in own) dstSecurity.AddAccessRule(rule);
            }
            if (isDirectory) new DirectoryInfo(dst).SetAccessControl((DirectorySecurity)dstSecurity);
            else new FileInfo(dst).SetAccessControl((FileSecurity)dstSecurity);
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
