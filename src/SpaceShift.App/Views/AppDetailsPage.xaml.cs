using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class AppDetailsPage : Page
{
    private string? _appId;

    public AppDetailsViewModel ViewModel { get; } = new();

    public AppDetailsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _appId = e.Parameter as string;
        AppServices.ModeChanged += OnModeChanged;
        AppServices.Inventory.Changed += OnInventoryChanged;
        Reload();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.ModeChanged -= OnModeChanged;
        AppServices.Inventory.Changed -= OnInventoryChanged;
    }

    private void Reload()
    {
        if (_appId is null) return;
        ViewModel.Load(_appId);
        Tile.App = ViewModel.App;
        Breadcrumb.ItemsSource = new[] { L10n.T("Nav_Apps"), ViewModel.Name };
    }

    private void OnModeChanged(object? sender, EventArgs e) => ViewModel.BuildLocations();

    private void OnInventoryChanged(object? sender, EventArgs e)
    {
        // Reload once a scan has finished measuring, not on every progress update
        // (each reload re-runs the safety checks).
        var inventory = AppServices.Inventory;
        if (!inventory.IsScanning && !inventory.IsMeasuring) Reload();
    }

    private void Breadcrumb_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0) AppServices.Window?.Navigate("apps");
    }

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        var request = ViewModel.BuildRequest();
        if (request is null) return;

        long bytes = request.Items.Sum(i => i.Bytes ?? 0);
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = L10n.F("Confirm_MoveBody", request.Items.Count, Fmt.Bytes(bytes)), TextWrapping = TextWrapping.Wrap });
        foreach (var item in request.Items)
            body.Children.Add(new TextBlock { Text = $"{item.Source}\n→ {item.Target}", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (ViewModel.App?.Rating == Rating.Caution)
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = L10n.T("Details_CautionTitle"), Message = ViewModel.App.RatingReason });
        body.Children.Add(new TextBlock { Text = L10n.T("Confirm_MoveSafety"), TextWrapping = TextWrapping.Wrap, Foreground = Controls.Res.Brush("TextFillColorSecondaryBrush") });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("Confirm_MoveTitle", request.AppName),
            Content = new ScrollViewer { Content = body, MaxHeight = 420 },
            PrimaryButtonText = L10n.T("Common_Move"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            AppServices.Window?.Navigate("move", request);
    }

    private void OpenInstallFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = ViewModel.App?.InstallLocation ?? ViewModel.App?.Locations.FirstOrDefault()?.Path;
        if (path is not null) ShellActions.OpenFolder(path);
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.CopyText(path);
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.OpenFolder(path);
    }

    private async void OpenInstalledApps_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.OpenUriAsync("ms-settings:appsfeatures");

    private async void StoreMove_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.App is not { } app || ViewModel.SelectedDrive is not { } drive) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("Confirm_MoveTitle", app.Name),
            Content = new TextBlock { Text = L10n.F("Confirm_StoreBody", Fmt.Drive(drive.Volume.Root)), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.T("Common_Move"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        AppServices.Window?.SetNavigationLocked(true);
        try
        {
            if (await ViewModel.MoveStoreAppAsync()) _ = AppServices.Inventory.RefreshAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Store app move failed", ex);
        }
        finally
        {
            AppServices.Window?.SetNavigationLocked(false);
        }
    }

    private void RestartAsAdmin_Click(object sender, RoutedEventArgs e) => ShellActions.RestartAsAdministrator();
}
