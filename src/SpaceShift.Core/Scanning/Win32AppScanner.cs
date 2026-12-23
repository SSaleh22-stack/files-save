using System.Globalization;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using Microsoft.Win32;

namespace SpaceShift.Core.Scanning;

/// <summary>Lists desktop apps from the Windows uninstall registry keys (machine and user, 64- and 32-bit).</summary>
public static class Win32AppScanner
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledApp> Scan()
    {
        var results = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Read(RegistryHive hive, RegistryView view, AppScope scope)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(UninstallKey);
                if (root is null) return;
                foreach (var keyName in root.GetSubKeyNames())
                {
                    using var key = root.OpenSubKey(keyName);
                    if (key is null) continue;
                    var app = TryRead(key, keyName, scope, view);
                    if (app is null) continue;
                    if (!seen.Add($"{app.Name}|{app.Version}|{app.Scope}")) continue;
                    results.Add(app);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // A hive we can't read; skip it.
            }
        }

        Read(RegistryHive.LocalMachine, RegistryView.Registry64, AppScope.Machine);
        Read(RegistryHive.LocalMachine, RegistryView.Registry32, AppScope.Machine);
        Read(RegistryHive.CurrentUser, RegistryView.Registry64, AppScope.User);
        Read(RegistryHive.CurrentUser, RegistryView.Registry32, AppScope.User);
        return results;
    }

    /// <summary>
    /// Whether Windows still lists the app. An uninstaller often starts another program and closes at once,
    /// so the entry going away is the only dependable sign that it has finished. When unsure: still listed.
    /// </summary>
    public static bool IsListed(InstalledApp app)
    {
        var parts = app.Id.Split(':', 3);
        if (parts is not ["win32", { Length: 6 } place, { Length: > 0 } keyName]) return true;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(place.StartsWith("hkcu", StringComparison.Ordinal) ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
                place.EndsWith("32", StringComparison.Ordinal) ? RegistryView.Registry32 : RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(UninstallKey + "\\" + keyName);
            return !string.IsNullOrWhiteSpace(key?.GetValue("DisplayName") as string);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return true;
        }
    }

    private static InstalledApp? TryRead(RegistryKey key, string keyName, AppScope scope, RegistryView view)
    {
        var name = (key.GetValue("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (key.GetValue("SystemComponent") is int systemComponent && systemComponent == 1) return null;
        if (key.GetValue("ParentKeyName") is string) return null;
        if (key.GetValue("ReleaseType") is string release &&
            release is "Update" or "Hotfix" or "Security Update" or "Update Rollup" or "Service Pack")
            return null;

        var uninstall = key.GetValue("UninstallString") as string;
        var install = ResolveInstallLocation(
            key.GetValue("InstallLocation") as string,
            key.GetValue("DisplayIcon") as string,
            uninstall);

        long? estimated = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null;
        DateOnly? installDate = DateOnly.TryParseExact(key.GetValue("InstallDate") as string, "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        var hive = scope == AppScope.User ? "hkcu" : "hklm";
        var bits = view == RegistryView.Registry32 ? "32" : "64";
        return new InstalledApp
        {
            Id = $"win32:{hive}{bits}:{keyName}",
            Name = name,
            Publisher = (key.GetValue("Publisher") as string)?.Trim(),
            Version = (key.GetValue("DisplayVersion") as string)?.Trim(),
            Kind = AppKind.Desktop,
            Scope = scope,
            InstallDate = installDate,
            InstallLocation = install,
            UninstallCommand = uninstall,
            CannotBeRemoved = key.GetValue("NoRemove") is 1,
            EstimatedSizeBytes = estimated,
            RegistryKey = key.Name,
            IconSource = key.GetValue("DisplayIcon") as string,
        };
    }

    /// <summary>
    /// Finds the folder an app lives in: its InstallLocation value, else the folder of its icon,
    /// else the folder of its uninstaller. Installer caches and system folders are ignored.
    /// </summary>
    internal static string? ResolveInstallLocation(string? installLocation, string? displayIcon, string? uninstallString)
    {
        foreach (var candidate in new[] { installLocation, FolderOfCommand(displayIcon), FolderOfCommand(uninstallString) })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            string path;
            try { path = PathSafety.Normalize(candidate); }
            catch (Exception) { continue; }

            var leaf = System.IO.Path.GetFileName(path);
            if (leaf.Equals("uninstall", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("uninstaller", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("uninst", StringComparison.OrdinalIgnoreCase))
            {
                path = System.IO.Path.GetDirectoryName(path) ?? path;
            }

            if (!Directory.Exists(path) || IsNotAnAppFolder(path)) continue;
            return path;
        }
        return null;
    }

    private static string? FolderOfCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var cmd = Environment.ExpandEnvironmentVariables(command.Trim());
        string exe;
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            if (end < 0) return null;
            exe = cmd[1..end];
        }
        else
        {
            int dotExe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (dotExe >= 0) exe = cmd[..(dotExe + 4)];
            else
            {
                int comma = cmd.LastIndexOf(',');
                exe = comma > 0 ? cmd[..comma] : cmd;
            }
        }
        if (exe.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ||
            exe.Contains("rundll32", StringComparison.OrdinalIgnoreCase))
            return null;
        try { return System.IO.Path.GetDirectoryName(exe); }
        catch (Exception) { return null; }
    }

    private static bool IsNotAnAppFolder(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (PathSafety.IsSameOrUnder(path, windows)) return true;
        if (PathSafety.IsSameOrUnder(path, System.IO.Path.Combine(programData, "Package Cache"))) return true;
        if (PathSafety.IsSameOrUnder(path, System.IO.Path.Combine(programData, "Microsoft"))) return true;

        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            programData,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ];
        if (roots.Any(r => !string.IsNullOrEmpty(r) && PathSafety.AreSame(path, r))) return true;
        return string.Equals(path, System.IO.Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase);
    }
}
