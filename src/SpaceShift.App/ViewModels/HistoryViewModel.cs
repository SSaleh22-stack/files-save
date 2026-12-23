using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.ViewModels;

public sealed class OperationItemViewModel
{
    public OperationItemViewModel(Operation op, HealthItem? healthItem)
    {
        Operation = op;
        var health = healthItem?.Status;
        HealthDetail = healthItem is { Status: not LinkHealth.Ok } ? healthItem.Detail : null;
        RepairPlan = healthItem is { Status: not LinkHealth.Ok } ? LinkRepair.Plan(healthItem) : null;
        When = Fmt.When(op.CreatedUtc);
        var folder = Path.GetFileName(op.Kind == OperationKind.Move ? op.Source : op.Target);
        bool stopped = op.State is OperationState.Rejected or OperationState.RolledBack or OperationState.NeedsAttention;
        Title = op.Kind switch
        {
            OperationKind.Move => stopped ? L10n.F("History_MoveStopped", folder) : L10n.F("History_Moved", folder),
            OperationKind.BringBack => L10n.F("History_BroughtBack", folder),
            OperationKind.MoveUserFolder when op.RelatedId is not null => L10n.F("History_FolderBack", FolderName(op.Tag)),
            OperationKind.MoveUserFolder => stopped ? L10n.F("History_MoveStopped", FolderName(op.Tag)) : L10n.F("History_FolderMoved", FolderName(op.Tag)),
            OperationKind.MoveStoreApp => stopped ? L10n.F("History_MoveStopped", StoreName(op.Tag)) : L10n.F("History_Moved", StoreName(op.Tag)),
            OperationKind.Cleanup => L10n.F("History_Cleaned", CleanupName(op.Tag)),
            OperationKind.Uninstall => L10n.F("History_Uninstalled", Fmt.Isolate(op.Tag)),
            OperationKind.Recycle => L10n.F("History_Recycled", Fmt.Isolate(op.Tag)),
            OperationKind.ResetDrive => L10n.F(stopped ? "History_DriveResetStopped" : "History_DriveReset", Fmt.Drive(op.Source)),
            _ => op.Kind.ToString(),
        };
        Detail = Fmt.Ltr(op.Kind is OperationKind.Cleanup or OperationKind.Recycle or OperationKind.Uninstall ? op.Source : $"{op.Source} → {op.Target}");
        Size = op.Bytes is null ? "—" : Fmt.Bytes(op.Bytes.Value);
        Glyph = op.Kind switch
        {
            OperationKind.BringBack => "\uE7A7",
            OperationKind.MoveUserFolder when op.RelatedId is not null => "\uE7A7",
            OperationKind.Cleanup or OperationKind.Recycle => "\uE74D",
            OperationKind.Uninstall => "\uECC9",
            OperationKind.ResetDrive => "\uE88E",
            OperationKind.MoveStoreApp => "\uE719",
            _ when op.State is OperationState.Completed or OperationState.BroughtBack or OperationState.Removed => "\uE72A",
            _ => "\uE7BA",
        };

        (ResultText, ResultTone) = op.State switch
        {
            OperationState.Completed when health is { } h && h != LinkHealth.Ok => (L10n.T("History_Broken"), BadgeTone.Caution),
            OperationState.Completed => (L10n.T("History_Completed"), BadgeTone.Success),
            OperationState.BroughtBack => (L10n.T("History_Undone"), BadgeTone.Neutral),
            OperationState.Removed => (L10n.T("State_Removed"), BadgeTone.Neutral),
            OperationState.RolledBack => (L10n.T("History_RolledBack"), BadgeTone.Caution),
            OperationState.Rejected => (L10n.T("History_Stopped"), BadgeTone.Caution),
            OperationState.NeedsAttention => (L10n.T("History_NeedsAttention"), BadgeTone.Critical),
            _ => (L10n.T("History_InProgress"), BadgeTone.Info),
        };
        CanBringBack = op.Kind == OperationKind.Move && op.State == OperationState.Completed && health == LinkHealth.Ok;
        CanMoveFolderBack = op.Kind == OperationKind.MoveUserFolder && op.RelatedId is null && op.State == OperationState.Completed;
        ActionText = CanRepair ? L10n.T("History_Repair")
            : CanBringBack ? L10n.T("History_BringBack")
            : CanMoveFolderBack ? L10n.T("Folders_MoveBack")
            : L10n.T("History_Details");
        IsProblem = op.State is OperationState.NeedsAttention or OperationState.Rejected or OperationState.RolledBack
                    || (health is { } hh && hh != LinkHealth.Ok);
    }

    private static string FolderName(string? tag) => tag is null ? "?" : L10n.T("Folder_" + tag);

    private static string StoreName(string? fullName) =>
        Fmt.Isolate(fullName is null ? "?" : fullName.Split('_')[0].Split('.').Last());

    private static string CleanupName(string? tag)
    {
        if (tag is null) return "?";
        var key = "CacheName_" + tag.Replace('-', '_');
        var text = L10n.T(key);
        return text == $"[{key}]" ? Fmt.Isolate(tag) : text;
    }

    public bool CanMoveFolderBack { get; }
    public RepairPlan? RepairPlan { get; }
    public bool CanRepair => RepairPlan is not null;
    public string? HealthDetail { get; }

    public Operation Operation { get; }
    public long Id => Operation.Id;
    public string When { get; }
    public string Title { get; }
    public string Detail { get; }
    public string Size { get; }
    public string Glyph { get; }
    public string ResultText { get; }
    public BadgeTone ResultTone { get; }
    public bool CanBringBack { get; }
    public string ActionText { get; }
    public bool IsProblem { get; }
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private List<OperationItemViewModel> _all = new();

    public ObservableCollection<OperationItemViewModel> Items { get; } = new();

    [ObservableProperty] public partial int FilterIndex { get; set; }
    [ObservableProperty] public partial InfoBarSeverity HealthSeverity { get; set; }
    [ObservableProperty] public partial string HealthTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string HealthMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowHealth { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public void Load()
    {
        var journal = AppServices.Journal;
        var health = HealthChecker.Check(journal).ToDictionary(h => h.Move.Id);
        _all = journal.List(500)
            .Select(op => new OperationItemViewModel(op, health.TryGetValue(op.Id, out var h) ? h : null))
            .ToList();

        int broken = health.Values.Count(h => h.Status != LinkHealth.Ok);
        ShowHealth = health.Count > 0;
        HealthSeverity = broken == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        HealthTitle = broken == 0 ? L10n.T("History_HealthOkTitle") : L10n.F("History_HealthBrokenTitle", broken);
        HealthMessage = broken == 0
            ? L10n.F("History_HealthOkMessage", health.Count, DateTime.Now.ToString("t"))
            : string.Join(" · ", health.Values.Where(h => h.Status != LinkHealth.Ok).Select(h => h.Detail));
        Apply();
    }

    partial void OnFilterIndexChanged(int value) => Apply();

    private void Apply()
    {
        IEnumerable<OperationItemViewModel> items = FilterIndex switch
        {
            1 => _all.Where(i => i.Operation.Kind is OperationKind.Move or OperationKind.MoveStoreApp
                                 || (i.Operation.Kind == OperationKind.MoveUserFolder && i.Operation.RelatedId is null)),
            2 => _all.Where(i => i.Operation.Kind == OperationKind.BringBack
                                 || (i.Operation.Kind == OperationKind.MoveUserFolder && i.Operation.RelatedId is not null)),
            3 => _all.Where(i => i.IsProblem),
            _ => _all,
        };
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        IsEmpty = Items.Count == 0;
    }
}
