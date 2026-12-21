namespace SpaceShift.Core;

/// <summary>
/// The per-user data folder, %LOCALAPPDATA%\SpaceShift: settings, the journal, downloaded rules and the
/// last scan. Up to 1.0 the app was called Files Save and used %LOCALAPPDATA%\FilesSave; the first start
/// after the update renames that folder, so history and undo carry over.
/// </summary>
public static class AppDataFolder
{
    public const string Name = "SpaceShift";
    public const string OldName = "FilesSave";

    private static readonly Lazy<string> Current =
        new(() => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

    public static string Path => Current.Value;

    public static string PathOf(string fileOrFolder) => System.IO.Path.Combine(Path, fileOrFolder);

    /// <summary>
    /// The data folder under <paramref name="localAppData"/>. When only the old folder exists it is renamed
    /// to the new name. If that fails, usually because an older copy of the app is still running and has the
    /// journal open, the old folder is used for now and the rename is tried again at the next start.
    /// </summary>
    public static string Resolve(string localAppData)
    {
        var current = System.IO.Path.Combine(localAppData, Name);
        var old = System.IO.Path.Combine(localAppData, OldName);
        if (Directory.Exists(current) || !Directory.Exists(old)) return current;
        try
        {
            Directory.Move(old, current);
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return old;
        }
    }
}
