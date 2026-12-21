using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using FilesSave.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace FilesSave.Core.Elevation;

/// <summary>Checks that decide whether the elevated helper may run and whom it may obey.</summary>
public static partial class HelperTrust
{
    public const string HelperExeName = "FilesSave.Helper.exe";
    public const string AppExeName = "FilesSave.exe";

    [GeneratedRegex("^FilesSave-[0-9a-f]{32}$")]
    private static partial Regex PipeNamePattern();

    public static bool IsValidPipeName(string? name) => name is not null && PipeNamePattern().IsMatch(name);

    /// <summary>
    /// True when the folder is under Program Files, which only administrators can change: only then can
    /// the helper trust the app next to it. (Debug builds also run from the build folder.)
    /// </summary>
    public static bool IsProtectedInstallDirectory(string directory)
    {
#if DEBUG
        return true;
#else
        return IsUnderProgramFiles(directory);
#endif
    }

    public static bool IsUnderProgramFiles(string directory)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        return roots.Where(r => !string.IsNullOrEmpty(r))
            .Any(r => PathSafety.IsSameOrUnder(directory, r) && !PathSafety.AreSame(directory, r));
    }

    /// <summary>The app may only use a helper installed next to it in a protected folder.</summary>
    public static string? FindHelper(string appDirectory)
    {
        var helper = Path.Combine(appDirectory, HelperExeName);
        return File.Exists(helper) && IsProtectedInstallDirectory(appDirectory) ? helper : null;
    }

    /// <summary>The helper only obeys FilesSave.exe from its own folder.</summary>
    public static bool IsTrustedApp(string? imagePath, string helperDirectory) =>
        imagePath is not null && PathSafety.AreSame(imagePath, Path.Combine(helperDirectory, AppExeName));

    /// <summary>
    /// The helper's own data folder, next to it under Program Files: administrators and SYSTEM only,
    /// so no program running as the user can read or change the helper's journal.
    /// </summary>
    public static string EnsureSecureDataDirectory(string helperDirectory)
    {
        var data = new DirectoryInfo(Path.Combine(helperDirectory, "data"));
        if (data.Exists && data.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new UnauthorizedAccessException($"{data.FullName} is a link; the helper won't use it.");

        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { admins, system })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
#if DEBUG
        // A debug build runs unelevated from the build folder: keep the folder usable.
        var me = WindowsIdentity.GetCurrent().User;
        if (me is not null)
            security.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
#else
        security.SetOwner(admins);
#endif
        if (data.Exists) data.SetAccessControl(security);
        else data.Create(security);
        return data.FullName;
    }

    public static int ServerProcessId(SafePipeHandle pipe) =>
        GetNamedPipeServerProcessId(pipe, out var pid) ? (int)pid : throw new Win32Exception(Marshal.GetLastWin32Error());

    public static int ClientProcessId(SafePipeHandle pipe) =>
        GetNamedPipeClientProcessId(pipe, out var pid) ? (int)pid : throw new Win32Exception(Marshal.GetLastWin32Error());

    /// <summary>Full path of a process's program file, or null if it can't be read.</summary>
    public static string? ProcessImagePath(int processId)
    {
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(32768);
            int size = buffer.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
