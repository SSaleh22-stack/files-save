using System.Security.AccessControl;
using System.Security.Principal;

namespace SpaceShift.Core.FileSystem;

/// <summary>
/// Folders moved out of Program Files and ProgramData go into "&lt;drive&gt;:\Program Files (Moved)", a folder only
/// administrators can change, like Program Files itself. Without it, other users could rename or replace a folder
/// on the way to the moved program (a drive root usually lets every user change its folders) and have the link in
/// Program Files lead to their own files.
/// </summary>
public static class ProtectedContainer
{
    public const string FolderName = "Program Files (Moved)";

    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    private static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    private static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);

    public static string PathFor(string driveRoot) =>
        Path.Combine(driveRoot.Length == 2 ? driveRoot + "\\" : driveRoot, FolderName);

    /// <summary>True for folders under Program Files, Program Files (x86) and ProgramData, which only administrators change.</summary>
    public static bool IsSystemLocation(string path)
    {
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                     Environment.SpecialFolder.CommonApplicationData,
                 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(root) && PathSafety.IsSameOrUnder(path, root)) return true;
        }
        return false;
    }

    /// <summary>
    /// Creates the container (administrators and SYSTEM: full control; users: read and run) or checks that the
    /// existing one is a real folder only administrators can change. Needs administrator rights to create it.
    /// </summary>
    public static string EnsureSecure(string driveRoot)
    {
        var path = PathFor(driveRoot);
        var info = new DirectoryInfo(path);
        if (info.Exists)
        {
            if (IsAdminOnly(info, out var why)) return path;
            // Someone else made it first. An empty one is simply removed and made again properly.
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.EnumerateFileSystemInfos().Any())
                throw new UnauthorizedAccessException($"{path} can be changed by other users ({why}). Delete or fix it, then try again.");
            info.Delete();
            info.Refresh();
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        security.SetOwner(Admins);
        info.Create(security);
        // Create() does nothing if the folder appeared in the meantime: check what is there now.
        info.Refresh();
        if (!IsAdminOnly(info, out var after))
            throw new UnauthorizedAccessException($"{path} can be changed by other users ({after}).");
        return path;
    }

    /// <summary>
    /// The first folder in the tree (the folder itself included, links not followed) that someone other than
    /// administrators can change, or null when only administrators can change any of it. Moving a tree with
    /// administrator rights is only safe when nobody else can change it during the move.
    /// </summary>
    public static string? FirstChangeableByOthers(string folder, CancellationToken ct = default)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(folder));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            if (!IsAdminOnly(dir, out _, allowDeleting: true)) return dir.FullName;
            foreach (var child in dir.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                if (!child.Attributes.HasFlag(FileAttributes.ReparsePoint)) pending.Push(child);
            }
        }
        return null;
    }

    /// <summary>
    /// True when the folder is a real folder (not a link), owned by administrators, SYSTEM or TrustedInstaller,
    /// and no one else may write to it, delete it or change its permissions.
    /// </summary>
    /// <param name="allowDeleting">Accept rules that only let others delete (not create or change) things:
    /// enough for a folder being moved, where nobody may put anything in, but not for folders the helper trusts.</param>
    public static bool IsAdminOnly(DirectoryInfo folder, out string why, bool allowDeleting = false)
    {
        why = string.Empty;
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            why = "it is a link";
            return false;
        }
        var security = folder.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is null || !IsTrusted(owner))
        {
            why = $"its owner is {Name(owner)}";
            return false;
        }
        var dangerous = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes;
        if (!allowDeleting) dangerous |= FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            if (rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)) continue; // applies to children only
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (IsTrusted(sid) || sid == CreatorOwner) continue;
            if ((rule.FileSystemRights & dangerous) != 0)
            {
                why = $"{Name(sid)} may change it";
                return false;
            }
        }
        return true;
    }

    private static bool IsTrusted(SecurityIdentifier sid) => sid == Admins || sid == System || sid == TrustedInstaller;

    private static string Name(SecurityIdentifier? sid)
    {
        if (sid is null) return "unknown";
        try { return sid.Translate(typeof(NTAccount)).Value; }
        catch (IdentityNotMappedException) { return sid.Value; }
    }
}
