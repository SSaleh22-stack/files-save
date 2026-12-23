using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.Models;
using SpaceShift.Core.Uninstalling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class UninstallerPage : Page
{
    private bool _asking;

    public UninstallerViewModel ViewModel => AppServices.Uninstaller;

    public UninstallerPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed += OnInventoryChanged;
        ViewModel.Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed -= OnInventoryChanged;
        Bindings.StopTracking(); // The view model outlives the page.
    }

    private void OnInventoryChanged(object? sender, EventArgs e) => ViewModel.Load();

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_asking || sender is not FrameworkElement { Tag: InstalledApp app }) return;
        _asking = true;
        try
        {
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(new TextBlock { Text = L10n.T(app.Kind == AppKind.Store ? "Un_ConfirmStore" : "Un_ConfirmDesktop"), TextWrapping = TextWrapping.Wrap });
            void Warn(string text) => body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = text });
            if (AppUninstaller.IsSharedComponent(app)) Warn(L10n.T("Un_WarnShared"));
            foreach (var move in UninstallerViewModel.AdminMovesOf(app)) Warn(L10n.F("Un_WarnAdminMove", Fmt.Ltr(move.Source)));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L10n.F("Un_ConfirmTitle", Fmt.Isolate(app.Name)),
                Content = body,
                PrimaryButtonText = L10n.T("Un_Uninstall"),
                CloseButtonText = L10n.T("Common_Cancel"),
                DefaultButton = ContentDialogButton.Close,
                FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Asking before uninstalling failed", ex);
            return;
        }
        finally
        {
            _asking = false;
        }
        await ViewModel.UninstallAsync(app);
    }

    private void StopWaiting_Click(object sender, RoutedEventArgs e) => ViewModel.StopWaiting();

    private void SelectAll_Click(object sender, RoutedEventArgs e) => ViewModel.SelectAll();

    private void Keep_Click(object sender, RoutedEventArgs e) => ViewModel.Keep();

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Window is not { } window) return;
        window.SetNavigationLocked(true);
        try { await ViewModel.RemoveAsync(WinRT.Interop.WindowNative.GetWindowHandle(window)); }
        finally { window.SetNavigationLocked(false); }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.ShowInFolder(path);
    }

    private void OpenBin_Click(object sender, RoutedEventArgs e) => ShellActions.OpenRecycleBin();
}
