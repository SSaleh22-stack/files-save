using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpaceShift.App.ViewModels;

public enum StepState { Upcoming, Current, Done, Failed }

/// <summary>One marker in the step bar at the top of the move page.</summary>
public sealed partial class StepViewModel(int number, string label, bool isLast) : ObservableObject
{
    public string Number { get; } = number.ToString();
    public string Label { get; } = label;
    public bool IsLast { get; } = isLast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CircleBackground), nameof(CircleBorder), nameof(ShowCheck), nameof(ShowCross),
        nameof(ShowNumber), nameof(NumberBrush), nameof(LabelBrush), nameof(ConnectorBrush), nameof(LabelWeight))]
    public partial StepState State { get; set; }

    public Brush CircleBackground => State switch
    {
        StepState.Done => Res.Brush("AccentFillColorDefaultBrush"),
        StepState.Failed => Res.Brush("SystemFillColorCriticalBrush"),
        _ => Res.Brush("CardBackgroundFillColorDefaultBrush"),
    };

    public Brush CircleBorder => State switch
    {
        StepState.Current => Res.Brush("AccentFillColorDefaultBrush"),
        StepState.Upcoming => Res.Brush("ControlStrongStrokeColorDefaultBrush"),
        _ => Res.Brush("SubtleFillColorTransparentBrush"),
    };

    public bool ShowCheck => State == StepState.Done;
    public bool ShowCross => State == StepState.Failed;
    public bool ShowNumber => State is StepState.Current or StepState.Upcoming;
    public Brush NumberBrush => Res.Brush(State == StepState.Current ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
    public Brush LabelBrush => Res.Brush(State == StepState.Upcoming ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
    public Windows.UI.Text.FontWeight LabelWeight => State == StepState.Current ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    public Brush ConnectorBrush => Res.Brush(State == StepState.Done ? "AccentFillColorDefaultBrush" : "ControlStrongStrokeColorDisabledBrush");
}

/// <summary>One line in the Steps card: a step of the engine and how it went.</summary>
public sealed partial class StepLineViewModel(string title, string detail) : ObservableObject
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(GlyphBrush), nameof(IsRunning), nameof(ShowGlyph))]
    public partial StepState State { get; set; }

    public bool IsRunning => State == StepState.Current;
    public bool ShowGlyph => State != StepState.Current;
    public string Glyph => State switch { StepState.Done => "\uE73E", StepState.Failed => "\uE711", _ => "\uEA3A" };
    public Brush GlyphBrush => Res.Brush(State switch
    {
        StepState.Done => "SystemFillColorSuccessBrush",
        StepState.Failed => "SystemFillColorCriticalBrush",
        _ => "ControlStrongStrokeColorDefaultBrush",
    });
}

public sealed partial class MoveViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<StepViewModel> Steps { get; } = new();
    public ObservableCollection<StepLineViewModel> Lines { get; } = new();

    [ObservableProperty] public partial string Title { get; set; } = string.Empty;
    [ObservableProperty] public partial string Subtitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string StageText { get; set; } = string.Empty;
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string PercentText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsIndeterminate { get; set; } = true;
    [ObservableProperty] public partial string BytesText { get; set; } = string.Empty;
    [ObservableProperty] public partial string FolderText { get; set; } = string.Empty;
    [ObservableProperty] public partial string SpeedText { get; set; } = "–";
    [ObservableProperty] public partial string EtaText { get; set; } = "–";
    [ObservableProperty] public partial bool IsRunning { get; set; }
    [ObservableProperty] public partial bool IsFinished { get; set; }
    [ObservableProperty] public partial bool CanCancel { get; set; }
    [ObservableProperty] public partial bool ShowSafeNote { get; set; } = true;
    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowRestartAsAdmin { get; set; }
    [ObservableProperty] public partial bool ShowReport { get; set; }

    public MoveRequest? Request { get; private set; }
    public bool IsBringBack => Request?.BringBackOperationId is not null;

    public void Prepare(MoveRequest request)
    {
        Request = request;
        bool back = IsBringBack;
        Title = back ? L10n.F("Move_TitleBack", request.AppName) : L10n.F("Move_Title", request.AppName);
        var first = request.Items[0];
        Subtitle = request.Items.Count == 1
            ? L10n.F("Move_FromTo", Fmt.DriveOf(first.Source), Fmt.Ltr(first.Target))
            : L10n.F("Move_FromToMany", request.Items.Count, Fmt.DriveOf(first.Source), Fmt.Ltr(Path.GetDirectoryName(first.Target)));

        string[] labels = back
            ? [L10n.T("Step_Check"), L10n.T("Step_CopyBack"), L10n.T("Step_Swap"), L10n.T("Step_Done")]
            : [L10n.T("Step_ChooseTarget"), L10n.T("Step_Check"), L10n.T("Step_CopyVerify"), L10n.T("Step_LinkTest"), L10n.T("Step_Done")];
        Steps.Clear();
        for (int i = 0; i < labels.Length; i++)
            Steps.Add(new StepViewModel(i + 1, labels[i], i == labels.Length - 1) { State = StepState.Upcoming });
        if (!back) Steps[0].State = StepState.Done;

        Lines.Clear();
        Lines.Add(new StepLineViewModel(L10n.T("Line_Checks"), L10n.T("Line_ChecksDetail")));
        Lines.Add(new StepLineViewModel(L10n.T(back ? "Line_CopyBack" : "Line_Copy"), L10n.T(request.Options.Verify == VerifyMode.Hashes ? "Line_CopyDetailHash" : "Line_CopyDetail")));
        Lines.Add(new StepLineViewModel(L10n.T(back ? "Line_RemoveLink" : "Line_Link"), L10n.T(back ? "Line_RemoveLinkDetail" : "Line_LinkDetail")));
        Lines.Add(new StepLineViewModel(L10n.T("Line_Test"), L10n.T("Line_TestDetail")));
        Lines.Add(new StepLineViewModel(L10n.T(back ? "Line_CleanBack" : "Line_Clean"), L10n.T(request.Options.KeepBackup && !back ? "Line_CleanKeep" : "Line_CleanDetail")));
    }

    public void Cancel()
    {
        if (_cts is null || !CanCancel) return;
        CanCancel = false;
        StageText = L10n.T("Move_Cancelling");
        _cts.Cancel();
    }

    public async Task RunAsync()
    {
        if (Request is null || IsRunning || IsFinished) return;
        var request = Request;
        bool back = IsBringBack;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        CanCancel = true;
        AppServices.Window?.SetNavigationLocked(true);

        var engine = AppServices.CreateEngine();
        long total = Math.Max(1, request.Items.Sum(i => i.Bytes ?? 0));
        long doneBefore = 0;
        var watch = Stopwatch.StartNew();
        var results = new List<MoveResult>();

        // Folders the app can't change on its own go through the elevated helper: one administrator prompt per batch.
        bool[] elevatedItem = request.Items
            .Select(i => back
                ? ElevatedTag.IsMirror(AppServices.Journal.Get(request.BringBackOperationId!.Value)?.Tag)
                : ElevatedOperations.NeedsAdministrator(i.Source))
            .ToArray();
        HelperConnection? helper = null;
        ElevatedOperations? elevated = null;
        try
        {
            bool mustUseHelper = back && elevatedItem[0];
            if (elevatedItem.Any(e => e) && (mustUseHelper || !ShellActions.IsAdministrator()) && AppServices.HelperPath is { } helperPath)
            {
                SetPhase("checking");
                StageText = L10n.T("Move_StageAdmin");
                try
                {
                    helper = await HelperLauncher.StartAsync(helperPath, _cts.Token);
                    elevated = new ElevatedOperations(AppServices.Journal, helper);
                    StageText = L10n.T("Move_StageChecking");
                }
                catch (HelperDeclinedException)
                {
                    Finish(results, request, failed: new MoveResult(0, OperationState.Rejected, L10n.T("Move_AdminDeclined")));
                    return;
                }
                catch (Exception ex) when (ex is HelperException or OperationCanceledException or System.ComponentModel.Win32Exception)
                {
                    CrashLog.Write("The helper didn't start", ex);
                    Finish(results, request, failed: new MoveResult(0, OperationState.Rejected, L10n.F("Move_HelperFailed", ex.Message)));
                    return;
                }
            }
            else if (mustUseHelper)
            {
                Finish(results, request, failed: new MoveResult(0, OperationState.Rejected, L10n.T("Move_HelperMissing")));
                return;
            }

            for (int i = 0; i < request.Items.Count; i++)
            {
                var item = request.Items[i];
                FolderText = request.Items.Count > 1 ? L10n.F("Move_FolderOf", i + 1, request.Items.Count, Fmt.Ltr(item.Source)) : Fmt.Ltr(item.Source);
                SetPhase("checking");
                long before = doneBefore;
                var progress = new Progress<MoveProgress>(p => OnProgress(p, before, total, watch));
                bool viaHelper = elevated is not null && elevatedItem[i];

                MoveResult result;
                try
                {
                    result = (back, viaHelper) switch
                    {
                        (true, true) => await elevated!.BringBackAsync(request.BringBackOperationId!.Value, progress, _cts.Token),
                        (true, false) => await engine.BringBackAsync(request.BringBackOperationId!.Value, progress, _cts.Token),
                        (false, true) => await elevated!.MoveAsync(item.Source, item.Target, request.Options, progress, _cts.Token),
                        _ => await engine.MoveAsync(item.Source, item.Target, request.Options, progress, _cts.Token),
                    };
                }
                catch (Exception ex)
                {
                    CrashLog.Write("Move failed unexpectedly", ex);
                    result = new MoveResult(0, OperationState.NeedsAttention, ex.Message);
                }
                results.Add(result);
                if (!result.Succeeded)
                {
                    Finish(results, request, failed: result);
                    return;
                }
                doneBefore += item.Bytes ?? 0;
            }
            Finish(results, request, failed: null);
        }
        finally
        {
            if (helper is not null) await helper.DisposeAsync();
        }
    }

    private void OnProgress(MoveProgress p, long doneBefore, long total, Stopwatch watch)
    {
        // Progress<T> posts reports to the UI thread; a late one must not undo the finished state.
        if (IsFinished) return;
        switch (p.Stage)
        {
            case "Copying": SetPhase("copying"); break;
            case "Verifying": SetPhase("verifying"); break;
            case "Linking": SetPhase("linking"); break;
        }
        long done = doneBefore + p.BytesDone;
        if (total <= 1) total = Math.Max(1, p.BytesTotal);
        Percent = Math.Min(100, 100.0 * done / total);
        PercentText = $"{Percent:0}%";
        IsIndeterminate = false;
        BytesText = L10n.F("Move_BytesOf", Fmt.Bytes(done), Fmt.Bytes(total));
        double seconds = Math.Max(0.5, watch.Elapsed.TotalSeconds);
        double speed = done / seconds;
        SpeedText = L10n.F("Move_Speed", Fmt.Bytes((long)speed));
        EtaText = speed > 0 && done < total ? FormatEta((total - done) / speed) : "–";
    }

    private string _phase = string.Empty;

    private void SetPhase(string phase)
    {
        if (_phase == phase) return;
        _phase = phase;
        bool back = IsBringBack;
        int offset = back ? 0 : 1; // the bring-back bar has no "Choose target" step
        switch (phase)
        {
            case "checking":
                StageText = L10n.T("Move_StageChecking");
                IsIndeterminate = true;
                Mark(offset + 0, StepState.Current);
                Lines[0].State = StepState.Current;
                break;
            case "copying":
                StageText = L10n.T(back ? "Move_StageCopyingBack" : "Move_StageCopying");
                Mark(offset + 0, StepState.Done);
                Mark(offset + 1, StepState.Current);
                Lines[0].State = StepState.Done;
                Lines[1].State = StepState.Current;
                break;
            case "verifying":
                StageText = L10n.T("Move_StageVerifying");
                IsIndeterminate = true;
                break;
            case "linking":
                StageText = L10n.T(back ? "Move_StageSwapping" : "Move_StageLinking");
                CanCancel = false;
                ShowSafeNote = false;
                Mark(offset + 1, back ? StepState.Current : StepState.Done);
                if (!back) Mark(offset + 2, StepState.Current);
                Lines[1].State = StepState.Done;
                Lines[2].State = StepState.Current;
                break;
        }
    }

    private void Mark(int index, StepState state)
    {
        if (index >= 0 && index < Steps.Count) Steps[index].State = state;
    }

    private void Finish(List<MoveResult> results, MoveRequest request, MoveResult? failed)
    {
        IsRunning = false;
        CanCancel = false;
        IsFinished = true;
        ShowSafeNote = false;
        AppServices.Window?.SetNavigationLocked(false);
        ShowResult = true;

        if (failed is null)
        {
            foreach (var step in Steps) step.State = StepState.Done;
            foreach (var line in Lines) line.State = StepState.Done;
            Percent = 100;
            PercentText = "100%";
            IsIndeterminate = false;
            StageText = L10n.T("Move_StageDone");
            ResultSeverity = InfoBarSeverity.Success;
            long freed = request.Items.Sum(i => i.Bytes ?? 0);
            ResultTitle = IsBringBack ? L10n.T("Move_DoneBackTitle") : L10n.T("Move_DoneTitle");
            ResultMessage = IsBringBack
                ? L10n.F("Move_DoneBackMessage", Fmt.Ltr(request.Items[0].Target))
                : L10n.F("Move_DoneMessage", Fmt.Bytes(freed), Fmt.DriveOf(request.Items[0].Source));
        }
        else
        {
            var current = Steps.FirstOrDefault(s => s.State == StepState.Current) ?? Steps.Last();
            current.State = StepState.Failed;
            var line = Lines.FirstOrDefault(l => l.State == StepState.Current) ?? Lines[0];
            line.State = StepState.Failed;
            IsIndeterminate = false;
            StageText = L10n.T("Move_StageFailed");

            bool rolledBack = failed.State is OperationState.RolledBack or OperationState.Rejected;
            ResultSeverity = rolledBack ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
            ShowReport = failed.State != OperationState.Rejected;
            ResultTitle = failed.State switch
            {
                OperationState.Rejected => L10n.T("Move_RejectedTitle"),
                OperationState.RolledBack => L10n.T("Move_RolledBackTitle"),
                _ => L10n.T("Move_AttentionTitle"),
            };
            var reasons = failed.Preflight?.Failures.Select(c => c.Detail).ToList();
            ResultMessage = (reasons is { Count: > 0 } ? string.Join(" · ", reasons) : failed.Message)
                            + (results.Count > 1 ? " " + L10n.F("Move_EarlierDone", results.Count - 1) : string.Empty);
            ShowRestartAsAdmin = AppServices.HelperPath is null && !ShellActions.IsAdministrator() &&
                                 (failed.Preflight?.Failures.Any(c => c.Name == "Everything can be read") == true
                                  || failed.Message.Contains("denied", StringComparison.OrdinalIgnoreCase));
        }

        _ = AppServices.Inventory.RefreshAsync();
    }

    private static string FormatEta(double seconds)
    {
        if (seconds < 60) return L10n.F("Move_EtaSeconds", Math.Max(1, (int)Math.Ceiling(seconds / 5) * 5));
        if (seconds < 3600) return L10n.F("Move_EtaMinutes", (int)Math.Ceiling(seconds / 60));
        return L10n.F("Move_EtaHours", Math.Round(seconds / 3600, 1));
    }
}
