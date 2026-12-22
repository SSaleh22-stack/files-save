using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.DiskMap;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Windows.UI;

namespace SpaceShift.App.ViewModels;

/// <summary>A drive that can be scanned.</summary>
public sealed record DriveChoice(string Root, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A line in the folder list: a file or folder, or "N more" at the end of a long folder.</summary>
public sealed partial class DiskRow : ObservableObject
{
    private DiskRow(DiskNode node, int depth)
    {
        (Node, Depth) = (node, depth);
        Indent = new Thickness(depth * 16, 0, 0, 0);
    }

    public static DiskRow For(DiskNode node, int depth)
    {
        double percent = node.Parent is { Bytes: > 0 } parent ? node.Bytes * 100.0 / parent.Bytes : 100;
        return new DiskRow(node, depth)
        {
            Name = Fmt.Isolate(TreemapView.NameOf(node)),
            Glyph = node.Kind switch { DiskNodeKind.Hidden => "\uE72E", DiskNodeKind.Recycled => "\uE74D", DiskNodeKind.Folder when node.Parent is null => "\uEDA2", DiskNodeKind.Folder => "\uE8B7", _ => "\uE8A5" },
            Percent = percent,
            PercentText = percent.ToString("0.0") + "%",
            SizeText = Fmt.Bytes(node.Bytes),
            FilesText = node.IsFolder ? node.Files.ToString("N0") : string.Empty,
            Opacity = node.IsUnreadable || node.Kind is DiskNodeKind.Hidden or DiskNodeKind.Recycled ? 0.6 : 1,
            CanExpand = node.IsFolder && node.Children.Count > 0,
        };
    }

    /// <param name="folder">The folder that has more in it than is listed.</param>
    public static DiskRow More(DiskNode folder, int depth, int count) => new(folder, depth)
    {
        IsMore = true, Name = L10n.F("Map_More", count.ToString("N0")), Glyph = "\uE712", Opacity = 0.8,
    };

    public DiskNode Node { get; }
    public int Depth { get; }
    public Thickness Indent { get; }
    public string Name { get; private init; } = string.Empty;
    public string Glyph { get; private init; } = string.Empty;
    public double Percent { get; private init; }
    public string PercentText { get; private init; } = string.Empty;
    public string SizeText { get; private init; } = string.Empty;
    public string FilesText { get; private init; } = string.Empty;
    public double Opacity { get; private init; } = 1;
    public bool CanExpand { get; private init; }
    public bool IsMore { get; private init; }

    [ObservableProperty] public partial bool IsExpanded { get; set; }

    public static string Chevron(bool expanded) => expanded ? "\uE70D" : L10n.IsRightToLeft ? "\uE76B" : "\uE76C";
    public static double ChevronOpacity(bool canExpand) => canExpand ? 1 : 0;

    /// <summary>What a screen reader says.</summary>
    public override string ToString() => IsMore ? Name : $"{Name}, {SizeText}, {PercentText}";
}

/// <summary>A kind of file with its colour on the map.</summary>
public sealed record FileTypeRow(string Extension, string Name, Brush Color, string PercentText, string SizeText, string FilesText)
{
    public string ExtensionText { get; } = Extension.Length == 0 ? "–" : Fmt.Ltr(Extension);
    public override string ToString() => $"{Extension} {Name}, {SizeText}, {PercentText}";
}

/// <summary>What fills a drive, as a folder list, a list of file types and a map of blocks. Kept while other pages are open.</summary>
public sealed partial class DiskMapViewModel : ObservableObject
{
    /// <summary>How many lines a folder shows at first; the rest come with "N more".</summary>
    private const int Batch = 200;

    private CancellationTokenSource? _stop, _typing;
    private DiskScan? _scan;
    private string? _error;

    public ObservableCollection<DriveChoice> Drives { get; } = new();
    public ObservableCollection<DiskRow> Rows { get; } = new();
    public ObservableCollection<FileTypeRow> Types { get; } = new();

    [ObservableProperty] public partial DriveChoice? Drive { get; set; }
    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial bool HasMap { get; set; }
    [ObservableProperty] public partial bool ShowStart { get; set; } = true;
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = string.Empty;
    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorText { get; set; } = string.Empty;

    [ObservableProperty] public partial bool IsDeleting { get; set; }
    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanOpenBin { get; set; }

    public FileTypeColors? Colors { get; private set; }

    /// <summary>The folder the map shows: the whole drive, or the folder zoomed in to.</summary>
    public DiskNode? Top { get; private set; }

    /// <summary>The map must be drawn anew.</summary>
    public event EventHandler? MapChanged;

    /// <summary>Lists the drives again; keeps the chosen one.</summary>
    public async Task LoadDrivesAsync()
    {
        if (IsScanning) return;
        var found = await Task.Run(() =>
        {
            var list = new List<VolumeDetails>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    var v = Volumes.Get(drive.Name);
                    if (v is { IsReady: true, TotalBytes: > 0, DriveType: DriveType.Fixed or DriveType.Removable }) list.Add(v);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An empty card reader, or a drive that is being removed.
                }
            }
            return list;
        });
        if (IsScanning) return;
        var choices = found.Select(v => new DriveChoice(v.Root, Fmt.Line(L10n.F("Map_Drive", Fmt.Drive(v.Root),
            string.IsNullOrWhiteSpace(v.Label) ? L10n.T("Map_LocalDisk") : Fmt.Isolate(v.Label), Fmt.Bytes(v.TotalBytes - v.FreeBytes), Fmt.Bytes(v.TotalBytes))))).ToList();
        var chosen = Drive?.Root ?? Path.GetPathRoot(Environment.SystemDirectory);
        if (!choices.SequenceEqual(Drives))
        {
            _loadingDrives = true;
            Drives.Clear();
            foreach (var choice in choices) Drives.Add(choice);
            _loadingDrives = false;
        }
        Drive = Drives.FirstOrDefault(d => d.Root == chosen) ?? Drives.FirstOrDefault();
    }

    private bool _loadingDrives;

    partial void OnDriveChanged(DriveChoice? value)
    {
        // The list is being filled again: the choice comes back right after.
        if (_loadingDrives || value is null || IsScanning) return;
        if (_scan is not null && _scan.Root.Name != value.Root) Show(null);
        if (_scan is null && _error is not null) SetError(null);
    }

    public async Task ScanAsync()
    {
        if (IsScanning || IsDeleting || Drive is not { } drive) return;
        Show(null);
        SetError(null);
        using var stop = new CancellationTokenSource();
        _stop = stop;
        IsScanning = true;
        ShowStart = false;
        Progress = 0;
        ProgressText = L10n.F("Map_Scanning", 0.ToString("N0"), Fmt.Bytes(0));
        try
        {
            var used = await Task.Run(() => Volumes.Get(drive.Root) is var v ? v.TotalBytes - v.FreeBytes : 0);
            var progress = new Progress<DiskScanProgress>(p =>
            {
                if (!IsScanning) return;
                Progress = used > 0 ? Math.Min(99, p.Bytes * 100.0 / used) : 0;
                ProgressText = L10n.F("Map_Scanning", p.Files.ToString("N0"), Fmt.Bytes(p.Bytes));
            });
            var (scan, types) = await Task.Run(() =>
            {
                var s = DiskScanner.Scan(drive.Root, progress, stop.Token);
                return (s, DiskScanner.Types(s.Root, stop.Token));
            });
            Colors = new FileTypeColors(types);
            Show(scan, types);
        }
        catch (OperationCanceledException)
        {
            // They stopped it; the start screen comes back.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetError(ex.Message);
        }
        finally
        {
            _stop = null;
            IsScanning = false;
            ShowStart = !HasMap;
        }
    }

    public void Cancel() => _stop?.Cancel();

    private bool _wasRightToLeft = L10n.IsRightToLeft;

    /// <summary>Everything again in the current language, if that changed.</summary>
    public void Relocalize()
    {
        if (_wasRightToLeft == L10n.IsRightToLeft) return;
        _wasRightToLeft = L10n.IsRightToLeft;
        if (_scan is not null) Show(_scan);
        SetError(_error);
    }

    private void SetError(string? error)
    {
        _error = error;
        ErrorText = error is null ? string.Empty : L10n.F("Map_Failed", error);
    }

    private void Show(DiskScan? scan, IReadOnlyList<FileTypeTotal>? types = null)
    {
        _scan = scan;
        Rows.Clear();
        _listed.Clear();
        HasMap = scan is not null;
        ShowResult = false;
        if (scan is null)
        {
            ShowStart = !IsScanning;
            Types.Clear();
            Top = null;
            Colors = null;
            MapChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        ShowStart = false;
        Summary = L10n.F("Map_Summary", Fmt.Bytes(scan.UsedBytes), Fmt.Bytes(scan.TotalBytes), Fmt.Bytes(scan.FreeBytes),
            scan.Root.Files.ToString("N0"), scan.Took.TotalSeconds.ToString("0"));
        var top = DiskRow.For(scan.Root, 0);
        Rows.Add(top);
        Expand(top);
        ZoomTo(scan.Root, types);
    }

    // ---- map

    /// <summary>Shows a folder on the whole map, and which types fill it. A file means the folder it is in.</summary>
    public void ZoomTo(DiskNode node) => ZoomTo(node, null);

    private async void ZoomTo(DiskNode node, IReadOnlyList<FileTypeTotal>? types)
    {
        var folder = node.IsFolder && node.Bytes > 0 ? node : node.Parent ?? node;
        Top = folder;
        MapChanged?.Invoke(this, EventArgs.Empty);
        _typing?.Cancel();
        var stop = _typing = new CancellationTokenSource();
        try
        {
            types ??= await Task.Run(() => DiskScanner.Types(folder, stop.Token));
            var shown = types.Take(300).ToList();
            await Task.Run(() => shown.ForEach(t => FileTypeNames.Of(t.Extension)));
            if (stop.IsCancellationRequested || Colors is not { } colors) return;
            Types.Clear();
            foreach (var t in shown)
            {
                int rgb = colors.Of(t.Extension);
                Types.Add(new FileTypeRow(t.Extension, Fmt.Isolate(FileTypeNames.Of(t.Extension)),
                    new SolidColorBrush(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)),
                    (folder.Bytes > 0 ? t.Bytes * 100.0 / folder.Bytes : 0).ToString("0.0") + "%", Fmt.Bytes(t.Bytes), t.Files.ToString("N0")));
            }
        }
        catch (OperationCanceledException)
        {
            // Zoomed somewhere else meanwhile.
        }
        catch (Exception ex)
        {
            CrashLog.Write("Listing file types failed", ex);
        }
    }

    // ---- deleting

    /// <summary>What the person should know before they confirm; or why it can't be deleted.</summary>
    public sealed record DeleteCheck(DeleteBlock Block, DeleteWarnings Warnings, string? App);

    public Task<DeleteCheck> CheckDeleteAsync(DiskNode node)
    {
        var apps = AppServices.Inventory.Apps;
        var journal = AppServices.Journal;
        return Task.Run(() =>
        {
            var block = DeleteRules.FindBlock(node, journal);
            if (block != DeleteBlock.None) return new DeleteCheck(block, DeleteWarnings.None, null);
            var bin = RecycleBinSpace.Of(node.Path);
            block = DeleteRules.FindBlock(node, bin);
            if (block != DeleteBlock.None) return new DeleteCheck(block, DeleteWarnings.None, null);
            var path = node.Path;
            var app = apps.FirstOrDefault(a => a.Locations.Any(l => PathSafety.IsSameOrUnder(path, l.Path) || PathSafety.IsSameOrUnder(l.Path, path)));
            return new DeleteCheck(DeleteBlock.None, DeleteRules.FindWarnings(node, bin), app?.Name);
        });
    }

    /// <summary>Sends a file or folder to the Recycle Bin, after the person confirmed it, and updates the map.</summary>
    public async Task DeleteAsync(DiskNode node)
    {
        if (IsDeleting || IsScanning || _scan is not { } scan || !node.IsSameOrUnder(scan.Root)) return;
        IsDeleting = true;
        ShowResult = false;
        var name = Fmt.Isolate(node.Name);
        var path = node.Path;
        try
        {
            // Checked again: time may have passed while the question was on screen.
            var check = await CheckDeleteAsync(node);
            if (check.Block != DeleteBlock.None)
            {
                SetResult(InfoBarSeverity.Warning, L10n.F("Map_NotDeleted", name), L10n.T("Map_Block_" + check.Block), false);
                return;
            }
            var result = await SafeRecycler.RecycleAsync(path);
            bool gone = result.Outcome is RecycleOutcome.Recycled or RecycleOutcome.DeletedForGood;
            if (gone)
            {
                var journal = AppServices.Journal;
                var op = journal.Create(OperationKind.Recycle, path, result.Outcome == RecycleOutcome.Recycled ? "Recycle Bin" : "Deleted", new MoveOptions(), tag: node.Name);
                journal.SetDetails(op.Id, bytes: node.Bytes, files: node.Files);
                journal.Advance(op.Id, OperationState.Completed);
            }
            switch (result.Outcome)
            {
                case RecycleOutcome.Recycled:
                    SetResult(InfoBarSeverity.Success, L10n.F("Map_Deleted", name), L10n.F("Map_DeletedDetail", Fmt.Bytes(node.Bytes)), true);
                    break;
                case RecycleOutcome.DeletedForGood:
                    SetResult(InfoBarSeverity.Warning, L10n.F("Map_DeletedForGood", name), L10n.T("Map_DeletedForGoodDetail"), false);
                    break;
                case RecycleOutcome.NotRecyclable:
                    SetResult(InfoBarSeverity.Warning, L10n.F("Map_NotDeleted", name), L10n.T("Map_Block_TooBig"), false);
                    break;
                default:
                    SetResult(InfoBarSeverity.Error, L10n.F("Map_NotDeleted", name), L10n.T(node.IsFolder ? "Map_DeleteFailedFolder" : "Map_DeleteFailed"), false);
                    break;
            }
            // A new scan may have replaced the map meanwhile.
            if (gone && ReferenceEquals(_scan, scan)) TakeOffMap(node);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Deleting from the disk map failed", ex);
            SetResult(InfoBarSeverity.Error, L10n.F("Map_NotDeleted", name), ex.Message, false);
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private void SetResult(InfoBarSeverity severity, string title, string message, bool canOpenBin)
    {
        (ResultSeverity, ResultTitle, ResultMessage, CanOpenBin) = (severity, title, message, canOpenBin);
        ShowResult = true;
    }

    private void TakeOffMap(DiskNode node)
    {
        var parent = node.Parent!;
        DeleteRules.MarkRecycled(node);
        // Sizes and order changed all the way up: make the lines again, with the same folders open.
        var open = Rows.Where(r => r.IsExpanded).Select(r => r.Node).ToHashSet();
        Rows.Clear();
        AddOpen(_scan!.Root, 0);
        ZoomTo(Top is { } top && !top.IsSameOrUnder(node) ? top : parent);

        void AddOpen(DiskNode folder, int depth)
        {
            var row = DiskRow.For(folder, depth);
            Rows.Add(row);
            if (!row.CanExpand || !open.Contains(folder)) return;
            row.IsExpanded = true;
            int to = Math.Min(folder.Children.Count, Math.Max(Batch, _listed.GetValueOrDefault(folder)));
            _listed[folder] = to;
            for (int i = 0; i < to; i++) AddOpen(folder.Children[i], depth + 1);
            if (to < folder.Children.Count) Rows.Add(DiskRow.More(folder, depth + 1, folder.Children.Count - to));
        }
    }

    // ---- folder list

    public void Toggle(DiskRow row)
    {
        if (row.IsExpanded) Collapse(row);
        else Expand(row);
    }

    public void Expand(DiskRow row)
    {
        int at = Rows.IndexOf(row);
        if (at < 0 || !row.CanExpand || row.IsExpanded) return;
        row.IsExpanded = true;
        AddChildren(row.Node, row.Depth + 1, at + 1, 0);
    }

    public void Collapse(DiskRow row)
    {
        int at = Rows.IndexOf(row);
        if (at < 0 || !row.IsExpanded) return;
        row.IsExpanded = false;
        while (at + 1 < Rows.Count && Rows[at + 1].Depth > row.Depth) Rows.RemoveAt(at + 1);
    }

    /// <summary>Replaces "N more" by the next lines of that folder.</summary>
    public void ShowMore(DiskRow more)
    {
        int at = Rows.IndexOf(more);
        if (at < 0) return;
        Rows.RemoveAt(at);
        AddChildren(more.Node, more.Depth, at, _listed.GetValueOrDefault(more.Node, Batch));
    }

    private readonly Dictionary<DiskNode, int> _listed = new();

    private void AddChildren(DiskNode folder, int depth, int at, int from)
    {
        int to = Math.Min(folder.Children.Count, from + Batch);
        for (int i = from; i < to; i++) Rows.Insert(at++, DiskRow.For(folder.Children[i], depth));
        _listed[folder] = to;
        if (to < folder.Children.Count) Rows.Insert(at, DiskRow.More(folder, depth, folder.Children.Count - to));
    }

    /// <summary>Opens the folders above a file or folder and returns its line (or its folder's, in a very long folder).</summary>
    public DiskRow? Reveal(DiskNode node)
    {
        var way = new Stack<DiskNode>();
        for (var n = node; n is not null; n = n.Parent) way.Push(n);
        DiskRow? found = null;
        while (way.TryPop(out var step))
        {
            var row = Rows.FirstOrDefault(r => !r.IsMore && ReferenceEquals(r.Node, step));
            if (row is null) break;
            found = row;
            if (way.Count > 0) Expand(row);
        }
        return found;
    }
}
