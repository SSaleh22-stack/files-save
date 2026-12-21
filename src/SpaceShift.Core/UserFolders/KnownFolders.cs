using System.Runtime.InteropServices;

namespace SpaceShift.Core.UserFolders;

/// <summary>The Windows user folders the app can move.</summary>
public enum UserFolder { Desktop, Documents, Downloads, Pictures, Music, Videos }

/// <summary>Reads and changes where Windows keeps a user folder. Abstracted so tests never touch the real folders.</summary>
public interface IKnownFolderApi
{
    string? GetPath(UserFolder folder);
    void SetPath(UserFolder folder, string path);
    string DefaultPath(UserFolder folder);
}

/// <summary>The real Known Folder API (shell32), the same one the Location tab in folder Properties uses.</summary>
public sealed class WindowsKnownFolders : IKnownFolderApi
{
    private static readonly Dictionary<UserFolder, Guid> Ids = new()
    {
        [UserFolder.Desktop] = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
        [UserFolder.Documents] = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        [UserFolder.Downloads] = new("374DE290-123F-4565-9164-39C4925E467B"),
        [UserFolder.Pictures] = new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        [UserFolder.Music] = new("4BD8D571-6D19-48D3-BE97-422220080E43"),
        [UserFolder.Videos] = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
    };

    public string? GetPath(UserFolder folder)
    {
        int hr = SHGetKnownFolderPath(Ids[folder], 0, IntPtr.Zero, out var ptr);
        try
        {
            return hr == 0 ? Marshal.PtrToStringUni(ptr) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    public void SetPath(UserFolder folder, string path)
    {
        int hr = SHSetKnownFolderPath(Ids[folder], 0, IntPtr.Zero, path);
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }

    public string DefaultPath(UserFolder folder) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder.ToString());

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, string pszPath);
}
