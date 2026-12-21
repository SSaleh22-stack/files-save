using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.Cleanup;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class CleanupPage : Page
{
    public CleanupViewModel ViewModel { get; } = new();

    public CleanupPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        try
        {
            await ViewModel.LoadAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Loading caches failed", ex);
        }
    }

    private async void FindLeftovers_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.FindLeftoversAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Finding leftovers failed", ex);
        }
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var items = ViewModel.SelectedItems();
        if (items.Count == 0) return;
        bool recycle = ViewModel.Recycle || !AppServices.IsAdvanced;
        long bytes = items.Sum(i => i.Item.Bytes);

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = L10n.F(recycle ? "Confirm_CleanRecycle" : "Confirm_CleanDelete", items.Count, Fmt.Bytes(bytes)),
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var i in items)
            body.Children.Add(new TextBlock { Text = "• " + i.Name, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
        if (items.Any(i => i.Item.Kind == CleanupKind.Leftover))
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = L10n.T("Confirm_CleanLeftovers") });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.T("Confirm_CleanTitle"),
            Content = new ScrollViewer { Content = body, MaxHeight = 420 },
            PrimaryButtonText = L10n.T("Cleanup_CleanSelected"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        AppServices.Window?.SetNavigationLocked(true);
        try
        {
            await ViewModel.CleanAsync();
        }
        finally
        {
            AppServices.Window?.SetNavigationLocked(false);
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.OpenFolder(path);
    }

    private void OpenRecycleBin_Click(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = true });
}
