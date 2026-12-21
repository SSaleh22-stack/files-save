using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FilesSave.App.Controls;
using FilesSave.App.Localization;
using FilesSave.App.Services;
using FilesSave.Core.Journal;
using FilesSave.Core.Moving;
using Microsoft.UI.Xaml.Controls;

namespace FilesSave.App.ViewModels;

public sealed class OperationItemViewModel
{
    public OperationItemViewModel(Operation op, LinkHealth? health)
    {
        Operation = op;
        When = Fmt.When(op.CreatedUtc);
        var folder = Path.GetFileName(op.Kind == OperationKind.Move ? op.Source : op.Target);
        Title = op.Kind == OperationKind.Move
            ? (op.State is OperationState.Rejected or OperationState.RolledBack or OperationState.NeedsAttention
                ? L10n.F("History_MoveStopped", folder) : L10n.F("History_Moved", folder))
            : L10n.F("History_BroughtBack", folder);
        Detail = Fmt.Ltr($"{op.Source} → {op.Target}");
        Size = op.Bytes is null ? "—" : Fmt.Bytes(op.Bytes.Value);
        Glyph = op.Kind == OperationKind.BringBack ? "\uE7A7"
            : op.State is OperationState.Completed or OperationState.BroughtBack ? "\uE72A" : "\uE7BA";

        (ResultText, ResultTone) = op.State switch
        {
            OperationState.Completed when health is { } h && h != LinkHealth.Ok => (L10n.T("History_Broken"), BadgeTone.Caution),
            OperationState.Completed => (L10n.T("History_Completed"), BadgeTone.Success),
            OperationState.BroughtBack => (L10n.T("History_Undone"), BadgeTone.Neutral),
            OperationState.RolledBack => (L10n.T("History_RolledBack"), BadgeTone.Caution),
            OperationState.Rejected => (L10n.T("History_Stopped"), BadgeTone.Caution),
            OperationState.NeedsAttention => (L10n.T("History_NeedsAttention"), BadgeTone.Critical),
            _ => (L10n.T("History_InProgress"), BadgeTone.Info),
        };
        CanBringBack = op.Kind == OperationKind.Move && op.State == OperationState.Completed && health == LinkHealth.Ok;
        ActionText = CanBringBack ? L10n.T("History_BringBack") : L10n.T("History_Details");
        IsProblem = op.State is OperationState.NeedsAttention or OperationState.Rejected or OperationState.RolledBack
                    || (health is { } hh && hh != LinkHealth.Ok);
    }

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
            .Select(op => new OperationItemViewModel(op, health.TryGetValue(op.Id, out var h) ? h.Status : null))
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
            1 => _all.Where(i => i.Operation.Kind == OperationKind.Move),
            2 => _all.Where(i => i.Operation.Kind == OperationKind.BringBack),
            3 => _all.Where(i => i.IsProblem),
            _ => _all,
        };
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        IsEmpty = Items.Count == 0;
    }
}
