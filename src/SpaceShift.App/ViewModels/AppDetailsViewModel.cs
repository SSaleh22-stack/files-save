using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Planning;

namespace SpaceShift.App.ViewModels;

public sealed partial class LocationItemViewModel : ObservableObject
{
    public LocationItemViewModel(AppLocation location, bool movable)
    {
        Location = location;
        CanSelect = movable;
        IsSelected = movable;
    }

    public AppLocation Location { get; }
    public string Label => Fmt.Kind(Location.Kind);
    public string Path => Fmt.Ltr(Location.IsLink ? $"{Location.Path} → {Location.LinkTarget}" : Location.Path);
    public string Glyph => Location.IsLink ? "\uE71B" : Fmt.KindGlyph(Location.Kind);
    public string ConfidenceText => Location.IsLink ? L10n.T("Rating_Moved") : Fmt.Confidence(Location.Confidence);
    public BadgeTone ConfidenceTone => Location.IsLink ? BadgeTone.Info
        : Location.Confidence == Confidence.Confirmed ? BadgeTone.Info : BadgeTone.Caution;
    public string Size => Fmt.Bytes(Location.SizeBytes);
    public bool CanSelect { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool ShowCheckBox { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = string.Empty;
}

public sealed class CheckItemViewModel
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required CheckState State { get; init; }
    public string Glyph => State switch { CheckState.Passed => "\uE73E", CheckState.Warning => "\uE7BA", _ => "\uE711" };
    public Microsoft.UI.Xaml.Media.Brush GlyphBrush => Res.Brush(State switch
    {
        CheckState.Passed => "SystemFillColorSuccessBrush",
        CheckState.Warning => "SystemFillColorCautionBrush",
        _ => "SystemFillColorCriticalBrush",
    });
}

public enum CheckState { Passed, Warning, Failed }

public sealed record DriveOption(VolumeDetails Volume, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One folder to move and where it goes.</summary>
public sealed record MoveItem(string Source, string Target, long? Bytes);

/// <summary>What the move page should do: move folders of an app, or bring a move back.</summary>
public sealed record MoveRequest(string AppName, string? AppId, IReadOnlyList<MoveItem> Items, MoveOptions Options, long? BringBackOperationId = null);

public sealed partial class AppDetailsViewModel : ObservableObject
{
    private CancellationTokenSource? _checksCts;

    public InstalledApp? App { get; private set; }
    public ObservableCollection<LocationItemViewModel> Locations { get; } = new();
    public ObservableCollection<CheckItemViewModel> Checks { get; } = new();
    public ObservableCollection<DriveOption> TargetDrives { get; } = new();

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Meta { get; set; } = string.Empty;
    [ObservableProperty] public partial string RatingText { get; set; } = string.Empty;
    [ObservableProperty] public partial BadgeTone RatingTone { get; set; }
    [ObservableProperty] public partial string RuleText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalSize { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalLabel { get; set; } = string.Empty;
    [ObservableProperty] public partial string LocationsSubtitle { get; set; } = string.Empty;
    [ObservableProperty] public partial DriveOption? SelectedDrive { get; set; }
    [ObservableProperty] public partial bool CanMove { get; set; }
    [ObservableProperty] public partial string MoveButtonText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TargetPreview { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsChecking { get; set; }
    [ObservableProperty] public partial string ChecksSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ChecksPassed { get; set; }
    [ObservableProperty] public partial bool ShowStoreNotice { get; set; }
    [ObservableProperty] public partial bool ShowWarning { get; set; }
    [ObservableProperty] public partial string WarningTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string WarningMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool NeedsAdmin { get; set; }
    /// <summary>Admin rights are needed and the installed helper will ask for them (no restart needed).</summary>
    [ObservableProperty] public partial bool AdminByHelper { get; set; }
    public bool AdminByRestart => NeedsAdmin && !AdminByHelper;
    partial void OnNeedsAdminChanged(bool value) => OnPropertyChanged(nameof(AdminByRestart));
    partial void OnAdminByHelperChanged(bool value) => OnPropertyChanged(nameof(AdminByRestart));
    [ObservableProperty] public partial bool NotFound { get; set; }
    [ObservableProperty] public partial bool CanMoveStoreApp { get; set; }
    [ObservableProperty] public partial string StoreMoveText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsStoreMoving { get; set; }
    [ObservableProperty] public partial double StoreProgress { get; set; }
    [ObservableProperty] public partial bool ShowStoreResult { get; set; }
    [ObservableProperty] public partial Microsoft.UI.Xaml.Controls.InfoBarSeverity StoreResultSeverity { get; set; }
    [ObservableProperty] public partial string StoreResultMessage { get; set; } = string.Empty;

    public bool IsAdvanced => AppServices.IsAdvanced;

    public void Load(string appId)
    {
        App = AppServices.Inventory.Find(appId);
        NotFound = App is null;
        if (App is null)
        {
            Name = L10n.T("Details_NotFound");
            return;
        }
        var app = App;
        Name = Fmt.Isolate(app.Name);
        Meta = string.Join(" · ", new[]
        {
            app.Publisher,
            app.Version is null ? null : L10n.F("Details_Version", app.Version),
            Fmt.AppType(app),
            app.InstallDate is { } d ? L10n.F("Details_Installed", d.ToString("d MMM yyyy")) : null,
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        RatingText = app.Rating == Rating.Safe ? L10n.T("Rating_SafeToMove") : Fmt.Rating(app.Rating);
        RatingTone = Fmt.RatingTone(app.Rating);
        RuleText = app.RuleId is null ? L10n.T("Details_NoRule") : L10n.T("Details_RuleVerified");
        TotalSize = Fmt.Bytes(app.TotalSizeBytes);

        ShowStoreNotice = app.Kind == AppKind.Store;
        ShowWarning = app.Kind != AppKind.Store && app.Rating is Rating.Caution or Rating.NotMovable;
        WarningTitle = app.Rating == Rating.NotMovable ? L10n.T("Details_NotMovableTitle") : L10n.T("Details_CautionTitle");
        WarningMessage = app.RatingReason ?? string.Empty;

        // Drives the folders can go to, from the drive of the first folder that can actually move.
        var main = MovePlanner.MovableLocations(app, null, AppServices.IsAdvanced).FirstOrDefault()
                   ?? app.Locations.FirstOrDefault(l => !l.IsLink);
        TargetDrives.Clear();
        if (main is not null)
        {
            foreach (var v in MovePlanner.EligibleTargetDrives(main.Path, AppServices.Inventory.Drives.Count > 0 ? AppServices.Inventory.Drives : Volumes.All()))
                TargetDrives.Add(new DriveOption(v, L10n.F("Details_DriveOption", Fmt.Drive(v.Root), Fmt.Bytes(v.FreeBytes))));
        }
        SelectedDrive = TargetDrives.FirstOrDefault();

        BuildLocations();
    }

    public void BuildLocations()
    {
        if (App is null) return;
        var movable = MovePlanner.MovableLocations(App, null, includeLikely: AppServices.IsAdvanced)
            .Select(l => l.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Locations.Clear();
        foreach (var location in App.Locations)
        {
            bool canMove = movable.Contains(location.Path);
            var item = new LocationItemViewModel(location, canMove) { ShowCheckBox = AppServices.IsAdvanced && canMove };
            item.Note = location.IsLink ? L10n.T("Details_NoteLinked")
                : canMove ? string.Empty
                : location.BlockedReason is { } blocked ? blocked
                : location.Confidence == Confidence.Likely && !AppServices.IsAdvanced ? L10n.T("Details_NoteLikelySimple")
                : PathSafety.IsProtected(location.Path, out var why) ? why
                : App.Kind == AppKind.Store ? L10n.T("Details_NoteStore")
                : L10n.T("Details_NoteNotMovable");
            item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LocationItemViewModel.IsSelected)) UpdateMovePlan(); };
            Locations.Add(item);
        }
        int confirmed = App.Locations.Count(l => l.Confidence == Confidence.Confirmed);
        LocationsSubtitle = L10n.F("Details_LocationsSubtitle", App.Locations.Count, Fmt.Bytes(App.TotalSizeBytes), confirmed, App.Locations.Count - confirmed);
        UpdateMovePlan();
    }

    partial void OnSelectedDriveChanged(DriveOption? value) => UpdateMovePlan();

    public IReadOnlyList<MoveItem> PlannedItems()
    {
        if (App is null || SelectedDrive is null) return [];
        return Locations
            .Where(l => l.CanSelect && l.IsSelected)
            .Where(l => !string.Equals(System.IO.Path.GetPathRoot(l.Location.Path), SelectedDrive.Volume.Root, StringComparison.OrdinalIgnoreCase))
            .Select(l => new MoveItem(l.Location.Path,
                MovePlanner.TargetFor(App, l.Location, SelectedDrive.Volume.Root, AppServices.Settings.TargetFolderName),
                l.Location.SizeBytes))
            .ToList();
    }

    private void UpdateMovePlan()
    {
        var items = PlannedItems();
        long bytes = items.Sum(i => i.Bytes ?? 0);
        var drive = SelectedDrive is null ? "?" : Fmt.Drive(SelectedDrive.Volume.Root);
        MoveButtonText = L10n.F("Details_MoveTo", drive);
        CanMove = items.Count > 0 && App is { Rating: not Rating.NotMovable, Kind: AppKind.Desktop };
        StoreMoveText = L10n.F("Details_StoreMoveTo", drive);
        CanMoveStoreApp = !IsStoreMoving && App is { Kind: AppKind.Store, PackageFamilyName: not null } && SelectedDrive is not null
                          && !string.Equals(System.IO.Path.GetPathRoot(App.InstallLocation ?? App.Locations.FirstOrDefault()?.Path ?? ""),
                              SelectedDrive.Volume.Root, StringComparison.OrdinalIgnoreCase);
        TargetPreview = items.Count switch
        {
            0 when SelectedDrive is null => L10n.T("Details_NoTargetDrive"),
            0 => L10n.T("Details_NothingToMove"),
            1 => L10n.F("Details_TargetOne", Fmt.Ltr(items[0].Target)),
            _ => L10n.F("Details_TargetMany", items.Count, Fmt.Bytes(bytes), Fmt.Ltr(System.IO.Path.GetDirectoryName(items[0].Target))),
        };
        TotalLabel = App is null ? string.Empty : L10n.F("Details_TotalOn", Fmt.DriveOf(App.Locations.FirstOrDefault()?.Path ?? "C:\\"));
        _ = RunChecksAsync(items);
    }

    /// <summary>Runs the same safety checks the move will run, for every planned folder, and merges the results.</summary>
    private async Task RunChecksAsync(IReadOnlyList<MoveItem> items)
    {
        _checksCts?.Cancel();
        var cts = _checksCts = new CancellationTokenSource();
        Checks.Clear();
        NeedsAdmin = false;
        AdminByHelper = false;
        if (items.Count == 0)
        {
            IsChecking = false;
            ChecksSummary = L10n.T("Details_ChecksNothing");
            ChecksPassed = false;
            return;
        }

        IsChecking = true;
        ChecksSummary = L10n.T("Details_ChecksRunning");
        var options = AppServices.MoveOptions;
        List<PreflightResult> results;
        try
        {
            results = await Task.Run(() => items.Select(i => PreflightChecker.Check(i.Source, i.Target, options)).ToList(), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested) return;

        // With the installed helper, what the app can't read or change itself is done with administrator rights.
        bool helper = AppServices.HelperPath is not null && !ShellActions.IsAdministrator();
        foreach (var group in results.SelectMany(r => r.Checks).GroupBy(c => c.Name))
        {
            bool adminOnly = helper && group.Key == "Everything can be read";
            var failed = group.FirstOrDefault(c => !c.Passed && c.Severity == CheckSeverity.Error && !adminOnly);
            var warned = group.FirstOrDefault(c => !c.Passed && (c.Severity == CheckSeverity.Warning || adminOnly));
            var shown = failed ?? warned ?? group.First();
            Checks.Add(new CheckItemViewModel
            {
                Title = CheckTitle(group.Key),
                Detail = adminOnly && warned is not null ? L10n.T("Check_ReadableAdmin") : shown.Detail,
                State = failed is not null ? CheckState.Failed : warned is not null ? CheckState.Warning : CheckState.Passed,
            });
        }
        int failures = Checks.Count(c => c.State == CheckState.Failed);
        ChecksPassed = failures == 0;
        ChecksSummary = failures == 0 ? L10n.F("Details_ChecksPassed", Checks.Count) : L10n.F("Details_ChecksFailed", failures);
        NeedsAdmin = !ShellActions.IsAdministrator() &&
                     (results.Any(r => r.Checks.Any(c => c.Name == "Everything can be read" && !c.Passed))
                      || items.Any(i => SpaceShift.Core.Elevation.ElevatedOperations.NeedsAdministrator(i.Source)));
        AdminByHelper = NeedsAdmin && helper;
        CanMove = CanMove && ChecksPassed;
        IsChecking = false;
    }

    /// <summary>Check names come from the engine in English; show them in the app's language.</summary>
    public static string CheckTitle(string name) => name switch
    {
        "Paths are valid" => L10n.T("Check_PathsValid"),
        "No links on the way" => L10n.T("Check_NoLinks"),
        "Protected target" => L10n.T("Check_ProtectedTarget"),
        "Only administrators can change it" => L10n.T("Check_AdminOnly"),
        "Not backed up by OneDrive" => L10n.T("Check_OneDrive"),
        "Folder exists" => L10n.T("Check_FolderExists"),
        "Not already moved" => L10n.T("Check_NotMoved"),
        "Safe to move" => L10n.T("Check_SafeToMove"),
        "Target is allowed" => L10n.T("Check_TargetAllowed"),
        "Target is free" => L10n.T("Check_TargetFree"),
        "Target drive is ready" => L10n.T("Check_DriveReady"),
        "Internal drive" => L10n.T("Check_InternalDrive"),
        "NTFS drive" => L10n.T("Check_Ntfs"),
        "Different drive" => L10n.T("Check_DifferentDrive"),
        "Everything can be read" => L10n.T("Check_Readable"),
        "Enough space" => L10n.T("Check_Space"),
        "Not in use" => L10n.T("Check_NotInUse"),
        _ => name,
    };

    /// <summary>Asks Windows to move this Store app to the selected drive.</summary>
    public async Task<bool> MoveStoreAppAsync()
    {
        if (App?.PackageFamilyName is not { } family || SelectedDrive is null) return false;
        IsStoreMoving = true;
        CanMoveStoreApp = false;
        ShowStoreResult = false;
        StoreProgress = 0;
        try
        {
            var progress = new Progress<MoveProgress>(p => StoreProgress = p.BytesTotal == 0 ? 0 : 100.0 * p.BytesDone / p.BytesTotal);
            var result = await SpaceShift.Core.StoreApps.StoreAppMover.MoveAsync(AppServices.Journal, family, SelectedDrive.Volume.Root, progress);
            StoreResultSeverity = result.Succeeded ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning;
            StoreResultMessage = result.Succeeded ? L10n.F("Details_StoreMoved", Fmt.Drive(SelectedDrive.Volume.Root)) : result.Message;
            ShowStoreResult = true;
            return result.Succeeded;
        }
        finally
        {
            IsStoreMoving = false;
        }
    }

    public MoveRequest? BuildRequest()
    {
        if (App is null) return null;
        var items = PlannedItems();
        return items.Count == 0 ? null : new MoveRequest(App.Name, App.Id, items, AppServices.MoveOptions);
    }
}
