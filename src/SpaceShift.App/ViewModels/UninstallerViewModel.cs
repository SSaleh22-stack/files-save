using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Scanning;
using SpaceShift.Core.Uninstalling;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.ViewModels;

/// <summary>One app in the list.</summary>
public sealed class UninstallRow(InstalledApp app)
{
    public InstalledApp App { get; } = app;
    public string DisplayName => Fmt.Isolate(App.Name);
    public string Publisher => App.Publisher ?? string.Empty;
    public string TypeText => Fmt.AppType(App);
    public string Installed => App.InstallDate?.ToString("d MMM yyyy") ?? "—";
    public long Bytes { get; } = app.TotalSizeBytes ?? app.EstimatedSizeBytes ?? 0;
    public string Size => Bytes > 0 ? Fmt.Bytes(Bytes) : "—";
    public bool CanUninstall { get; } = UninstallCommand.IsOffered(app);
    /// <summary>What a screen reader calls the button, which looks the same in every row.</summary>
    public string ButtonName => L10n.T("Un_Uninstall") + " " + App.Name;
}

/// <summary>One thing the app left behind.</summary>
public sealed partial class TraceRow : ObservableObject
{
    public TraceRow(AppTrace trace)
    {
        Trace = trace;
        IsSelected = trace.IsSuggested;
    }

    public AppTrace Trace { get; }
    public string PathText => Fmt.Ltr(Trace.Path);
    public string Title => Trace.IsShortcut ? L10n.T("Un_Shortcut") : Fmt.Kind(Trace.Kind);
    public string Note => Trace.MayHoldOwnFiles ? L10n.T("Un_NoteOwnFiles")
        : Trace.Confidence == Confidence.Likely ? L10n.T("Un_NoteLikely")
        : Trace.Kind == LocationKind.UserFiles ? L10n.T("Un_NoteUserFiles")
        : Trace.MoveId is not null ? L10n.T("Un_NoteMoved") : string.Empty;
    public string BadgeText => L10n.T(Trace.Confidence == Confidence.Confirmed ? "Un_BadgeSure" : "Un_BadgeMaybe");
    public BadgeTone BadgeTone => Trace.IsSuggested ? BadgeTone.Success : BadgeTone.Caution;
    public string Size => Fmt.Bytes(Trace.Bytes);

    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public enum UninstallStep { Idle, Uninstalling, Looking, Review, Removing }

/// <summary>Uninstalls one app at a time: its own uninstaller first, then what it left behind.</summary>
public sealed partial class UninstallerViewModel : ObservableObject
{
    private List<UninstallRow> _all = new();
    private InstalledApp? _app;
    private UninstallStage _stage;
    private bool _needsRestart;
    private IReadOnlyList<Operation> _adminMoves = [];
    private CancellationTokenSource? _stop;

    public ObservableCollection<UninstallRow> Apps { get; } = new();
    public ObservableCollection<TraceRow> Traces { get; } = new();

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    /// <summary>0 = largest first, 1 = by name, 2 = newest first.</summary>
    [ObservableProperty] public partial int SortIndex { get; set; }
    [ObservableProperty] public partial string CountText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsScanning { get; set; }

    [ObservableProperty] public partial UninstallStep Step { get; set; }
    [ObservableProperty] public partial bool ShowList { get; set; } = true;
    [ObservableProperty] public partial bool ShowProgress { get; set; }
    [ObservableProperty] public partial bool ShowReview { get; set; }
    [ObservableProperty] public partial bool CanStopWaiting { get; set; }
    [ObservableProperty] public partial string ProgressTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ProgressDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial string ReviewTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasSelection { get; set; }

    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanOpenBin { get; set; }

    // ---- the list

    public void Load()
    {
        var inventory = AppServices.Inventory;
        IsScanning = inventory.IsScanning || inventory.IsMeasuring;
        // SpaceShift can't uninstall itself while it runs; Windows' own Installed apps page does that.
        _all = inventory.Apps.Where(a => a.Id != "demo" && !(a.Name is "SpaceShift" or "Files Save")).Select(a => new UninstallRow(a)).ToList();
        Apply();
    }

    /// <summary>The page was opened, perhaps in another language than before.</summary>
    public void Refresh()
    {
        if (Step == UninstallStep.Idle) ShowResult = false;
        Load();
        UpdateStep();
        // New lines, so their text is made again.
        var rows = Traces.Select(t => (t.Trace, t.IsSelected)).ToList();
        ShowTraces(rows);
    }

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnSortIndexChanged(int value) => Apply();

    private void Apply()
    {
        var text = SearchText.Trim();
        var items = _all.Where(i => text.Length == 0 || i.App.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                                    || i.Publisher.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        items = SortIndex switch
        {
            1 => items.OrderBy(i => i.App.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => items.OrderByDescending(i => i.App.InstallDate ?? DateOnly.MinValue).ThenBy(i => i.App.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => items.OrderByDescending(i => i.Bytes).ThenBy(i => i.App.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var list = items.ToList();
        Apps.Clear();
        foreach (var i in list) Apps.Add(i);
        IsEmpty = list.Count == 0 && !IsScanning;
        CountText = L10n.F("Apps_Showing", list.Count, _all.Count);
    }

    // ---- uninstalling

    /// <summary>Folders of the app that only the helper may touch, because it moved them.</summary>
    public static IReadOnlyList<Operation> AdminMovesOf(InstalledApp app) => AppServices.Journal.List(100_000)
        .Where(o => o.Kind == OperationKind.Move && o.State == OperationState.Completed && ElevatedTag.IsMirror(o.Tag)
                    && app.Locations.Select(l => l.Path).Append(app.InstallLocation).OfType<string>().Any(p => PathSafety.AreSame(p, o.Source))).ToList();

    public async Task UninstallAsync(InstalledApp app)
    {
        if (Step != UninstallStep.Idle) return;
        (_app, _stage, _needsRestart, _adminMoves) = (app, UninstallStage.Running, false, []);
        Traces.Clear();
        ShowResult = false;
        using var stop = _stop = new CancellationTokenSource();
        SetStep(UninstallStep.Uninstalling);
        try
        {
            var stage = new Progress<UninstallStage>(s =>
            {
                _stage = s;
                UpdateStep();
            });
            var result = await AppUninstaller.UninstallAsync(app, stage, null, stop.Token);
            if (result.Outcome != UninstallOutcome.Uninstalled)
            {
                Finish(result.Outcome is UninstallOutcome.Cancelled or UninstallOutcome.StillInstalled ? InfoBarSeverity.Informational : InfoBarSeverity.Warning,
                    L10n.F("Un_Cancelled", Name), result.Outcome == UninstallOutcome.Failed ? L10n.F("Un_FailedDetail", Fmt.Isolate(result.Error ?? "?"))
                        : L10n.T("Un_" + result.Outcome + "Detail"));
                return;
            }

            _needsRestart = result.NeedsRestart;
            SearchText = string.Empty; // It most likely named the app that is gone now.
            var journal = AppServices.Journal;
            var op = journal.Create(OperationKind.Uninstall, app.InstallLocation ?? app.Name, string.Empty, new MoveOptions(), tag: app.Name);
            journal.Advance(op.Id, OperationState.Completed);

            SetStep(UninstallStep.Looking);
            var scan = await Task.Run(() => NewFinder(app).Find());
            _adminMoves = scan.AdminMoves;
            if (scan.Traces.Count == 0)
            {
                Finish(InfoBarSeverity.Success, L10n.F("Un_DoneClean", Name), Notes(L10n.T("Un_DoneCleanDetail")));
                return;
            }
            ShowTraces(scan.Traces.Select(t => (t, t.IsSuggested)));
            SetStep(UninstallStep.Review);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Uninstalling failed", ex);
            bool looking = Step == UninstallStep.Looking;
            Finish(InfoBarSeverity.Warning, L10n.F(looking ? "Un_DoneClean" : "Un_Cancelled", Name), L10n.F(looking ? "Un_ScanFailed" : "Un_FailedDetail", ex.Message));
        }
        finally
        {
            _stop = null;
        }
        // The app is gone from the list, whatever happens to what it left.
        _ = AppServices.Inventory.RefreshAsync();
    }

    public void StopWaiting() => _stop?.Cancel();

    private string Name => Fmt.Isolate(_app?.Name);

    /// <summary>Looks at what is installed now, not at the list on screen.</summary>
    private static AppTraceFinder NewFinder(InstalledApp app)
    {
        var installed = new AppInventory(AppServices.Rules).Scan();
        // An empty list means the scan failed: then nothing would be known to be in use.
        if (installed.Count == 0) throw new InvalidOperationException("Windows' list of installed apps couldn't be read.");
        return new AppTraceFinder(app, installed, AppServices.Journal);
    }

    // ---- what it left behind

    private void ShowTraces(IEnumerable<(AppTrace Trace, bool IsSelected)> traces)
    {
        Traces.Clear();
        foreach (var (trace, selected) in traces)
        {
            var row = new TraceRow(trace) { IsSelected = selected };
            row.PropertyChanged += (_, _) => UpdateSelection();
            Traces.Add(row);
        }
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var selected = Traces.Where(t => t.IsSelected).ToList();
        HasSelection = selected.Count > 0;
        SelectedText = HasSelection ? L10n.F("Cleanup_Selected", selected.Count, Fmt.Bytes(selected.Sum(t => t.Trace.Bytes))) : L10n.T("Cleanup_NothingSelected");
    }

    public void SelectAll()
    {
        foreach (var t in Traces) t.IsSelected = true;
    }

    public void Keep()
    {
        if (Step == UninstallStep.Review) Finish(InfoBarSeverity.Success, L10n.F("Un_DoneKept", Name), Notes(null));
    }

    public async Task RemoveAsync(IntPtr window)
    {
        if (Step != UninstallStep.Review || _app is not { } app || Traces.Where(t => t.IsSelected).Select(t => t.Trace).ToList() is not { Count: > 0 } chosen) return;
        SetStep(UninstallStep.Removing);
        try
        {
            if (app.Kind == AppKind.Desktop && await Task.Run(() => Win32AppScanner.IsListed(app)))
            {
                Finish(InfoBarSeverity.Informational, L10n.F("Un_Cancelled", Name), L10n.T("Un_StillInstalledDetail"));
                return;
            }
            var finder = await Task.Run(() => NewFinder(app));
            var results = await TraceRemover.RemoveAsync(chosen, finder, AppServices.Journal, window);
            long bytes = results.Where(r => r.Outcome == TraceOutcome.Removed).Sum(r => r.Trace.Bytes);
            var problems = results.Where(r => r.Outcome is not (TraceOutcome.Removed or TraceOutcome.AlreadyGone))
                .Select(r => L10n.F("Un_Left_" + r.Outcome, Fmt.Ltr(r.Trace.Path))).ToList();
            bool recycled = results.Any(r => r.Outcome == TraceOutcome.Removed);
            Finish(problems.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                results.Any(r => !r.IsGone) ? L10n.F("Un_NotAllRemoved", Name)
                    : recycled ? L10n.F("Un_DoneRemoved", Name, Fmt.Bytes(bytes)) : L10n.F("Un_DoneClean", Name),
                Notes(recycled ? L10n.T("Un_DoneRemovedDetail") : null, problems), recycled);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Removing what an app left behind failed", ex);
            Finish(InfoBarSeverity.Error, L10n.F("Un_NotAllRemoved", Name), ex.Message);
        }
    }

    /// <summary>The result's text, one thing per line.</summary>
    private string Notes(string? first, IEnumerable<string>? more = null) => string.Join("\n",
        new[] { first, _needsRestart ? L10n.T("Un_Restart") : null }.OfType<string>()
            .Concat(_adminMoves.Select(m => L10n.F("Un_AdminMoveLeft", Fmt.Ltr(m.Target)))).Concat(more ?? []));

    // ---- steps

    private void Finish(InfoBarSeverity severity, string title, string message, bool canOpenBin = false)
    {
        (ResultSeverity, ResultTitle, ResultMessage, CanOpenBin) = (severity, title, message, canOpenBin);
        Traces.Clear();
        SetStep(UninstallStep.Idle);
        ShowResult = true;
    }

    private void SetStep(UninstallStep step)
    {
        Step = step;
        UpdateStep();
    }

    private void UpdateStep()
    {
        ShowList = Step == UninstallStep.Idle;
        ShowReview = Step == UninstallStep.Review;
        ShowProgress = !ShowList && !ShowReview;
        CanStopWaiting = Step == UninstallStep.Uninstalling && _app?.Kind == AppKind.Desktop && _stage != UninstallStage.Finishing;
        ReviewTitle = L10n.F("Un_ReviewTitle", Name);
        (ProgressTitle, ProgressDetail) = Step switch
        {
            UninstallStep.Uninstalling => (L10n.F("Un_Running", Name), _app?.Kind == AppKind.Store ? L10n.T("Un_RunningStore") : _stage switch
            {
                UninstallStage.Closed => L10n.T("Un_ClosedDetail"),
                UninstallStage.Finishing => L10n.T("Un_FinishingDetail"),
                _ => L10n.T("Un_RunningDetail"),
            }),
            UninstallStep.Looking => (L10n.F("Un_Looking", Name), L10n.T("Un_LookingDetail")),
            UninstallStep.Removing => (L10n.T("Un_Removing"), L10n.T("Un_RemovingDetail")),
            _ => (string.Empty, string.Empty),
        };
    }
}
