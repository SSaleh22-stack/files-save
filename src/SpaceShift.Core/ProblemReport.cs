using System.Text;
using System.Text.RegularExpressions;

namespace SpaceShift.Core;

/// <summary>
/// Builds a link to a new GitHub issue, filled in with the app version, Windows version and the error.
/// Nothing is sent: the person reviews the text in their browser and submits it themselves.
/// Their user name is removed from paths first.
/// </summary>
public static class ProblemReport
{
    /// <summary>Browsers and GitHub reject very long links; the details are cut to their last part.</summary>
    private const int MaxBodyLength = 2000;

    public static string BuildIssueUrl(string title, string whatHappened, string? technicalDetails, string? issueBaseUrl = null)
    {
        var body = new StringBuilder();
        body.AppendLine("**What happened**");
        body.AppendLine(Anonymize(whatHappened));
        body.AppendLine();
        body.AppendLine("**What you expected**");
        body.AppendLine("(Please describe)");
        body.AppendLine();
        body.AppendLine("**Version**");
        body.AppendLine($"SpaceShift {AppInfo.Version} on {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
        if (!string.IsNullOrWhiteSpace(technicalDetails))
        {
            body.AppendLine();
            body.AppendLine("**Technical details**");
            body.AppendLine("```");
            var details = Anonymize(technicalDetails);
            body.AppendLine(details.Length > MaxBodyLength ? details[^MaxBodyLength..] : details);
            body.AppendLine("```");
        }
        var url = issueBaseUrl ?? AppInfo.NewIssueUrl;
        return $"{url}?labels=bug&title={Uri.EscapeDataString(Anonymize(title))}&body={Uri.EscapeDataString(body.ToString())}";
    }

    /// <summary>Replaces the user profile path and user name with placeholders.</summary>
    public static string Anonymize(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result = text;
        if (!string.IsNullOrEmpty(profile))
            result = result.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        if (user.Length >= 3)
            result = Regex.Replace(result, Regex.Escape(user), "<user>", RegexOptions.IgnoreCase);
        return result;
    }
}
