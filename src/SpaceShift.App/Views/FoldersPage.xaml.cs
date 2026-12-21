using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.Moving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class FoldersPage : Page
{
    public FoldersViewModel ViewModel { get; } = new();

    public FoldersPage()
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
            CrashLog.Write("Loading user folders failed", ex);
        }
    }

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: UserFolderItemViewModel item } || item.Target is null) return;

        var checks = await Task.Run(() => ViewModel.Check(item));
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = L10n.F("Confirm_FolderBody", item.Name, Fmt.Bytes(checks.SourceBytes), Fmt.Ltr(item.Target)),
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var c in checks.Checks.Where(c => !c.Passed))
        {
            body.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false,
                Severity = c.Severity == CheckSeverity.Warning ? InfoBarSeverity.Warning : InfoBarSeverity.Error,
                Title = AppDetailsViewModel.CheckTitle(c.Name), Message = c.Detail,
            });
        }
        if (checks.Passed)
            body.Children.Add(new TextBlock { Text = L10n.T("Confirm_FolderSafety"), TextWrapping = TextWrapping.Wrap, Foreground = Controls.Res.Brush("TextFillColorSecondaryBrush") });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("Confirm_FolderTitle", item.Name),
            Content = new ScrollViewer { Content = body, MaxHeight = 420 },
            PrimaryButtonText = checks.Passed ? L10n.T("Common_Move") : string.Empty,
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = checks.Passed ? ContentDialogButton.Primary : ContentDialogButton.Close,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunAsync(item, back: false);
    }

    private async void MoveBack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: UserFolderItemViewModel item }) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("Confirm_FolderBackTitle", item.Name),
            Content = new TextBlock { Text = L10n.F("Confirm_FolderBackBody", item.Name), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.T("Folders_MoveBack"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunAsync(item, back: true);
    }

    private async Task RunAsync(UserFolderItemViewModel item, bool back)
    {
        AppServices.Window?.SetNavigationLocked(true);
        try
        {
            await ViewModel.RunAsync(item, back);
        }
        finally
        {
            AppServices.Window?.SetNavigationLocked(false);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.CopyText(path);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.OpenFolder(path);
    }

    private async void Report_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.ReportProblemAsync(ViewModel.ResultTitle, ViewModel.ResultMessage);
}
