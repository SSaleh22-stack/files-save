namespace SpaceShift.Core.FileSystem;

/// <summary>
/// Path helpers and the never-touch list: Windows, system folders and folder roots
/// that must never be moved or replaced by a link.
/// </summary>
public static class PathSafety
{
    private sealed record Rule(string Path, bool Subtree, string Reason);

    private static readonly Lazy<IReadOnlyList<Rule>> Rules = new(BuildRules);

    private static readonly HashSet<string> SharedTopLevelFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Program Files", "Program Files (x86)", "ProgramData", "Users", "Windows", "Recovery", "$WINDOWS.~BT", "$WinREAgent",
    };

    /// <summary>Expands environment variables, makes the path absolute and removes trailing separators (except on a drive root).</summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path is empty.", nameof(path));
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        var full = System.IO.Path.GetFullPath(expanded);
        var root = System.IO.Path.GetPathRoot(full);
        if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            full = full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        return full;
    }

    public static bool AreSame(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> is <paramref name="parent"/> or inside it.</summary>
    public static bool IsSameOrUnder(string path, string parent)
    {
        var p = Normalize(path);
        var q = Normalize(parent);
        if (string.Equals(p, q, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = q.EndsWith('\\') ? q : q + "\\";
        return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the folder must never be moved, with a reason a person can read.</summary>
    public static bool IsProtected(string path, out string reason)
    {
        string p;
        try { p = Normalize(path); }
        catch (Exception ex) { reason = "The path isn't valid: " + ex.Message; return true; }

        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            reason = "Network and device paths aren't supported";
            return true;
        }
        if (string.Equals(p, System.IO.Path.GetPathRoot(p), StringComparison.OrdinalIgnoreCase))
        {
            reason = "A whole drive can't be moved";
            return true;
        }
        var segments = p.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
                              || s.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "This is a Windows system folder";
            return true;
        }
        // Shared top-level folders on any drive (D:\Program Files, E:\Users...) hold many apps or users.
        if (segments.Length == 2 && SharedTopLevelFolders.Contains(segments[1]))
        {
            reason = "This folder holds many apps; move the app folders inside it instead";
            return true;
        }

        foreach (var rule in Rules.Value)
        {
            bool hit = rule.Subtree
                ? IsSameOrUnder(p, rule.Path)
                : string.Equals(p, rule.Path, StringComparison.OrdinalIgnoreCase);
            if (hit)
            {
                reason = rule.Reason;
                return true;
            }
        }

        // A folder that contains a protected folder (for example C:\Users) is protected too.
        foreach (var rule in Rules.Value)
        {
            if (IsSameOrUnder(rule.Path, p) && !string.Equals(rule.Path, p, StringComparison.OrdinalIgnoreCase))
            {
                reason = "It contains a Windows or system folder (" + rule.Path + ")";
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    private static IReadOnlyList<Rule> BuildRules()
    {
        var rules = new List<Rule>();

        void Tree(string? path, string reason)
        {
            if (!string.IsNullOrWhiteSpace(path)) rules.Add(new Rule(Normalize(path), true, reason));
        }

        void Exact(string? path, string reason)
        {
            if (!string.IsNullOrWhiteSpace(path)) rules.Add(new Rule(Normalize(path), false, reason));
        }

        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify);

        var windows = Folder(Environment.SpecialFolder.Windows);
        var programFiles = Folder(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Folder(Environment.SpecialFolder.ProgramFilesX86);
        var programData = Folder(Environment.SpecialFolder.CommonApplicationData);
        var roaming = Folder(Environment.SpecialFolder.ApplicationData);
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var profile = Folder(Environment.SpecialFolder.UserProfile);

        Tree(windows, "Part of Windows");
        Tree(System.IO.Path.Combine(programFiles, "WindowsApps"), "Microsoft Store apps are moved with Windows' own tool");
        Tree(System.IO.Path.Combine(local, "Packages"), "Microsoft Store app data moves with the app, using Windows' own tool");
        Tree(System.IO.Path.Combine(local, "Microsoft", "WindowsApps"), "Used by Windows");
        Tree(System.IO.Path.Combine(programData, "Microsoft"), "Used by Windows");
        Tree(System.IO.Path.Combine(programData, "Package Cache"), "Installer cache used to repair and uninstall apps");

        foreach (var name in new[]
                 {
                     "Windows Defender", "Windows Defender Advanced Threat Protection", "Windows Security",
                     "Windows NT", "WindowsPowerShell", "Windows Mail", "Windows Media Player",
                     "Windows Photo Viewer", "Windows Sidebar", "Internet Explorer", "ModifiableWindowsApps",
                     "Microsoft Update Health Tools", "Common Files",
                 })
        {
            Tree(System.IO.Path.Combine(programFiles, name), "Part of Windows or shared by many apps");
            if (!string.IsNullOrEmpty(programFilesX86))
                Tree(System.IO.Path.Combine(programFilesX86, name), "Part of Windows or shared by many apps");
        }

        // SpaceShift itself: its folder holds the administrator helper and the helper's records.
        Tree(System.IO.Path.Combine(programFiles, "SpaceShift"), "This is SpaceShift itself");
        // Its folder from before the rename (Files Save) can still hold the helper's records until the helper takes them over.
        Tree(System.IO.Path.Combine(programFiles, Elevation.HelperTrust.OldInstallFolderName), "This is SpaceShift itself");
        // ...and wherever it is actually installed under Program Files.
        var appFolder = AppContext.BaseDirectory;
        if ((!string.IsNullOrEmpty(programFiles) && IsSameOrUnder(appFolder, programFiles))
            || (!string.IsNullOrEmpty(programFilesX86) && IsSameOrUnder(appFolder, programFilesX86)))
            Tree(appFolder, "This is SpaceShift itself");

        Exact(programFiles, "This is the Program Files folder itself; move the app folders inside it instead");
        Exact(programFilesX86, "This is the Program Files folder itself; move the app folders inside it instead");
        Exact(programData, "This is the ProgramData folder itself");
        Exact(System.IO.Path.GetDirectoryName(profile), "This is the Users folder");
        Exact(profile, "This is your user profile folder");
        Exact(System.IO.Path.GetDirectoryName(roaming), "This is your AppData folder");
        Exact(roaming, "This is your AppData\\Roaming folder itself");
        Exact(local, "This is your AppData\\Local folder itself");
        Exact(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(local) ?? local, "LocalLow"), "This is your AppData\\LocalLow folder itself");

        foreach (var f in new[]
                 {
                     Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
                     Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
                     Environment.SpecialFolder.MyVideos,
                 })
        {
            Exact(Folder(f), "Move your user folders from the User folders page, so Windows knows where they are");
        }
        Exact(System.IO.Path.Combine(profile, "Downloads"), "Move your user folders from the User folders page, so Windows knows where they are");

        return rules;
    }
}
