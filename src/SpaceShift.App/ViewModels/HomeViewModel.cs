using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Planning;
using Microsoft.UI.Xaml.Media;

namespace SpaceShift.App.ViewModels;

public sealed record LegendItem(Brush Brush, string Text);

public sealed class DriveCardViewModel
{
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public required string FreeText { get; init; }
    public required Brush FreeBrush { get; init; }
    public required IReadOnlyList<UsageSegment> Segments { get; init; }
    public required IReadOnlyList<LegendItem> Legend { get; init; }
    public required VolumeDetails Drive { get; init; }
    /// <summary>Offer "What's in Other?" when Other is big enough to wonder about.</summary>
    public bool ShowOtherLink { get; init; }
}

public sealed class RecommendationViewModel
{
    public required InstalledApp App { get; init; }
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public required string Size { get; init; }
    public string RatingText => Fmt.Rating(App.Rating);
    public BadgeTone RatingTone => Fmt.RatingTone(App.Rating);
    public string MoveText => L10n.T("Common_Move");
}

public sealed partial class HomeViewModel : ObservableObject
{
    public ObservableCollection<DriveCardViewModel> Drives { get; } = new();
    public ObservableCollection<RecommendationViewModel> Recommendations { get; } = new();

    [ObservableProperty] public partial string Subtitle { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowLowSpace { get; set; }
    [ObservableProperty] public partial bool ShowElevatedRecovery { get; set; }
    [ObservableProperty] public partial bool IsRecoveringElevated { get; set; }
    [ObservableProperty] public partial string LowSpaceTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string LowSpaceMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string RecommendationsSubtitle { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasRecommendations { get; set; }
    [ObservableProperty] public partial string EmptyRecommendationsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string AppsCount { get; set; } = "–";
    [ObservableProperty] public partial string MovedCount { get; set; } = "–";
    [ObservableProperty] public partial string HealthTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string HealthDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HealthOk { get; set; } = true;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool ShowRecovery { get; set; }
    [ObservableProperty] public partial string RecoveryMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowModeNote { get; set; }
    [ObservableProperty] public partial string ModeNoteTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ModeNoteMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowOtherCard { get; set; }
    [ObservableProperty] public partial string OtherCardTitle { get; set; } = string.Empty;

    /// <summary>The system drive, for the Advanced-mode "What's in Other" card.</summary>
    public VolumeDetails? SystemDrive { get; private set; }

    /// <summary>Says what the mode just switched to changes, since most of it shows on other pages.</summary>
    public void OnModeChanged()
    {
        bool advanced = AppServices.IsAdvanced;
        ModeNoteTitle = L10n.T(advanced ? "Mode_NoteAdvancedTitle" : "Mode_NoteSimpleTitle");
        ModeNoteMessage = L10n.T(advanced ? "Mode_NoteAdvanced" : "Mode_NoteSimple");
        ShowModeNote = true;
        Refresh();
    }

    public string SystemDriveRoot { get; } = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    [RelayCommand]
    private Task RescanAsync() => AppServices.Inventory.RefreshAsync();

    public void Refresh()
    {
        var inventory = AppServices.Inventory;
        var apps = inventory.Apps;
        var drives = (inventory.Drives.Count > 0 ? inventory.Drives : Volumes.All())
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .OrderBy(d => d.Root)
            .ToList();
        IsBusy = inventory.IsScanning || inventory.IsMeasuring;

        Subtitle = inventory.IsScanning || !inventory.HasScanned
            ? L10n.T("Home_Scanning")
            : L10n.F("Home_Subtitle", inventory.LastScan!.Value.ToString("t"), apps.Count, drives.Count) +
              (inventory.IsMeasuring ? " · " + L10n.T("Home_Measuring") : string.Empty);

        // Recommendations
        // Advanced mode also suggests apps rated Caution (each shows its rating).
        var recommendations = MovePlanner.Recommend(apps, SystemDriveRoot, 4, includeCaution: AppServices.IsAdvanced);
        var targetDrive = MovePlanner.DefaultTargetDrive(SystemDriveRoot, drives);
        Recommendations.Clear();
        foreach (var r in recommendations)
        {
            Recommendations.Add(new RecommendationViewModel
            {
                App = r.App,
                Name = Fmt.Isolate(r.App.Name),
                Detail = DescribeLocations(r.Locations) + " · " +
                         (targetDrive is null ? L10n.T("Home_NoTargetDrive") : L10n.F("Home_MoveTo", Fmt.Drive(targetDrive.Root))),
                Size = Fmt.Bytes(r.Bytes),
            });
        }
        long totalFreeable = recommendations.Sum(r => r.Bytes);
        HasRecommendations = Recommendations.Count > 0;
        RecommendationsSubtitle = HasRecommendations
            ? L10n.F(AppServices.IsAdvanced ? "Home_RecSubtitleAdvanced" : "Home_RecSubtitle", Fmt.Bytes(totalFreeable), Fmt.Drive(SystemDriveRoot))
            : L10n.T("Home_RecSubtitleNone");
        EmptyRecommendationsText = inventory.IsScanning || inventory.IsMeasuring
            ? L10n.T("Home_RecMeasuring")
            : targetDrive is null ? L10n.T("Home_RecNoSecondDrive") : L10n.T("Home_RecNone");

        // Drives
        Drives.Clear();
        foreach (var d in drives) Drives.Add(BuildDriveCard(d, apps, inventory.UserFolderBytesByDrive));

        // Low space on the system drive
        var system = drives.FirstOrDefault(d => string.Equals(d.Root, SystemDriveRoot, StringComparison.OrdinalIgnoreCase));
        SystemDrive = system;
        ShowOtherCard = AppServices.IsAdvanced && system is not null && inventory.HasScanned && !inventory.IsMeasuring;
        OtherCardTitle = system is null ? string.Empty : L10n.F("Other_Title", Fmt.Drive(system.Root));
        ShowLowSpace = system is not null && IsLow(system);
        if (system is not null)
        {
            LowSpaceTitle = L10n.F("Home_LowSpaceTitle", Fmt.Drive(system.Root));
            LowSpaceMessage = recommendations.Count > 0 && targetDrive is not null
                ? L10n.F("Home_LowSpaceMessage", recommendations.Count, Fmt.Drive(targetDrive.Root), Fmt.Bytes(totalFreeable))
                : L10n.F("Home_LowSpaceFree", Fmt.Bytes(system.FreeBytes));
        }

        // Summary
        AppsCount = inventory.HasScanned ? apps.Count.ToString("N0") : "–";
        var health = HealthChecker.Check(AppServices.Journal);
        MovedCount = health.Count.ToString("N0");
        int broken = health.Count(h => h.Status != LinkHealth.Ok);
        HealthOk = broken == 0;
        HealthTitle = health.Count == 0 ? L10n.T("Home_HealthNothing")
            : broken == 0 ? L10n.F("Home_HealthOk", health.Count)
            : L10n.F("Home_HealthBroken", broken);
        HealthDetail = L10n.T("Home_HealthChecked");

        ShowElevatedRecovery = AppServices.HelperPath is not null && AppServices.PendingElevatedCount > 0;
        var recovered = AppServices.RecoveredAtStartup;
        ShowRecovery = recovered.Count > 0;
        RecoveryMessage = recovered.Count == 0 ? string.Empty : L10n.F("Home_Recovered", recovered.Count);
    }

    public static bool IsLow(VolumeDetails drive) =>
        drive.TotalBytes > 0 && (drive.FreeBytes < 20L * 1024 * 1024 * 1024 || drive.FreeBytes < drive.TotalBytes * 0.15);

    private static string DescribeLocations(IReadOnlyList<AppLocation> locations)
    {
        bool program = locations.Any(l => l.Kind == LocationKind.Program);
        bool data = locations.Any(l => l.Kind != LocationKind.Program);
        return program && data ? L10n.T("Home_ProgramAndData") : program ? L10n.T("Kind_Program") : L10n.T("Home_DataOnly");
    }

    private DriveCardViewModel BuildDriveCard(VolumeDetails d, IReadOnlyList<InstalledApp> apps, IReadOnlyDictionary<string, long> userFolders)
    {
        var usage = AppServices.Inventory.UsageOf(d);
        long appsBytes = usage.Apps, dataBytes = usage.Data, user = usage.User, other = usage.Other;

        Brush apps1 = Res.Brush("ChartAppsBrush"), data1 = Res.Brush("ChartAppDataBrush"),
            user1 = Res.Brush("ChartUserFoldersBrush"), other1 = Res.Brush("ChartOtherBrush"), free1 = Res.Brush("ChartFreeBrush");

        var label = string.IsNullOrWhiteSpace(d.Label) ? L10n.T("Home_LocalDisk") : d.Label;
        bool isSystem = string.Equals(d.Root, SystemDriveRoot, StringComparison.OrdinalIgnoreCase);
        return new DriveCardViewModel
        {
            Name = $"{Fmt.Isolate(label)} ({Fmt.Drive(d.Root)})",
            Detail = $"{d.Format} · {Fmt.Bytes(d.TotalBytes)}" + (isSystem ? " · " + L10n.T("Home_SystemDrive") : string.Empty),
            FreeText = L10n.F("Home_Free", Fmt.Bytes(d.FreeBytes)),
            FreeBrush = IsLow(d) ? Res.Brush("SystemFillColorCautionBrush") : Res.Brush("TextFillColorPrimaryBrush"),
            Segments =
            [
                new UsageSegment(apps1, appsBytes), new UsageSegment(data1, dataBytes),
                new UsageSegment(user1, user), new UsageSegment(other1, other), new UsageSegment(free1, d.FreeBytes),
            ],
            Legend =
            [
                new LegendItem(apps1, $"{L10n.T("Legend_Apps")} · {Fmt.Bytes(appsBytes)}"),
                new LegendItem(data1, $"{L10n.T("Legend_AppData")} · {Fmt.Bytes(dataBytes)}"),
                new LegendItem(user1, $"{L10n.T("Legend_UserFolders")} · {Fmt.Bytes(user)}"),
                new LegendItem(other1, $"{L10n.T("Legend_Other")} · {Fmt.Bytes(other)}"),
                new LegendItem(free1, $"{L10n.T("Legend_Free")} · {Fmt.Bytes(d.FreeBytes)}"),
            ],
            Drive = d,
            ShowOtherLink = other >= 1L * 1024 * 1024 * 1024 && AppServices.Inventory.HasScanned && !AppServices.Inventory.IsMeasuring,
        };
    }
}
