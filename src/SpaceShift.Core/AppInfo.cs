namespace SpaceShift.Core;

/// <summary>Where the project lives on GitHub: releases, rule updates and problem reports.</summary>
public static class AppInfo
{
    public const string RepositoryUrl = "https://github.com/SSaleh22-stack/files-save";
    public const string RawRulesBaseUrl = "https://raw.githubusercontent.com/SSaleh22-stack/files-save/main/rules/";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    public const string NewIssueUrl = RepositoryUrl + "/issues/new";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/SSaleh22-stack/files-save/releases/latest";

    public static string Version =>
        typeof(AppInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion?.Split('+')[0]
        ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}
