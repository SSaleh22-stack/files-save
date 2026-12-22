using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.ViewModels;

/// <summary>A virus or a suspicious file, with what it means.</summary>
public sealed record FindingViewModel(string Title, string Detail, string PathText, string? Path, bool IsThreat)
{
    public string BadgeText => L10n.T(IsThreat ? "Ext_BadgeThreat" : "Ext_BadgeSuspicious");
    public BadgeTone BadgeTone => IsThreat ? BadgeTone.Critical : BadgeTone.Caution;
    public bool CanShow => Path is not null;
}

public sealed record DriveItemRow(string Name, string Size, string Glyph, string Path);

public enum DriveTask { None, Scanning, Removing, Measuring, Resetting }

/// <summary>One external drive on the External drives page.</summary>
public sealed partial class DriveItemViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    private DriveSafetyReport? _report;
    private string? _scanError;
    private DateTime _scannedAt;
    private DriveContentsReport? _contents;
    private string? _contentsError;
    private DriveResetResult? _reset;

    public DriveItemViewModel(ExternalDrive drive)
    {
        Drive = drive;
        UpdateText();
    }

    public ExternalDrive Drive { get; private set; }

    /// <summary>A reset gives the drive a new identity; the next look at it takes that over.</summary>
    public bool WasJustReset { get; private set; }

    public ObservableCollection<FindingViewModel> Findings { get; } = new();
    public ObservableCollection<DriveItemRow> Biggest { get; } = new();

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Detail { get; set; } = string.Empty;
    [ObservableProperty] public partial string FreeText { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyList<UsageSegment> Segments { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<LegendItem> Legend { get; set; } = [];
    [ObservableProperty] public partial bool IsReadable { get; set; }

    [ObservableProperty] public partial DriveTask Activity { get; set; }
    [ObservableProperty] public partial string TaskText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool CanCancel { get; set; }
    [ObservableProperty] public partial bool CanScan { get; set; }
    [ObservableProperty] public partial bool CanReset { get; set; }

    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanRemoveThreats { get; set; }

    [ObservableProperty] public partial bool ShowReset { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResetSeverity { get; set; }
    [ObservableProperty] public partial string ResetTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResetMessage { get; set; } = string.Empty;

    [ObservableProperty] public partial bool ShowContents { get; set; }
    [ObservableProperty] public partial string ContentsText { get; set; } = string.Empty;

    /// <summary>"My stick (E:)".</summary>
    public static string NameOf(ExternalDrive drive) =>
        $"{Fmt.Isolate(string.IsNullOrWhiteSpace(drive.Label) ? drive.Product ?? L10n.T("Ext_Unnamed") : drive.Label)} ({Fmt.Drive(drive.Root)})";

    /// <summary>Takes the drive's new free space, or its new contents after a reset.</summary>
    public void Update(ExternalDrive drive)
    {
        WasJustReset = false;
        if (drive == Drive) return;
        Drive = drive;
        UpdateText();
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>The drive was unplugged: stop whatever was reading it.</summary>
    public void Disconnected()
    {
        if (Activity != DriveTask.Resetting) Cancel();
    }

    // ---- scanning

    public Task ScanAsync() => CheckAsync(DriveTask.Scanning, DriveSafetyScanner.ScanAsync);

    public Task RemoveThreatsAsync() => CheckAsync(DriveTask.Removing, DriveSafetyScanner.RemoveThreatsAsync);

    private Task CheckAsync(DriveTask task, Func<ExternalDrive, CancellationToken, Task<DriveSafetyReport>> check) =>
        WhileBusyAsync(task, async ct =>
        {
            _report = null;
            _scanError = null;
            _reset = null;
            UpdateText();
            var drive = Drive;
            try
            {
                _report = await Task.Run(() => check(drive, ct), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CrashLog.Write("Scanning an external drive failed", ex);
                _scanError = ex.Message;
            }
            _scannedAt = DateTime.UtcNow;
        });

    // ---- usage

    public Task MeasureAsync() => WhileBusyAsync(DriveTask.Measuring, async ct =>
    {
        _contents = null;
        _contentsError = null;
        UpdateText();
        var root = Drive.Root;
        var progress = new Progress<long>(n =>
        {
            if (Activity == DriveTask.Measuring) TaskText = L10n.F("Ext_MeasuringFiles", n.ToString("N0"));
        });
        try
        {
            _contents = await Task.Run(() => DriveContents.Measure(root, progress, ct), ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _contentsError = ex.Message;
        }
    });

    // ---- reset

    /// <summary>Erases the drive. The page asks the person first; Core checks again that it is the same drive.</summary>
    public Task ResetAsync(DriveResetOptions options) => WhileBusyAsync(DriveTask.Resetting, async ct =>
    {
        _report = null;
        _scanError = null;
        _contents = null;
        _contentsError = null;
        _reset = null;
        UpdateText();
        CanCancel = options.EraseEverything; // A quick reset is over in seconds.
        var drive = Drive;
        var percent = new Progress<int>(p =>
        {
            if (Activity == DriveTask.Resetting) TaskText = L10n.F("Ext_ResettingPercent", p);
        });

        var journal = AppServices.Journal;
        var op = journal.Create(OperationKind.ResetDrive, drive.Root, options.Format.ToString(), new MoveOptions(), tag: options.Label);
        journal.SetDetails(op.Id, bytes: drive.UsedBytes, sourceVolume: drive.VolumeGuid);
        try
        {
            _reset = ShellActions.IsAdministrator()
                ? await Task.Run(() => DriveReset.RunAsync(drive.Root, drive.Identity, options, percent, ct))
                : await AppServices.WithHelperAsync(h => h.ResetDriveAsync(drive, options, percent, ct), CancellationToken.None);
        }
        catch (HelperDeclinedException)
        {
            _reset = new DriveResetResult(DriveResetOutcome.Refused, L10n.T("Ext_ResetDeclined"));
        }
        catch (Exception ex)
        {
            CrashLog.Write("Resetting an external drive failed", ex);
            _reset = new DriveResetResult(DriveResetOutcome.Failed, ex.Message);
        }
        WasJustReset = _reset.Outcome != DriveResetOutcome.Refused;
        journal.Advance(op.Id, DriveReset.StateFor(_reset.Outcome), _reset.Message);
    });

    private async Task WhileBusyAsync(DriveTask task, Func<CancellationToken, Task> action)
    {
        if (Activity != DriveTask.None) return;
        using var cts = new CancellationTokenSource();
        _cts = cts;
        Activity = task;
        UpdateText();
        try
        {
            await action(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by the person, or the drive was unplugged: show no result.
        }
        finally
        {
            _cts = null;
            Activity = DriveTask.None;
            UpdateText();
            AppServices.ExternalDrives.RefreshSoon();
        }
    }

    // ---- texts, all made here so the language can change at any time

    public void UpdateText()
    {
        Name = NameOf(Drive);
        IsReadable = Drive.IsReadable;
        Detail = string.Join(" · ", new[]
        {
            Fmt.Isolate(L10n.T("Ext_Connection_" + Drive.Connection)), // Isolated, so "USB" doesn't turn an Arabic line left-to-right.
            string.IsNullOrWhiteSpace(Drive.Label) || Drive.Product is null ? null : Fmt.Isolate(Drive.Product),
            Drive.Format is null ? null : Fmt.Ltr(Drive.Format),
            Fmt.Bytes(Drive.IsReadable ? Drive.TotalBytes : Drive.DeviceBytes),
            Drive.IsWriteProtected ? L10n.T("Ext_WriteProtected") : null,
        }.Where(t => !string.IsNullOrEmpty(t)));
        FreeText = Drive.IsReadable ? L10n.F("Home_Free", Fmt.Bytes(Drive.FreeBytes)) : L10n.T("Ext_CantRead");

        IsBusy = Activity != DriveTask.None;
        CanCancel = Activity is DriveTask.Scanning or DriveTask.Measuring;
        CanScan = !IsBusy && Drive.IsReadable;
        CanReset = !IsBusy;
        TaskText = Activity switch
        {
            DriveTask.Scanning => L10n.T("Ext_Scanning"),
            DriveTask.Removing => L10n.T("Ext_Removing"),
            DriveTask.Measuring => L10n.T("Ext_Measuring"),
            DriveTask.Resetting => L10n.T("Ext_Resetting"),
            _ => string.Empty,
        };
        UpdateUsage();
        UpdateScan();
        UpdateReset();
    }

    private void UpdateUsage()
    {
        var free = (Brush: Res.Brush("ChartFreeBrush"), Value: Drive.FreeBytes, Text: L10n.T("Legend_Free"));
        var parts = new List<(Microsoft.UI.Xaml.Media.Brush Brush, long Value, string Text)>();
        if (_contents is null)
        {
            parts.Add((Res.Brush("ChartAppsBrush"), Drive.UsedBytes, L10n.T("Ext_Used")));
        }
        else
        {
            long Of(FileGroup g) => _contents.ByGroup[g];
            parts.Add((Res.Brush("ChartUserFoldersBrush"), Of(FileGroup.Media), L10n.T("Ext_GroupMedia")));
            parts.Add((Res.Brush("ChartAppsBrush"), Of(FileGroup.Documents), L10n.T("Ext_GroupDocuments")));
            parts.Add((Res.Brush("ChartAppDataBrush"), Of(FileGroup.Programs), L10n.T("Ext_GroupPrograms")));
            // Everything else that takes space, with what the drive needs for itself.
            long named = Of(FileGroup.Media) + Of(FileGroup.Documents) + Of(FileGroup.Programs);
            parts.Add((Res.Brush("ChartOtherBrush"), Math.Max(Of(FileGroup.Other), Drive.UsedBytes - named), L10n.T("Legend_Other")));
        }
        parts.Add(free);
        Segments = parts.Select(p => new UsageSegment(p.Brush, p.Value)).ToList();
        Legend = parts.Select(p => new LegendItem(p.Brush, $"{p.Text} · {Fmt.Bytes(p.Value)}")).ToList();

        Biggest.Clear();
        ShowContents = _contents is not null || _contentsError is not null;
        if (_contents is null)
        {
            ContentsText = _contentsError is null ? string.Empty : L10n.F("Ext_MeasureFailed", _contentsError);
            return;
        }
        ContentsText = _contents.Files == 0 ? L10n.T("Ext_Empty")
            : L10n.F("Ext_ContentsSummary", _contents.Files.ToString("N0"), Fmt.Bytes(_contents.Bytes)) +
              (_contents.Unreadable > 0 ? " " + L10n.F("Ext_ContentsUnreadable", _contents.Unreadable) : string.Empty);
        foreach (var item in _contents.Items.Take(8))
            Biggest.Add(new DriveItemRow(Fmt.Isolate(Path.GetFileName(item.Path)), Fmt.Bytes(item.Bytes), item.IsFolder ? "\uE8B7" : "\uE8A5", item.Path));
    }

    private void UpdateScan()
    {
        Findings.Clear();
        CanRemoveThreats = false;
        ShowResult = _report is not null || _scanError is not null;
        if (!ShowResult) return;
        var time = _scannedAt.ToLocalTime().ToString("t");
        if (_report is null)
        {
            (ResultSeverity, ResultTitle, ResultMessage) = (InfoBarSeverity.Warning, L10n.T("Ext_ScanFailedTitle"), L10n.F("Ext_ScanFailed", _scanError));
            return;
        }

        foreach (var threat in _report.Virus.Threats)
        {
            var file = threat.Files.FirstOrDefault();
            // Inside an archive Defender names the archive, then "->" and the file in it.
            Findings.Add(new FindingViewModel(Fmt.Ltr(threat.Name), L10n.T("Ext_ThreatDetail"), Fmt.Ltr(string.Join(", ", threat.Files)), file?.Split("->")[0], true));
        }
        foreach (var s in _report.Suspicions)
            Findings.Add(new FindingViewModel(L10n.T("Ext_Suspicion_" + s.Kind), L10n.T("Ext_Suspicion_" + s.Kind + "_Detail"), Fmt.Ltr(s.Path), s.Path, false));

        int threats = _report.Virus.Threats.Count, suspicions = _report.Suspicions.Count;
        CanRemoveThreats = threats > 0 && !IsBusy;
        (ResultSeverity, ResultTitle, ResultMessage) = _report.Virus.Status switch
        {
            VirusScanStatus.ThreatsFound => (InfoBarSeverity.Error, L10n.F("Ext_ThreatsTitle", threats), L10n.T("Ext_Threats")),
            VirusScanStatus.Unavailable => (InfoBarSeverity.Warning, L10n.T("Ext_NoDefenderTitle"), L10n.T("Ext_NoDefender")),
            VirusScanStatus.Failed => (InfoBarSeverity.Warning, L10n.T("Ext_ScanFailedTitle"), L10n.F("Ext_ScanFailed", _report.Virus.Error)),
            _ when suspicions > 0 => (InfoBarSeverity.Warning, L10n.F("Ext_SuspiciousTitle", suspicions), L10n.T("Ext_Suspicious")),
            _ => (InfoBarSeverity.Success, L10n.T("Ext_CleanTitle"), L10n.F("Ext_Clean", time)),
        };
    }

    private void UpdateReset()
    {
        ShowReset = _reset is not null;
        if (_reset is null) return;
        ResetSeverity = _reset.Outcome switch
        {
            DriveResetOutcome.Done => InfoBarSeverity.Success,
            DriveResetOutcome.Refused => InfoBarSeverity.Informational,
            _ => InfoBarSeverity.Error,
        };
        ResetTitle = L10n.T("Ext_Reset_" + _reset.Outcome);
        ResetMessage = !_reset.Succeeded ? _reset.Message : L10n.T(_reset.NameNotSet ? "Ext_Reset_DoneNoName" : "Ext_Reset_DoneDetail");
    }
}

/// <summary>Every connected external drive, kept up to date as drives come and go.</summary>
public sealed partial class ExternalDrivesViewModel : ObservableObject
{
    private bool _loaded, _refreshing, _again;

    public ObservableCollection<DriveItemViewModel> Drives { get; } = new();

    [ObservableProperty] public partial bool IsEmpty { get; set; }

    /// <summary>The list was looked at again (whether or not it changed).</summary>
    public event EventHandler? Updated;

    /// <summary>A drive was connected while the app is running (not one that was already there at the start).</summary>
    public event EventHandler<ExternalDrive>? Connected;

    public DriveItemViewModel? Find(ExternalDrive drive) => Drives.FirstOrDefault(d => d.Drive.VolumeGuid == drive.VolumeGuid);

    public void Relocalize()
    {
        foreach (var d in Drives) d.UpdateText();
    }

    /// <summary>Looks at the drives again shortly: Windows sends several messages while a drive is getting ready.</summary>
    public async void RefreshSoon()
    {
        if (_refreshing)
        {
            _again = true;
            return;
        }
        _refreshing = true;
        try
        {
            do
            {
                _again = false;
                if (_loaded) await Task.Delay(600);
                Apply(await Task.Run(ExternalDriveFinder.List));
            } while (_again);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Looking for external drives failed", ex);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Apply(IReadOnlyList<ExternalDrive> found)
    {
        // While a drive is being formatted Windows takes it away and brings it back.
        foreach (var gone in Drives.Where(d => d.Activity != DriveTask.Resetting && found.All(f => f.VolumeGuid != d.Drive.VolumeGuid)).ToList())
        {
            gone.Disconnected();
            Drives.Remove(gone);
        }
        var added = new List<ExternalDrive>();
        foreach (var drive in found)
        {
            var known = Find(drive);
            if (known is { Activity: DriveTask.Resetting }) continue;
            // Another card in the same reader is another drive: its old scan result must not stay on screen.
            if (known is not null && known.Drive.Identity != drive.Identity && !known.WasJustReset)
            {
                known.Disconnected();
                Drives.Remove(known);
                known = null;
            }
            if (known is not null)
            {
                known.Update(drive);
                continue;
            }
            int index = Drives.TakeWhile(d => string.CompareOrdinal(d.Drive.Root, drive.Root) < 0).Count();
            Drives.Insert(index, new DriveItemViewModel(drive));
            added.Add(drive);
        }
        IsEmpty = Drives.Count == 0;
        Updated?.Invoke(this, EventArgs.Empty);
        if (_loaded) foreach (var drive in added) Connected?.Invoke(this, drive);
        _loaded = true;
    }
}
