using FilesSave.App.Localization;
using FilesSave.App.Services;
using FilesSave.App.ViewModels;
using FilesSave.Core.Journal;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FilesSave.App.Views;

public sealed partial class HistoryPage : Page
{
    public HistoryViewModel ViewModel { get; } = new();

    public HistoryPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => ViewModel.Load();

    private void Filter_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) =>
        ViewModel.FilterIndex = sender.Items.IndexOf(sender.SelectedItem);

    private void RunAgain_Click(object sender, RoutedEventArgs e) => ViewModel.Load();

    private void OpenJournalFolder_Click(object sender, RoutedEventArgs e) =>
        ShellActions.OpenFolder(Path.GetDirectoryName(AppServices.Journal.DatabasePath)!);

    private async void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OperationItemViewModel item) await ShowStepsAsync(item);
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: long id }) return;
        var item = ViewModel.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        if (item.CanMoveFolderBack)
        {
            AppServices.Window?.Navigate("folders");
            return;
        }
        if (!item.CanBringBack)
        {
            await ShowStepsAsync(item);
            return;
        }

        var op = item.Operation;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.T("Confirm_BackTitle"),
            Content = new TextBlock { Text = L10n.F("Confirm_BackBody", op.Source, op.Target), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.T("History_BringBack"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var appName = AppServices.Inventory.Apps.FirstOrDefault(a => a.Locations.Any(l =>
            string.Equals(l.Path, op.Source, StringComparison.OrdinalIgnoreCase)))?.Name ?? Path.GetFileName(op.Source);
        var request = new MoveRequest(appName, null, [new MoveItem(op.Target, op.Source, op.Bytes)], op.Options, op.Id);
        AppServices.Window?.Navigate("move", request);
    }

    private async Task ShowStepsAsync(OperationItemViewModel item)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = item.Detail, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (!string.IsNullOrEmpty(item.Operation.Error))
            panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = item.Operation.Error });
        foreach (var step in AppServices.Journal.Steps(item.Id))
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"{step.AtUtc.ToLocalTime():HH:mm:ss}  {StateText(step.State)}  {step.Message}",
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            });
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("History_StepsTitle", item.Id),
            Content = new ScrollViewer { Content = panel, MaxHeight = 460 },
            CloseButtonText = L10n.T("Common_Close"),
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        await dialog.ShowAsync();
    }

    private static string StateText(OperationState state) => L10n.T("State_" + state);
}
