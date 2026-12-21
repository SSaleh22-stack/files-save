using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.Cleanup;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.ViewModels;

public sealed partial class CleanupItemViewModel : ObservableObject
{
    public CleanupItemViewModel(CleanupItem item)
    {
        Item = item;
        Update();
        IsSelected = CanSelect && item.Kind == CleanupKind.Cache && item.Rating == Rating.Safe;
    }

    public CleanupItem Item { get; }
    public string Name => DisplayName();
    public string Note => Item.Kind == CleanupKind.Leftover
        ? L10n.F("Cleanup_LeftoverNote", Item.LastModifiedUtc?.ToLocalTime().ToString("d MMM yyyy") ?? "—")
        : L10n.T("Cache_" + Item.Id.Replace('-', '_'));
    public string PathText => Item.Paths.Count == 1 ? Fmt.Ltr(Item.Paths[0]) : L10n.F("Cleanup_Paths", Fmt.Ltr(Item.Paths[0]), Item.Paths.Count - 1);
    public string RatingText => Item.Rating == Rating.Safe ? L10n.T("Cleanup_Safe") : L10n.T("Rating_Caution");
    public BadgeTone RatingTone => Item.Rating == Rating.Safe ? BadgeTone.Success : BadgeTone.Caution;
    public string FirstPath => Item.Paths[0];

    [ObservableProperty] public partial string Size { get; set; } = string.Empty;
    [ObservableProperty] public partial string Warning { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanSelect { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }

    /// <summary>The name people know a program by, from its process name.</summary>
    private static string ProgramName(string process) => Fmt.Isolate(process.ToLowerInvariant() switch
    {
        "chrome" => "Google Chrome",
        "msedge" => "Microsoft Edge",
        "code" => "Visual Studio Code",
        "ms-teams" or "teams" => "Microsoft Teams",
        "node" => "Node.js",
        "java" => "Java",
        "studio64" or "studio" => "Android Studio",
        _ => process,
    });

    private string DisplayName() => Item.Kind == CleanupKind.Leftover ? Fmt.Isolate(Item.Name) : L10n.T("CacheName_" + Item.Id.Replace('-', '_'));

    public void Update()
    {
        Size = Fmt.Bytes(Item.Bytes);
        Warning = Item.RunningProcesses.Count > 0 ? L10n.F("Cleanup_CloseFirst", string.Join(", ", Item.RunningProcesses.Select(ProgramName).Distinct())) : string.Empty;
        CanSelect = Item.RunningProcesses.Count == 0 && Item.Bytes > 0;
        if (!CanSelect) IsSelected = false;
    }
}

public sealed partial class CleanupViewModel : ObservableObject
{
    public ObservableCollection<CleanupItemViewModel> Caches { get; } = new();
    public ObservableCollection<CleanupItemViewModel> Leftovers { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsSearching { get; set; }
    [ObservableProperty] public partial bool IsCleaning { get; set; }
    [ObservableProperty] public partial bool SearchedLeftovers { get; set; }
    [ObservableProperty] public partial bool NoLeftovers { get; set; }
    [ObservableProperty] public partial string TotalText { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanClean { get; set; }
    [ObservableProperty] public partial bool Recycle { get; set; } = true;
    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;

    public bool IsAdvanced => AppServices.IsAdvanced;

    public async Task LoadAsync()
    {
        IsLoading = true;
        SelectedText = L10n.T("Cleanup_Measuring");
        try
        {
            var caches = await Task.Run(() => Cleaner.FindCaches());
            Caches.Clear();
            foreach (var c in caches) Caches.Add(Track(new CleanupItemViewModel(c)));
            TotalText = L10n.F("Cleanup_Total", Fmt.Bytes(caches.Sum(c => c.Bytes)));
            UpdateSelection();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task FindLeftoversAsync()
    {
        IsSearching = true;
        try
        {
            var apps = AppServices.Inventory.Apps.ToList();
            var found = await Task.Run(() => new LeftoverFinder(apps).Find());
            Leftovers.Clear();
            foreach (var l in found) Leftovers.Add(Track(new CleanupItemViewModel(l)));
            SearchedLeftovers = true;
            NoLeftovers = Leftovers.Count == 0;
            UpdateSelection();
        }
        finally
        {
            IsSearching = false;
        }
    }

    private CleanupItemViewModel Track(CleanupItemViewModel item)
    {
        item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CleanupItemViewModel.IsSelected)) UpdateSelection(); };
        return item;
    }

    private IEnumerable<CleanupItemViewModel> Selected => Caches.Concat(Leftovers).Where(i => i.IsSelected && i.CanSelect);

    private void UpdateSelection()
    {
        var selected = Selected.ToList();
        long bytes = selected.Sum(i => i.Item.Bytes);
        SelectedText = selected.Count == 0 ? L10n.T("Cleanup_NothingSelected") : L10n.F("Cleanup_Selected", selected.Count, Fmt.Bytes(bytes));
        CanClean = selected.Count > 0 && !IsCleaning;
    }

    public IReadOnlyList<CleanupItemViewModel> SelectedItems() => Selected.ToList();

    public async Task CleanAsync()
    {
        var chosen = Selected.ToList();
        if (chosen.Count == 0) return;
        IsCleaning = true;
        CanClean = false;
        ShowResult = false;
        bool recycle = Recycle || !AppServices.IsAdvanced;
        long freed = 0;
        int skipped = 0;
        var errors = new List<string>();
        try
        {
            var journal = AppServices.Journal;
            foreach (var vm in chosen)
            {
                var item = vm.Item;
                var op = journal.Create(OperationKind.Cleanup, string.Join("; ", item.Paths), recycle ? "Recycle Bin" : "Deleted",
                    new MoveOptions(), tag: item.Kind == CleanupKind.Cache ? item.Id : item.Name);
                journal.SetDetails(op.Id, bytes: item.Bytes, files: item.Files);
                var result = await Task.Run(() => Cleaner.Clean(item, recycle));
                if (result.Error is not null)
                {
                    journal.Advance(op.Id, OperationState.Rejected, result.Error);
                    errors.Add($"{vm.Name}: {result.Error}");
                }
                else
                {
                    journal.Advance(op.Id, OperationState.Completed,
                        $"Removed {SpaceShift.Core.Bytes.Format(result.BytesRemoved)}" + (result.ItemsSkipped > 0 ? $"; {result.ItemsSkipped} in use were skipped" : ""));
                    freed += result.BytesRemoved;
                    skipped += result.ItemsSkipped;
                }
                vm.Update();
                vm.IsSelected = false;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Cleanup failed", ex);
            errors.Add(ex.Message);
        }
        finally
        {
            IsCleaning = false;
        }

        foreach (var gone in Leftovers.Where(l => l.Item.Bytes == 0).ToList()) Leftovers.Remove(gone);
        foreach (var gone in Caches.Where(c => c.Item.Bytes == 0).ToList()) Caches.Remove(gone);
        TotalText = L10n.F("Cleanup_Total", Fmt.Bytes(Caches.Sum(c => c.Item.Bytes)));
        ResultSeverity = errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        ResultTitle = recycle ? L10n.F("Cleanup_DoneRecycled", Fmt.Bytes(freed)) : L10n.F("Cleanup_DoneDeleted", Fmt.Bytes(freed));
        ResultMessage = string.Join(" · ", new[]
        {
            recycle ? L10n.T("Cleanup_EmptyBinNote") : null,
            skipped > 0 ? L10n.F("Cleanup_Skipped", skipped) : null,
            errors.Count > 0 ? string.Join(" · ", errors) : null,
        }.Where(s => s is not null));
        ShowResult = true;
        UpdateSelection();
    }
}
