using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SpaceShift.Core.FileSystem;

/// <summary>
/// Holds a folder open so it can't be renamed, deleted or swapped for a link while files inside it are handled,
/// after checking that it is a real folder at exactly the path asked for (no link anywhere in the path).
/// </summary>
public sealed class PinnedDirectory : IDisposable
{
    private readonly SafeFileHandle _handle;

    public string Path { get; }

    private PinnedDirectory(SafeFileHandle handle, string path)
    {
        _handle = handle;
        Path = path;
    }

    /// <summary>Opens and checks <paramref name="path"/>. Throws when it is a link or the path leads somewhere else.</summary>
    public static PinnedDirectory Open(string path)
    {
        var normalized = PathSafety.Normalize(path);
        var handle = SafePaths.OpenNoFollow(normalized, directory: true, shareDelete: false);
        try
        {
            if (!SafePaths.GetInfo(handle, out var attributes)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"{normalized} is a link; stopped for safety.");
            if ((attributes & FileAttributes.Directory) == 0)
                throw new IOException($"{normalized} isn't a folder.");
            var final = SafePaths.FinalPath(handle);
            var expected = SafePaths.LongPath(normalized);
            if (final is null || !PathSafety.AreSame(final, expected))
                throw new IOException($"{normalized} leads to {final ?? "an unknown place"} through a link; stopped for safety.");
            return new PinnedDirectory(handle, normalized);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public void Dispose() => _handle.Dispose();
}

/// <summary>Native file operations that never follow links.</summary>
public static class SafePaths
{
    private const uint FILE_LIST_DIRECTORY = 0x1;
    private const uint FILE_READ_ATTRIBUTES = 0x80;
    private const uint SYNCHRONIZE = 0x100000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, FILE_SHARE_DELETE = 4;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000, FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint COPY_FILE_FAIL_IF_EXISTS = 0x1, COPY_FILE_COPY_SYMLINK = 0x800;

    internal static SafeFileHandle OpenNoFollow(string path, bool directory, bool shareDelete)
    {
        uint share = FILE_SHARE_READ | FILE_SHARE_WRITE | (shareDelete ? FILE_SHARE_DELETE : 0);
        uint flags = FILE_FLAG_OPEN_REPARSE_POINT | (directory ? FILE_FLAG_BACKUP_SEMANTICS : 0);
        // List access matters: Windows only enforces the share mode (no delete, so no rename) against handles
        // that ask for data access, not for handles that only read attributes.
        uint access = FILE_READ_ATTRIBUTES | SYNCHRONIZE | (directory ? FILE_LIST_DIRECTORY : 0);
        var handle = CreateFileW(path, access, share, IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw error is 2 or 3
                ? new DirectoryNotFoundException($"{path} was not found.")
                : new IOException($"{path} couldn't be opened: {new Win32Exception(error).Message}", new Win32Exception(error));
        }
        return handle;
    }

    internal static bool GetInfo(SafeFileHandle handle, out FileAttributes attributes)
    {
        var ok = GetFileInformationByHandle(handle, out var info);
        attributes = (FileAttributes)info.FileAttributes;
        return ok;
    }

    /// <summary>The real path behind an open handle (links resolved), without the \\?\ prefix.</summary>
    internal static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(1024);
        uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length > buffer.Capacity)
        {
            buffer = new StringBuilder((int)length + 1);
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0) return null;
        var path = buffer.ToString(0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + path[8..];
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path[4..];
        return path;
    }

    /// <summary>The real path of an existing file or folder, links resolved, or null.</summary>
    public static string? FinalPath(string path)
    {
        try
        {
            using var handle = CreateFileW(PathSafety.Normalize(path), FILE_READ_ATTRIBUTES | SYNCHRONIZE,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            return handle.IsInvalid ? null : FinalPath(handle);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Expands 8.3 short names (PROGRA~1) so paths compare with what Windows reports.</summary>
    internal static string LongPath(string path)
    {
        var buffer = new StringBuilder(1024);
        uint length = GetLongPathNameW(path, buffer, (uint)buffer.Capacity);
        if (length > buffer.Capacity)
        {
            buffer = new StringBuilder((int)length + 1);
            length = GetLongPathNameW(path, buffer, (uint)buffer.Capacity);
        }
        return length == 0 ? path : buffer.ToString(0, (int)length);
    }

    /// <summary>The first folder along <paramref name="path"/> (from the drive root) that is a link, or null.</summary>
    public static string? FirstLinkInPath(string path)
    {
        var full = PathSafety.Normalize(path);
        var root = System.IO.Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        foreach (var part in full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = System.IO.Path.Combine(current, part);
            var info = new DirectoryInfo(current);
            if (!info.Exists && !File.Exists(current)) return null; // the rest doesn't exist yet
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return current;
        }
        return null;
    }

    /// <summary>Copies one file, keeping attributes and streams; a symbolic link is copied as a link, never followed.</summary>
    public static void CopyFileNoFollow(string source, string target)
    {
        int cancel = 0;
        if (!CopyFileExW(source, target, IntPtr.Zero, IntPtr.Zero, ref cancel, COPY_FILE_FAIL_IF_EXISTS | COPY_FILE_COPY_SYMLINK))
        {
            int error = Marshal.GetLastWin32Error();
            throw error == 5
                ? new UnauthorizedAccessException($"Access to {source} is denied.")
                : new IOException($"Copying {source} failed: {new Win32Exception(error).Message}", new Win32Exception(error));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out BY_HANDLE_FILE_INFORMATION info);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint length);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CopyFileExW(string source, string target, IntPtr progress, IntPtr data, ref int cancel, uint flags);
}
