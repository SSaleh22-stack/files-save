using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using static SpaceShift.Core.FileSystem.NativeMethods;

namespace SpaceShift.Core.FileSystem;

/// <summary>
/// NTFS directory junctions: a folder that transparently points to another local folder.
/// Creating one needs no admin rights when you can write to the parent folder.
/// </summary>
public static class Junction
{
    /// <summary>Creates a junction at <paramref name="junctionPath"/> that points to the existing folder <paramref name="targetPath"/>.</summary>
    public static void Create(string junctionPath, string targetPath)
    {
        var link = PathSafety.Normalize(junctionPath);
        var target = PathSafety.Normalize(targetPath);

        if (target.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("A junction can only point to a folder on a local drive.", nameof(targetPath));
        if (!Directory.Exists(target))
            throw new DirectoryNotFoundException($"The junction target doesn't exist: {target}");
        if (Directory.Exists(link) || File.Exists(link))
            throw new IOException($"Something already exists at {link}");

        Directory.CreateDirectory(link);
        try
        {
            var buffer = BuildMountPointBuffer(target);
            using var handle = CreateFileW(
                link, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero,
                OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (handle.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Couldn't open {link} to create the link");
            if (!DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Couldn't create the link at {link}");
        }
        catch
        {
            try { Directory.Delete(link, recursive: false); } catch { /* leave the empty folder */ }
            throw;
        }
    }

    /// <summary>True when the path is a folder link (junction or directory symbolic link).</summary>
    public static bool IsLink(string path)
    {
        var info = new DirectoryInfo(path);
        return info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.LinkTarget is not null;
    }

    /// <summary>The folder a link points to, or null when the path is not a link.</summary>
    public static string? GetTarget(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || !info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        var target = info.LinkTarget;
        if (string.IsNullOrEmpty(target)) return null;
        if (target.StartsWith(@"\??\", StringComparison.Ordinal)) target = target[4..];
        if (!System.IO.Path.IsPathRooted(target))
            target = System.IO.Path.Combine(info.Parent?.FullName ?? string.Empty, target);
        return PathSafety.Normalize(target);
    }

    /// <summary>Removes a link without touching the folder it points to.</summary>
    public static void Delete(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists) return;
        if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException($"{path} is a real folder, not a link. Refusing to delete it.");
        info.Delete(recursive: false);
    }

    private static byte[] BuildMountPointBuffer(string target)
    {
        // REPARSE_DATA_BUFFER for IO_REPARSE_TAG_MOUNT_POINT:
        // ULONG tag; USHORT dataLength; USHORT reserved;
        // USHORT substituteOffset, substituteLength, printOffset, printLength; WCHAR pathBuffer[]
        var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = Encoding.Unicode.GetBytes(target);
        int pathBufferLength = substitute.Length + 2 + print.Length + 2;
        int dataLength = 8 + pathBufferLength;
        var buffer = new byte[8 + dataLength];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..], IO_REPARSE_TAG_MOUNT_POINT);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], (ushort)dataLength);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], (ushort)substitute.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], (ushort)(substitute.Length + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..], (ushort)print.Length);
        substitute.CopyTo(buffer, 16);
        print.CopyTo(buffer, 16 + substitute.Length + 2);
        return buffer;
    }
}
