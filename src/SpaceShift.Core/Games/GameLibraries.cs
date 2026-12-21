using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace SpaceShift.Core.Games;

public sealed record GameInfo(string Launcher, string Name, string InstallPath, long? SizeBytes);

public sealed record GameLibrary(string Launcher, string Path, IReadOnlyList<GameInfo> Games);

/// <summary>Finds game launchers' libraries: Steam (libraryfolders.vdf + appmanifest files) and Epic Games (manifest files).</summary>
public static class GameLibraryScanner
{
    public static IReadOnlyList<GameLibrary> Scan()
    {
        var libraries = new List<GameLibrary>();
        libraries.AddRange(ScanSteam());
        var epic = ScanEpic();
        if (epic is not null) libraries.Add(epic);
        return libraries;
    }

    // ---------------------------------------------------------------- Steam

    public static string? SteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var path = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
            return path is not null && Directory.Exists(path) ? path : null;
        }
        catch (Exception) { return null; }
    }

    public static IReadOnlyList<GameLibrary> ScanSteam(string? steamPath = null)
    {
        steamPath ??= SteamPath();
        if (steamPath is null) return [];
        var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        var libraryPaths = File.Exists(vdf) ? ParseSteamLibraryFolders(File.ReadAllText(vdf)) : [steamPath];
        var result = new List<GameLibrary>();
        foreach (var lib in libraryPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            var games = new List<GameInfo>();
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var (name, installDir, size) = ParseSteamAppManifest(File.ReadAllText(manifest));
                    if (name is null || installDir is null) continue;
                    games.Add(new GameInfo("Steam", name, Path.Combine(apps, "common", installDir), size));
                }
                catch (Exception) { /* a damaged manifest: skip it */ }
            }
            result.Add(new GameLibrary("Steam", lib, games.OrderByDescending(g => g.SizeBytes ?? 0).ToList()));
        }
        return result;
    }

    /// <summary>Library folder paths from Steam's libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> ParseSteamLibraryFolders(string vdf)
    {
        var root = Vdf.Parse(vdf);
        if (root.Values.FirstOrDefault() is not Dictionary<string, object> folders) return [];
        var paths = new List<string>();
        foreach (var entry in folders.Values)
        {
            if (entry is Dictionary<string, object> lib && lib.TryGetValue("path", out var p) && p is string path)
                paths.Add(path);
            else if (entry is string legacyPath && legacyPath.Contains(':'))
                paths.Add(legacyPath); // older format: "1" "D:\\SteamLibrary"
        }
        return paths;
    }

    /// <summary>Name, install folder and size from an appmanifest_*.acf file.</summary>
    public static (string? Name, string? InstallDir, long? SizeBytes) ParseSteamAppManifest(string acf)
    {
        var root = Vdf.Parse(acf);
        if (root.Values.FirstOrDefault() is not Dictionary<string, object> app) return (null, null, null);
        string? Get(string k) => app.TryGetValue(k, out var v) ? v as string : null;
        long? size = long.TryParse(Get("SizeOnDisk"), out var s) ? s : null;
        return (Get("name"), Get("installdir"), size);
    }

    // ---------------------------------------------------------------- Epic

    public static GameLibrary? ScanEpic(string? manifestsFolder = null)
    {
        manifestsFolder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifestsFolder)) return null;
        var games = new List<GameInfo>();
        foreach (var file in Directory.EnumerateFiles(manifestsFolder, "*.item"))
        {
            try
            {
                var game = ParseEpicManifest(File.ReadAllText(file));
                if (game is not null) games.Add(game);
            }
            catch (Exception) { /* skip damaged manifests */ }
        }
        return new GameLibrary("Epic Games", manifestsFolder, games.OrderByDescending(g => g.SizeBytes ?? 0).ToList());
    }

    public static GameInfo? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var name = Str("DisplayName");
        var location = Str("InstallLocation");
        if (name is null || location is null) return null;
        long? size = root.TryGetProperty("InstallSize", out var s) && s.TryGetInt64(out var bytes) ? bytes : null;
        return new GameInfo("Epic Games", name, location, size);
    }
}

/// <summary>Minimal reader for Valve's KeyValues text format: "key" "value" and "key" { ... }.</summary>
internal static class Vdf
{
    public static Dictionary<string, object> Parse(string text)
    {
        int i = 0;
        return ParseObject(text, ref i);
    }

    private static Dictionary<string, object> ParseObject(string s, ref int i)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            SkipSpace(s, ref i);
            if (i >= s.Length) return result;
            if (s[i] == '}') { i++; return result; }
            var key = ReadString(s, ref i);
            if (key is null) return result;
            SkipSpace(s, ref i);
            if (i < s.Length && s[i] == '{')
            {
                i++;
                result[key] = ParseObject(s, ref i);
            }
            else
            {
                result[key] = ReadString(s, ref i) ?? string.Empty;
            }
        }
    }

    private static void SkipSpace(string s, ref int i)
    {
        while (i < s.Length)
        {
            if (char.IsWhiteSpace(s[i])) i++;
            else if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; }
            else break;
        }
    }

    private static string? ReadString(string s, ref int i)
    {
        if (i >= s.Length) return null;
        var sb = new StringBuilder();
        if (s[i] == '"')
        {
            i++;
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                }
                else sb.Append(s[i]);
                i++;
            }
            i++; // closing quote
            return sb.ToString();
        }
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not '{' and not '}') sb.Append(s[i++]);
        return sb.Length == 0 ? null : sb.ToString();
    }
}
