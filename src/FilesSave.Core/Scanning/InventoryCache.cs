using System.Text.Json;
using System.Text.Json.Serialization;
using FilesSave.Core.Models;

namespace FilesSave.Core.Scanning;

/// <summary>The last scan, saved so the next start can show it at once while a fresh scan runs.</summary>
public sealed class InventorySnapshot
{
    public int Version { get; set; } = 1;
    public DateTime SavedUtc { get; set; }
    public List<InstalledApp> Apps { get; set; } = new();
    public Dictionary<string, long> UserFolderBytesByDrive { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When each app was first seen. Apps present at the very first scan get <see cref="DateTime.MinValue"/>.</summary>
    public Dictionary<string, DateTime> FirstSeenUtc { get; set; } = new();
}

public static class InventoryCache
{
    /// <summary>How long an app counts as new after it is first seen.</summary>
    public static readonly TimeSpan NewFor = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilesSave", "inventory.json");

    public static InventorySnapshot? Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var snapshot = JsonSerializer.Deserialize<InventorySnapshot>(stream, Options);
            return snapshot is { Version: 1 } ? snapshot : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return null; // a damaged cache is just ignored; the scan rebuilds it
        }
    }

    public static void Save(InventorySnapshot snapshot, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
            JsonSerializer.Serialize(stream, snapshot, Options);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Updates first-seen dates with a new scan. With no earlier scan, every app counts as already known,
    /// so the first run doesn't mark everything as new.
    /// </summary>
    public static Dictionary<string, DateTime> UpdateFirstSeen(IReadOnlyDictionary<string, DateTime>? previous,
        IEnumerable<InstalledApp> apps, DateTime nowUtc)
    {
        var result = new Dictionary<string, DateTime>();
        foreach (var app in apps)
        {
            result[app.Id] = previous is null ? DateTime.MinValue
                : previous.TryGetValue(app.Id, out var seen) ? seen
                : nowUtc;
        }
        return result;
    }

    public static HashSet<string> NewApps(IReadOnlyDictionary<string, DateTime> firstSeen, DateTime nowUtc) =>
        firstSeen.Where(kv => kv.Value != DateTime.MinValue && nowUtc - kv.Value < NewFor)
            .Select(kv => kv.Key)
            .ToHashSet();

    /// <summary>Gives freshly scanned folders the sizes measured last time, until they are measured again.</summary>
    public static void CarryOverSizes(IEnumerable<InstalledApp> apps, IEnumerable<InstalledApp> previous)
    {
        var sizes = previous
            .SelectMany(a => a.Locations.Select(l => (Key: a.Id + "|" + l.Path, l.SizeBytes)))
            .Where(x => x.SizeBytes is not null)
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SizeBytes, StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
            foreach (var location in app.Locations)
                if (location.SizeBytes is null && sizes.TryGetValue(app.Id + "|" + location.Path, out var size))
                    location.SizeBytes = size;
    }
}
