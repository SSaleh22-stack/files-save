using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpaceShift.Core.FileSystem;

/// <summary>How much a drive's Recycle Bin may hold and holds now. No capacity means things there can't be recycled.</summary>
public readonly record struct RecycleBinSpace(long Capacity, long Used)
{
    public static readonly RecycleBinSpace None = new(0, 0);

    /// <summary>
    /// Windows deletes a file that is bigger than the Recycle Bin for good, without a word, so this is checked first.
    /// A little is kept in hand because Windows counts whole clusters.
    /// </summary>
    public bool CanTake(long bytes) => Capacity > 0 && bytes <= Capacity - Capacity / 20;

    /// <summary>Windows removes the oldest things from the Recycle Bin to make room.</summary>
    public bool MustMakeRoom(long bytes) => CanTake(bytes) && Used + bytes > Capacity;

    public static RecycleBinSpace Of(string path)
    {
        var volume = Volumes.Get(path);
        // USB sticks and memory cards have no Recycle Bin; network drives don't either.
        if (volume.DriveType != DriveType.Fixed || !volume.IsReady || volume.VolumeGuid is null) return None;

        const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\", Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var policy = hive.OpenSubKey(Policies);
            if (policy?.GetValue("NoRecycleFiles") is int and not 0) return None;
        }
        int brace = volume.VolumeGuid.IndexOf('{');
        using var settings = brace < 0 ? null : Registry.CurrentUser.OpenSubKey(Explorer + volume.VolumeGuid[brace..].TrimEnd('\\'));
        if (settings?.GetValue("NukeOnDelete") is int and not 0) return None;
        // Until the Recycle Bin of a drive is first used, Windows hasn't written down its size: about 5% of the drive.
        long capacity = settings?.GetValue("MaxCapacity") is int megabytes ? (long)(uint)megabytes << 20 : volume.TotalBytes / 20;

        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return new RecycleBinSpace(capacity, SHQueryRecycleBinW(volume.Root, ref info) == 0 ? info.i64Size : 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);
}
