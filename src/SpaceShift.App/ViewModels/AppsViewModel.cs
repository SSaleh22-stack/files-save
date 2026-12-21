using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Models;
using SpaceShift.Core.Planning;

namespace SpaceShift.App.ViewModels;

/// <summary>Special queries other pages can open the Apps page with.</summary>
public static class AppsQuery
{
    public const string SafeOnSystemDrive = "query:safe-on-system";
}

public sealed class AppItemViewModel
{
    public AppItemViewModel(InstalledApp app)
    {
        App = app;
        var program = app.Locations.Where(l => l.Kind == LocationKind.Program).Sum(l => l.SizeBytes ?? 0);
        var data = app.Locations.Where(l => l.Kind != LocationKind.Program).Sum(l => l.SizeBytes ?? 0);
        bool measured = app.Locations.All(l => l.SizeBytes.HasValue);
        TotalBytes = app.TotalSizeBytes ?? (measured ? 0 : -1);
        ProgramSize = app.Locations.Any(l => l.Kind == LocationKind.Program) ? (measured ? Fmt.Bytes(program) : "…") : "—";
        DataSize = app.Locations.Any(l => l.Kind != LocationKind.Program) ? (measured ? Fmt.Bytes(data) : "…") : "—";
        TotalSize = app.Locations.Count == 0 ? "—" : measured ? Fmt.Bytes(app.TotalSizeBytes ?? 0) : "…";

        var main = app.Locations.FirstOrDefault(l => l.Kind == LocationKind.Program) ?? app.Locations.FirstOrDefault();
        var physical = main?.LinkTarget ?? main?.Path ?? app.InstallLocation;
        DriveRoot = physical is null ? null : Path.GetPathRoot(physical);
        LocationText = DriveRoot is null ? "—"
            : Fmt.Drive(DriveRoot) + (app.Locations.Any(l => l.IsLink) ? " · " + L10n.T("Apps_Linked") : string.Empty);
    }

    public InstalledApp App { get; }
    public bool IsNew => AppServices.Inventory.IsNew(App);
    public string Id => App.Id;
    public string Name => App.Name;
    public string DisplayName => Fmt.Isolate(App.Name);
    public string Publisher => App.Publisher ?? string.Empty;
    public string TypeText => Fmt.AppType(App);
    public string LocationText { get; }
    public string? DriveRoot { get; }
    public string ProgramSize { get; }
    public string DataSize { get; }
    public string TotalSize { get; }
    public long TotalBytes { get; }
    public string RatingText => Fmt.Rating(App.Rating);
    public BadgeTone RatingTone => Fmt.RatingTone(App.Rating);
}

public sealed record FilterOption(string Key, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class AppsViewModel : ObservableObject
{
    private List<AppItemViewModel> _all = new();

    public ObservableCollection<AppItemViewModel> Items { get; } = new();
    public ObservableCollection<FilterOption> DriveOptions { get; } = new();
    public IReadOnlyList<FilterOption> TypeOptions { get; } =
    [
        new("all", L10n.T("Apps_AllTypes")), new("desktop", L10n.T("AppType_Desktop")), new("store", L10n.T("AppType_Store")),
    ];
    public IReadOnlyList<FilterOption> StatusOptions { get; } =
    [
        new("all", L10n.T("Apps_AllStatuses")), new("safe", L10n.T("Rating_Safe")), new("caution", L10n.T("Rating_Caution")),
        new("notmovable", L10n.T("Rating_NotMovable")), new("moved", L10n.T("Rating_Moved")), new("new", L10n.T("Apps_NewFilter")),
    ];
    public IReadOnlyList<FilterOption> SortOptions { get; } =
    [
        new("size", L10n.T("Apps_SortSize")), new("name", L10n.T("Apps_SortName")),
    ];

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial FilterOption? SelectedDrive { get; set; }
    [ObservableProperty] public partial FilterOption? SelectedType { get; set; }
    [ObservableProperty] public partial FilterOption? SelectedStatus { get; set; }
    [ObservableProperty] public partial FilterOption? SelectedSort { get; set; }
    [ObservableProperty] public partial string CountText { get; set; } = string.Empty;
    [ObservableProperty] public partial string Subtitle { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    private bool _suspend;

    public AppsViewModel()
    {
        _suspend = true;
        SelectedType = TypeOptions[0];
        SelectedStatus = StatusOptions[0];
        SelectedSort = SortOptions[0];
        _suspend = false;
    }

    public void ApplyQuery(string? query)
    {
        if (string.IsNullOrEmpty(query)) return;
        _suspend = true;
        if (query == AppsQuery.SafeOnSystemDrive)
        {
            SelectedStatus = StatusOptions.First(o => o.Key == "safe");
            SelectedSort = SortOptions[0];
            _pendingDrive = Path.GetPathRoot(Environment.SystemDirectory);
        }
        else
        {
            SearchText = query;
        }
        _suspend = false;
    }

    private string? _pendingDrive;

    public void Load()
    {
        var inventory = AppServices.Inventory;
        IsBusy = inventory.IsScanning || inventory.IsMeasuring;
        _all = inventory.Apps.Select(a => new AppItemViewModel(a)).ToList();

        var current = SelectedDrive?.Key ?? _pendingDrive ?? "all";
        _suspend = true;
        DriveOptions.Clear();
        DriveOptions.Add(new FilterOption("all", L10n.T("Apps_AllDrives")));
        foreach (var root in _all.Select(i => i.DriveRoot).Where(r => r is not null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r))
            DriveOptions.Add(new FilterOption(root!, Fmt.Drive(root)));
        SelectedDrive = DriveOptions.FirstOrDefault(o => string.Equals(o.Key, current, StringComparison.OrdinalIgnoreCase)) ?? DriveOptions[0];
        _pendingDrive = null;
        _suspend = false;

        var byDrive = _all.Where(i => i.DriveRoot is not null && i.TotalBytes > 0)
            .GroupBy(i => i.DriveRoot!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => L10n.F("Apps_OnDrive", Fmt.Bytes(g.Sum(i => i.TotalBytes)), Fmt.Drive(g.Key)));
        Subtitle = inventory.HasScanned
            ? string.Join(" · ", new[] { L10n.F("Apps_Count", _all.Count) }.Concat(byDrive))
            : L10n.T("Home_Scanning");
        Apply();
    }

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnSelectedDriveChanged(FilterOption? value) => Apply();
    partial void OnSelectedTypeChanged(FilterOption? value) => Apply();
    partial void OnSelectedStatusChanged(FilterOption? value) => Apply();
    partial void OnSelectedSortChanged(FilterOption? value) => Apply();

    private void Apply()
    {
        if (_suspend) return;
        IEnumerable<AppItemViewModel> items = _all;
        var text = SearchText.Trim();
        if (text.Length > 0)
            items = items.Where(i => i.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                                     || i.Publisher.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        if (SelectedDrive is { Key: not "all" } drive)
            items = items.Where(i => string.Equals(i.DriveRoot, drive.Key, StringComparison.OrdinalIgnoreCase));
        if (SelectedType is { Key: not "all" } type)
            items = items.Where(i => type.Key == "store" ? i.App.Kind == AppKind.Store : i.App.Kind == AppKind.Desktop);
        if (SelectedStatus is { Key: not "all" } status)
            items = items.Where(i => status.Key switch
            {
                "safe" => i.App.Rating == Rating.Safe,
                "caution" => i.App.Rating == Rating.Caution,
                "notmovable" => i.App.Rating == Rating.NotMovable,
                "new" => i.IsNew,
                _ => i.App.Rating == Rating.Moved,
            });
        items = SelectedSort?.Key == "name"
            ? items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            : items.OrderByDescending(i => i.TotalBytes).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase);

        var list = items.ToList();
        Items.Clear();
        foreach (var i in list) Items.Add(i);
        IsEmpty = list.Count == 0;
        CountText = L10n.F("Apps_Showing", list.Count, _all.Count);
    }
}
