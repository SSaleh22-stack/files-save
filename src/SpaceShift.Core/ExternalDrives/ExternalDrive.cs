using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SpaceShift.Core.FileSystem;

namespace SpaceShift.Core.ExternalDrives;

public enum DriveConnection { Usb, FireWire, MemoryCard }

/// <summary>A drive outside the PC: a USB stick, a USB hard disk or SSD, or a memory card.</summary>
public sealed record ExternalDrive
{
    /// <summary>"E:\".</summary>
    public required string Root { get; init; }
    /// <summary>\\?\Volume{GUID}\, which stays the same when the drive letter changes.</summary>
    public required string VolumeGuid { get; init; }
    public required DriveConnection Connection { get; init; }
    /// <summary>The name the maker gave the device ("SanDisk 3.2Gen1"), or null.</summary>
    public string? Product { get; init; }
    /// <summary>False when Windows sees the drive but can't read it: not formatted, damaged, locked, or another system's format.</summary>
    public bool IsReadable { get; init; }
    public bool IsWriteProtected { get; init; }
    public string? Format { get; init; }
    public string? Label { get; init; }
    public long FreeBytes { get; init; }
    public long TotalBytes { get; init; }
    /// <summary>Size of the whole device, which can hold more than this one drive letter.</summary>
    public long DeviceBytes { get; init; }
    /// <summary>
    /// Tells this drive, with what is on it now, from any other. Checked again right before erasing, so a drive
    /// swapped in the meantime is never erased by mistake.
    /// </summary>
    public required string Identity { get; init; }

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
}

/// <summary>Finds external drives. Read-only, and needs no administrator rights.</summary>
public static class ExternalDriveFinder
{
    /// <summary>Every connected external drive. Card readers without a card are left out.</summary>
    public static IReadOnlyList<ExternalDrive> List() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable)
            .Select(d => Inspect(d.Name))
            .OfType<ExternalDrive>()
            .OrderBy(d => d.Root, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The external drive at <paramref name="path"/>'s letter, or null when there is none or it isn't external.</summary>
    public static ExternalDrive? Get(string path)
    {
        if (path.Length == 0 || !char.IsAsciiLetter(path[0]) || (path.Length > 1 && path[1] != ':')) return null;
        return Inspect(char.ToUpperInvariant(path[0]) + ":\\");
    }

    private static ExternalDrive? Inspect(string root)
    {
        try
        {
            using var handle = OpenDevice(root);
            if (handle is null) return null;
            if (DescribeDevice(handle) is not { } device) return null;
            if (ConnectionOf(device.BusType, device.RemovableMedia) is not { } connection) return null;
            // Never the disk Windows runs from, however it is connected (Windows on a USB disk).
            if (DiskNumber(handle) is not { } disk || disk == SystemDiskNumber()) return null;
            if (Query(handle, IOCTL_STORAGE_CHECK_VERIFY2, [], 0) is null && Marshal.GetLastWin32Error() is ERROR_NOT_READY or ERROR_NO_MEDIA) return null;

            var volume = Volumes.Get(root);
            if (volume.VolumeGuid is null) return null;
            bool writeProtected = Query(handle, IOCTL_DISK_IS_WRITABLE, [], 0) is null && Marshal.GetLastWin32Error() == ERROR_WRITE_PROTECT;
            long deviceBytes = Query(handle, IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, [], 256) is { Length: >= 32 } geometry
                ? BinaryPrimitives.ReadInt64LittleEndian(geometry.AsSpan(24)) : 0;
            uint volumeSerial = 0;
            if (volume.IsReady && GetVolumeInformationW(root, null, 0, out uint serial, out _, out _, null, 0)) volumeSerial = serial;

            return new ExternalDrive
            {
                Root = root,
                VolumeGuid = volume.VolumeGuid,
                Connection = connection,
                Product = device.Product,
                IsReadable = volume.IsReady && volume.TotalBytes > 0,
                IsWriteProtected = writeProtected,
                Format = volume.Format,
                Label = volume.Label,
                FreeBytes = volume.FreeBytes,
                TotalBytes = volume.TotalBytes,
                DeviceBytes = deviceBytes,
                Identity = string.Join('|', volume.VolumeGuid, device.Product, device.Serial, deviceBytes, volumeSerial.ToString("X8")),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // Unplugged while we were looking.
        }
    }

    /// <summary>Only connections that are always outside the PC count: a drive wrongly called external could be erased.</summary>
    internal static DriveConnection? ConnectionOf(int busType, bool removableMedia) => busType switch
    {
        BusTypeUsb => DriveConnection.Usb,
        BusType1394 => DriveConnection.FireWire,
        BusTypeSd => DriveConnection.MemoryCard,
        BusTypeMmc when removableMedia => DriveConnection.MemoryCard, // Otherwise a tablet's built-in storage.
        _ => null,
    };

    internal sealed record Device(int BusType, bool RemovableMedia, string? Product, string? Serial);

    /// <summary>Reads a STORAGE_DEVICE_DESCRIPTOR.</summary>
    internal static Device? ParseDescriptor(byte[] data)
    {
        if (data.Length < 32) return null;
        string? Text(int field)
        {
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(field));
            if (offset == 0 || offset >= data.Length) return null;
            int end = Array.IndexOf(data, (byte)0, (int)offset);
            if (end < 0) end = data.Length;
            var text = new string(Encoding.ASCII.GetString(data, (int)offset, end - (int)offset).Where(c => !char.IsControl(c)).ToArray()).Trim();
            return text.Length == 0 ? null : text;
        }
        // Many devices give "USB" or "Generic" as their maker, which says nothing.
        var product = string.Join(' ', new[] { Text(12), Text(16) }.Where(t => t is not (null or "USB" or "Generic")));
        return new Device(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28)), data[10] != 0, product.Length == 0 ? null : product, Text(24));
    }

    private static Device? DescribeDevice(SafeFileHandle handle) =>
        // STORAGE_PROPERTY_QUERY { StorageDeviceProperty, PropertyStandardQuery }
        Query(handle, IOCTL_STORAGE_QUERY_PROPERTY, new byte[12], 1024) is { } data ? ParseDescriptor(data) : null;

    /// <summary>The physical disk's number, or null for a volume that isn't on exactly one disk.</summary>
    private static int? DiskNumber(SafeFileHandle handle) =>
        Query(handle, IOCTL_STORAGE_GET_DEVICE_NUMBER, [], 12) is { Length: 12 } data ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) : null;

    private static int? SystemDiskNumber()
    {
        using var handle = OpenDevice(Path.GetPathRoot(Environment.SystemDirectory)!);
        return handle is null ? null : DiskNumber(handle);
    }

    /// <summary>Opens the device for questions only: no read or write access.</summary>
    private static SafeFileHandle? OpenDevice(string root)
    {
        var handle = NativeMethods.CreateFileW(@"\\.\" + root.TrimEnd('\\'), 0, NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        return null;
    }

    private static byte[]? Query(SafeFileHandle handle, uint code, byte[] input, int outputSize)
    {
        var output = new byte[outputSize];
        return DeviceIoControl(handle, code, input, input.Length, output, outputSize, out int returned, IntPtr.Zero) ? output[..returned] : null;
    }

    private const int BusType1394 = 4, BusTypeUsb = 7, BusTypeSd = 12, BusTypeMmc = 13;
    private const int ERROR_WRITE_PROTECT = 19, ERROR_NOT_READY = 21, ERROR_NO_MEDIA = 1112;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400, IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x2D1080, IOCTL_STORAGE_CHECK_VERIFY2 = 0x2D0800,
        IOCTL_DISK_GET_DRIVE_GEOMETRY_EX = 0x700A0, IOCTL_DISK_IS_WRITABLE = 0x70024;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(string root, char[]? name, int nameSize, out uint serial,
        out uint maxComponent, out uint flags, char[]? format, int formatSize);
}
