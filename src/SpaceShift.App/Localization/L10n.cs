using System.Globalization;
using System.Resources;

namespace SpaceShift.App.Localization;

/// <summary>
/// The app's text, from Strings/Strings.resx (English) and Strings/Strings.ar.resx (Arabic).
/// The language can be changed at runtime; the window is rebuilt so every text is reloaded.
/// </summary>
public static class L10n
{
    private static readonly ResourceManager Resources = new("SpaceShift.App.Strings.Strings", typeof(L10n).Assembly);
    private static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    public static bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

    /// <summary>"en", "ar" or "system" (the Windows display language when it's Arabic, else English).</summary>
    public static void SetLanguage(string? code)
    {
        Culture = code switch
        {
            "en" => new CultureInfo("en"),
            "ar" => new CultureInfo("ar"),
            _ => SystemUiCulture.TwoLetterISOLanguageName == "ar" ? new CultureInfo("ar") : new CultureInfo("en"),
        };
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }

    public static string T(string key) => Resources.GetString(key, Culture) ?? $"[{key}]";

    public static string F(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);
}
