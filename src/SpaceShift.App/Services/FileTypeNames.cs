using System.Runtime.InteropServices;
using SpaceShift.App.Localization;

namespace SpaceShift.App.Services;

/// <summary>What Windows calls a kind of file: "Application extension" for .dll. Asks about the name only, never a real file.</summary>
public static class FileTypeNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase);

    public static string Of(string extension)
    {
        if (extension.Length == 0) return L10n.T("Map_NoExtension");
        lock (Known)
        {
            if (Known.TryGetValue(extension, out var name)) return name;
            var info = new SHFILEINFO();
            const uint UseAttributes = 0x10, TypeName = 0x400, NormalFile = 0x80;
            name = SHGetFileInfoW("file" + extension, NormalFile, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), TypeName | UseAttributes) != IntPtr.Zero
                   && !string.IsNullOrWhiteSpace(info.szTypeName) ? info.szTypeName : extension;
            return Known[extension] = name;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
}
