using System.Globalization;
using SpaceShift.App.Controls;
using SpaceShift.Core.Models;

namespace SpaceShift.App.Localization;

/// <summary>Localized formatting for sizes, dates, ratings and folder kinds.</summary>
public static class Fmt
{
    private static readonly string[] UnitKeys = ["Unit_B", "Unit_KB", "Unit_MB", "Unit_GB", "Unit_TB", "Unit_PB"];

    public static string Bytes(long? bytes) => bytes is null ? L10n.T("Common_Measuring") : Bytes(bytes.Value);

    public static string Bytes(long bytes)
    {
        if (bytes < 1024)
            return L10n.F("Unit_Format", bytes.ToString(CultureInfo.CurrentCulture), L10n.T(UnitKeys[0]));
        double value = bytes;
        int unit = 0;
        while (value >= 1000 && unit < UnitKeys.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return L10n.F("Unit_Format", value.ToString("0.0", CultureInfo.CurrentCulture), L10n.T(UnitKeys[unit]));
    }

    /// <summary>"C:" from "C:\" (kept left-to-right inside Arabic text).</summary>
    public static string Drive(string? root) => Ltr(string.IsNullOrEmpty(root) ? "?" : root.TrimEnd('\\'));

    public static string DriveOf(string path) => Drive(Path.GetPathRoot(path));

    /// <summary>
    /// Keeps a path, drive or Latin name in left-to-right order when it sits inside right-to-left text,
    /// using Unicode isolate marks (LRI … PDI). No change in English.
    /// </summary>
    public static string Ltr(string? text) =>
        string.IsNullOrEmpty(text) || !L10n.IsRightToLeft ? text ?? string.Empty : "\u2066" + text + "\u2069";

    /// <summary>Like <see cref="Ltr"/> but lets the text pick its own direction (for names that may be Arabic or Latin).</summary>
    public static string Isolate(string? text) =>
        string.IsNullOrEmpty(text) || !L10n.IsRightToLeft ? text ?? string.Empty : "\u2068" + text + "\u2069";

    /// <summary>A line that begins with a path or Latin name but is still Arabic: without the mark it would run left to right.</summary>
    public static string Line(string text) => L10n.IsRightToLeft ? "\u200F" + text : text;

    public static string When(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var time = local.ToString("t", CultureInfo.CurrentCulture);
        if (local.Date == DateTime.Today) return L10n.F("When_Today", time);
        if (local.Date == DateTime.Today.AddDays(-1)) return L10n.F("When_Yesterday", time);
        return local.ToString("d MMM, ", CultureInfo.CurrentCulture) + time;
    }

    public static string Rating(Rating rating) => rating switch
    {
        Core.Models.Rating.Safe => L10n.T("Rating_Safe"),
        Core.Models.Rating.Caution => L10n.T("Rating_Caution"),
        Core.Models.Rating.NotMovable => L10n.T("Rating_NotMovable"),
        _ => L10n.T("Rating_Moved"),
    };

    public static BadgeTone RatingTone(Rating rating) => rating switch
    {
        Core.Models.Rating.Safe => BadgeTone.Success,
        Core.Models.Rating.Caution => BadgeTone.Caution,
        Core.Models.Rating.NotMovable => BadgeTone.Critical,
        _ => BadgeTone.Info,
    };

    public static string Kind(LocationKind kind) => L10n.T("Kind_" + kind);

    public static string KindGlyph(LocationKind kind) => kind switch
    {
        LocationKind.Program => "\uE71D",
        LocationKind.Cache => "\uE81E",
        LocationKind.UserFiles => "\uE8A5",
        LocationKind.SharedData => "\uE902",
        _ => "\uE8B7",
    };

    public static string Confidence(Confidence confidence) =>
        confidence == Core.Models.Confidence.Confirmed ? L10n.T("Confidence_Confirmed") : L10n.T("Confidence_Likely");

    public static string AppType(InstalledApp app) =>
        app.Kind == AppKind.Store ? L10n.T("AppType_Store") : L10n.T("AppType_Desktop");
}
