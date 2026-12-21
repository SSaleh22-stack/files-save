using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using SpaceShift.Core.Models;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace SpaceShift.App.Services;

/// <summary>Loads real app icons: from the program (desktop apps) or the package logo (Store apps). UI thread only.</summary>
public static class IconService
{
    private static readonly Dictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<ImageSource?> GetAsync(InstalledApp app)
    {
        var source = app.IconSource;
        if (string.IsNullOrWhiteSpace(source)) return Task.FromResult<ImageSource?>(null);
        if (!Cache.TryGetValue(source, out var task))
        {
            task = LoadAsync(app.Kind, source);
            Cache[source] = task;
        }
        return task;
    }

    private static async Task<ImageSource?> LoadAsync(AppKind kind, string source)
    {
        try
        {
            if (kind == AppKind.Store)
                return File.Exists(source) ? new BitmapImage(new Uri(source)) : null;

            var png = await Task.Run(() => ExtractPng(source, 48));
            if (png is null) return null;
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Reads a registry DisplayIcon value ("C:\app\app.exe,0") and returns the icon as PNG bytes.</summary>
    internal static byte[]? ExtractPng(string displayIcon, int size)
    {
        var (path, index) = ParseIconLocation(displayIcon);
        if (path is null || !File.Exists(path)) return null;

        var icons = new IntPtr[1];
        var ids = new uint[1];
        uint count = PrivateExtractIconsW(path, index, size, size, icons, ids, 1, 0);
        if (count == 0 || count == uint.MaxValue || icons[0] == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(icons[0]);
            using var bitmap = icon.ToBitmap();
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        finally
        {
            DestroyIcon(icons[0]);
        }
    }

    internal static (string? Path, int Index) ParseIconLocation(string value)
    {
        var s = Environment.ExpandEnvironmentVariables(value.Trim());
        int index = 0;
        int comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out var parsed))
        {
            index = parsed;
            s = s[..comma];
        }
        s = s.Trim().Trim('"');
        return (s.Length == 0 ? null : s, index);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string szFileName, int nIconIndex, int cxIcon, int cyIcon,
        IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
