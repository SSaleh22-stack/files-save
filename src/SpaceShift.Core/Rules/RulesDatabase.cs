using System.Text.Json;
using System.Text.RegularExpressions;
using SpaceShift.Core.Models;

namespace SpaceShift.Core.Rules;

public sealed class RuleMatch
{
    public string? Name { get; set; }
    public string? Publisher { get; set; }
    public string? PackageFamily { get; set; }
}

public sealed class RuleLocation
{
    public string Kind { get; set; } = "other";
    public string Path { get; set; } = string.Empty;
}

public sealed class AppRule
{
    public string Id { get; set; } = string.Empty;
    public RuleMatch Match { get; set; } = new();
    public string? Rating { get; set; }
    public string? Reason { get; set; }
    public List<RuleLocation> Locations { get; set; } = new();
}

public sealed class RulesFile
{
    public int Version { get; set; }
    public List<AppRule> Apps { get; set; } = new();
}

/// <summary>Community rules: which folders belong to known apps and how safe they are to move.</summary>
public sealed class RulesDatabase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public IReadOnlyList<AppRule> Rules { get; }

    /// <summary>Version of the rules file; downloaded rules replace the built-in ones only when newer.</summary>
    public int Version { get; }

    public RulesDatabase(IReadOnlyList<AppRule> rules, int version = 0)
    {
        Rules = rules;
        Version = version;
    }

    public static RulesDatabase LoadBuiltIn()
    {
        using var stream = typeof(RulesDatabase).Assembly.GetManifestResourceStream("SpaceShift.Core.Rules.apps.json")
                           ?? throw new InvalidOperationException("The built-in rules file is missing.");
        var file = JsonSerializer.Deserialize<RulesFile>(stream, JsonOptions) ?? new RulesFile();
        return new RulesDatabase(file.Apps, file.Version);
    }

    public static RulesDatabase FromJson(string json)
    {
        var file = JsonSerializer.Deserialize<RulesFile>(json, JsonOptions) ?? new RulesFile();
        return new RulesDatabase(file.Apps, file.Version);
    }

    public static RulesDatabase Empty { get; } = new([]);

    public AppRule? FindFor(InstalledApp app) => Rules.FirstOrDefault(r => Matches(r, app));

    public AppRule? Get(string id) => Rules.FirstOrDefault(r => r.Id == id);

    private static bool Matches(AppRule rule, InstalledApp app)
    {
        if (rule.Match.PackageFamily is { Length: > 0 } family)
            return app.PackageFamilyName is not null && app.PackageFamilyName.StartsWith(family, StringComparison.OrdinalIgnoreCase);

        bool any = false;
        if (rule.Match.Name is { Length: > 0 } name)
        {
            if (!Regex.IsMatch(app.Name, name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            any = true;
        }
        if (rule.Match.Publisher is { Length: > 0 } publisher)
        {
            if (app.Publisher is null || !Regex.IsMatch(app.Publisher, publisher, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Expands environment variables and a * wildcard in the last folder name into existing folders.</summary>
    public static IEnumerable<string> ExpandPath(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern);
        if (!expanded.Contains('*'))
        {
            yield return expanded;
            yield break;
        }
        var parent = System.IO.Path.GetDirectoryName(expanded);
        var leaf = System.IO.Path.GetFileName(expanded);
        if (parent is null || !Directory.Exists(parent)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(parent, leaf))
            yield return dir;
    }

    public static LocationKind ParseKind(string kind) =>
        Enum.TryParse<LocationKind>(kind, ignoreCase: true, out var k) ? k : LocationKind.Other;

    public static Rating? ParseRating(string? rating) => rating?.ToLowerInvariant() switch
    {
        "safe" => Models.Rating.Safe,
        "caution" => Models.Rating.Caution,
        "notmovable" => Models.Rating.NotMovable,
        _ => null,
    };
}
