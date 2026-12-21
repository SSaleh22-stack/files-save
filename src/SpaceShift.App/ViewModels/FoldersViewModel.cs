using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Games;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Planning;
using SpaceShift.Core.UserFolders;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.ViewModels;

public sealed partial class UserFolderItemViewModel : ObservableObject
{
    public UserFolderItemViewModel(UserFolderInfo info, long? movedOperationId, IEnumerable<VolumeDetails> drives)
    {
        Info = info;
        MovedOperationId = movedOperationId;
        Name = L10n.T("Folder_" + info.Folder);
        Path = Fmt.Ltr(info.Path);
        Size = info.SizeBytes is { } s ? Fmt.Bytes(s) : "—";
        (StatusText, StatusTone) = info.BackedUpByOneDrive ? (L10n.T("Folders_OneDrive"), BadgeTone.Caution)
            : !info.IsDefault ? (L10n.T("Folders_Moved"), BadgeTone.Info)
            : (L10n.F("Folders_OnDrive", Fmt.DriveOf(info.Path)), BadgeTone.Neutral);
        Note = info.BackedUpByOneDrive ? L10n.T("Folders_OneDriveNote") : string.Empty;
        foreach (var v in MovePlanner.EligibleTargetDrives(info.Path, drives))
            Drives.Add(new DriveOption(v, L10n.F("Details_DriveOption", Fmt.Drive(v.Root), Fmt.Bytes(v.FreeBytes))));
        SelectedDrive = Drives.FirstOrDefault();
        Refresh();
    }

    public UserFolderInfo Info { get; }
    public long? MovedOperationId { get; }
    public string Name { get; }
    public string Path { get; }
    public string Size { get; }
    public string StatusText { get; }
    public BadgeTone StatusTone { get; }
    public string Note { get; }
    public string Glyph => Info.Folder switch
    {
        UserFolder.Desktop => "\uE7F4",
        UserFolder.Documents => "\uE8A5",
        UserFolder.Downloads => "\uE896",
        UserFolder.Pictures => "\uE91B",
        UserFolder.Music => "\uE8D6",
        UserFolder.Videos => "\uE714",
        _ => "\uE8B7",
    };
    public bool CanMoveBack => MovedOperationId is not null;
    public ObservableCollection<DriveOption> Drives { get; } = new();

    [ObservableProperty] public partial DriveOption? SelectedDrive { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool AnyBusy { get; set; }
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool CanMove { get; set; }
    [ObservableProperty] public partial string MoveText { get; set; } = string.Empty;

    partial void OnSelectedDriveChanged(DriveOption? value) => Refresh();
    partial void OnAnyBusyChanged(bool value) => Refresh();

    public string? Target => SelectedDrive is null ? null : UserFolderMover.SuggestTarget(Info.Folder, SelectedDrive.Volume.Root);

    private void Refresh()
    {
        MoveText = L10n.F("Details_MoveTo", SelectedDrive is null ? "?" : Fmt.Drive(SelectedDrive.Volume.Root));
        CanMove = !AnyBusy && SelectedDrive is not null && !Info.BackedUpByOneDrive && !CanMoveBack;
    }
}

public sealed record GameItem(string Name, string Size, string Path);

public sealed record GameLibraryItem(string Title, string Path, string Hint, IReadOnlyList<GameItem> Games);

public sealed partial class FoldersViewModel : ObservableObject
{
    public ObservableCollection<UserFolderItemViewModel> Folders { get; } = new();
    public ObservableCollection<GameLibraryItem> Libraries { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool NoLibraries { get; set; }
    [ObservableProperty] public partial bool ShowResult { get; set; }
    [ObservableProperty] public partial InfoBarSeverity ResultSeverity { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowReport { get; set; }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var mover = AppServices.CreateUserFolderMover();
            var (list, libraries) = await Task.Run(() => (mover.List(measure: true), GameLibraryScanner.Scan()));
            var drives = AppServices.Inventory.Drives.Count > 0 ? AppServices.Inventory.Drives : Volumes.All();

            // A folder this app moved (and can move back): the latest completed move whose target is where the folder is now.
            var moves = AppServices.Journal.List(500)
                .Where(o => o.Kind == OperationKind.MoveUserFolder && o.State == OperationState.Completed && o.RelatedId is null)
                .ToList();
            Folders.Clear();
            foreach (var info in list)
            {
                var moved = moves.FirstOrDefault(o => o.Tag == info.Folder.ToString() && PathSafety.AreSame(o.Target, info.Path));
                Folders.Add(new UserFolderItemViewModel(info, moved?.Id, drives));
            }

            Libraries.Clear();
            foreach (var lib in libraries)
            {
                var hint = lib.Launcher == "Steam" ? L10n.T("Games_SteamHint") : L10n.T("Games_EpicHint");
                Libraries.Add(new GameLibraryItem(
                    L10n.F("Games_Library", lib.Launcher, lib.Games.Count, Fmt.Bytes(lib.Games.Sum(g => g.SizeBytes ?? 0))),
                    Fmt.Ltr(lib.Path), hint,
                    lib.Games.Select(g => new GameItem(Fmt.Isolate(g.Name), g.SizeBytes is { } s ? Fmt.Bytes(s) : "—", g.InstallPath)).ToList()));
            }
            NoLibraries = Libraries.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public PreflightResult Check(UserFolderItemViewModel item) =>
        AppServices.CreateUserFolderMover().Check(item.Info.Folder, item.Target!, AppServices.MoveOptions);

    /// <summary>Moves a folder (or moves it back when <paramref name="back"/>), showing progress on its row.</summary>
    public async Task RunAsync(UserFolderItemViewModel item, bool back)
    {
        IsBusy = true;
        ShowResult = false;
        foreach (var f in Folders) f.AnyBusy = true;
        item.IsBusy = true;
        item.Percent = 0;
        item.ProgressText = L10n.T("Move_StageCopying");
        try
        {
            var progress = new Progress<MoveProgress>(p =>
            {
                item.Percent = p.BytesTotal == 0 ? 100 : 100.0 * p.BytesDone / p.BytesTotal;
                item.ProgressText = p.Stage switch
                {
                    "Verifying" => L10n.T("Move_StageVerifying"),
                    "Linking" => L10n.T("Folders_StageSwitching"),
                    _ => L10n.F("Folders_StageCopying", Fmt.Bytes(p.BytesDone), Fmt.Bytes(p.BytesTotal)),
                };
            });
            var mover = AppServices.CreateUserFolderMover();
            var result = back
                ? await mover.BringBackAsync(item.MovedOperationId!.Value, progress)
                : await mover.MoveAsync(item.Info.Folder, item.Target!, AppServices.MoveOptions, progress);

            ShowReport = !result.Succeeded && result.State != OperationState.Rejected;
            ResultSeverity = result.Succeeded ? InfoBarSeverity.Success
                : result.State == OperationState.NeedsAttention ? InfoBarSeverity.Error : InfoBarSeverity.Warning;
            ResultTitle = result.Succeeded
                ? (back ? L10n.F("Folders_MovedBackTitle", item.Name) : L10n.F("Folders_MovedTitle", item.Name))
                : L10n.F("Folders_FailedTitle", item.Name);
            var reasons = result.Preflight?.Failures.Select(c => c.Detail).ToList();
            ResultMessage = result.Succeeded
                ? L10n.T("Folders_MovedMessage")
                : reasons is { Count: > 0 } ? string.Join(" · ", reasons) : result.Message;
            ShowResult = true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("User folder move failed unexpectedly", ex);
            ResultSeverity = InfoBarSeverity.Error;
            ResultTitle = L10n.F("Folders_FailedTitle", item.Name);
            ResultMessage = ex.Message;
            ShowReport = true;
            ShowResult = true;
        }
        finally
        {
            IsBusy = false;
            item.IsBusy = false;
        }
        await LoadAsync();
    }
}
