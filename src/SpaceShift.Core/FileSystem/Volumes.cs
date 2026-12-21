using static SpaceShift.Core.FileSystem.NativeMethods;

namespace SpaceShift.Core.FileSystem;

/// <summary>A drive and its state.</summary>
public sealed record VolumeDetails(
    string Root,
    string? VolumeGuid,
    DriveType DriveType,
    bool IsReady,
    string? Format,
    string? Label,
    long FreeBytes,
    long TotalBytes)
{
    public bool SupportsLinks => Format is "NTFS" or "ReFS";
}

public static class Volumes
{
    /// <summary>Details of the drive that holds <paramref name="path"/> (the path itself need not exist).</summary>
    public static VolumeDetails Get(string path)
    {
        var root = System.IO.Path.GetPathRoot(PathSafety.Normalize(path))
                   ?? throw new ArgumentException($"No drive in {path}", nameof(path));
        if (!root.EndsWith('\\')) root += "\\";

        string? guid = null;
        var buffer = new char[64];
        if (GetVolumeNameForVolumeMountPointW(root, buffer, buffer.Length))
            guid = new string(buffer).TrimEnd('\0');

        var drive = new DriveInfo(root);
        if (!drive.IsReady)
            return new VolumeDetails(root, guid, drive.DriveType, false, null, null, 0, 0);

        return new VolumeDetails(
            root, guid, drive.DriveType, true, drive.DriveFormat, drive.VolumeLabel,
            drive.AvailableFreeSpace, drive.TotalSize);
    }

    /// <summary>True when both paths are on the same volume.</summary>
    public static bool SameVolume(string a, string b)
    {
        var va = Get(a);
        var vb = Get(b);
        if (va.VolumeGuid is not null && vb.VolumeGuid is not null)
            return string.Equals(va.VolumeGuid, vb.VolumeGuid, StringComparison.OrdinalIgnoreCase);
        return string.Equals(va.Root, vb.Root, StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<VolumeDetails> All() =>
        DriveInfo.GetDrives().Select(d => Get(d.Name)).ToList();

    /// <summary>The drive letter a volume (by its \\?\Volume{GUID}\ name) is mounted at now, or null.</summary>
    public static string? RootForVolumeGuid(string volumeGuid)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            var buffer = new char[64];
            if (GetVolumeNameForVolumeMountPointW(drive.Name, buffer, buffer.Length) &&
                string.Equals(new string(buffer).TrimEnd('\0'), volumeGuid, StringComparison.OrdinalIgnoreCase))
                return drive.Name;
        }
        return null;
    }
}
