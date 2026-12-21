using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; } = new();

    public HomePage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed += OnInventoryChanged;
        AppServices.Inventory.PropertyChanged += OnInventoryPropertyChanged;
        AppServices.ModeChanged += OnModeChanged;
        RefreshAll();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed -= OnInventoryChanged;
        AppServices.Inventory.PropertyChanged -= OnInventoryPropertyChanged;
        AppServices.ModeChanged -= OnModeChanged;
    }

    private void OnInventoryChanged(object? sender, EventArgs e) => RefreshAll();

    private void OnInventoryPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RefreshAll();

    private void OnModeChanged(object? sender, EventArgs e)
    {
        ViewModel.OnModeChanged();
        LoadOtherCard();
    }

    private void RefreshAll()
    {
        ViewModel.Refresh();
        LoadOtherCard();
    }

    private VolumeDetailsKey? _otherCardFor;

    /// <summary>In Advanced mode, measures the system drive's "Other" once per scan and shows it on Home.</summary>
    private async void LoadOtherCard()
    {
        if (!ViewModel.ShowOtherCard || ViewModel.SystemDrive is not { } drive) return;
        var key = new VolumeDetailsKey(drive.Root, AppServices.Inventory.LastScan);
        if (_otherCardFor == key) return;
        _otherCardFor = key;
        await OtherCard.LoadAsync(drive);
    }

    private sealed record VolumeDetailsKey(string Root, DateTime? Scan);

    /// <summary>Explains a drive's "Other" space in a dialog (works in both modes).</summary>
    private async void WhatsInOther_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SpaceShift.Core.FileSystem.VolumeDetails drive }) return;
        var view = new Controls.OtherBreakdownView();
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = Localization.L10n.T("Other_Intro"), TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionSecondaryStyle"],
        });
        body.Children.Add(view);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Localization.L10n.F("Other_Title", Localization.Fmt.Drive(drive.Root)),
            Content = new ScrollViewer { Content = body, MaxHeight = 520 },
            CloseButtonText = Localization.L10n.T("Common_Close"),
            FlowDirection = Localization.L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        var shown = dialog.ShowAsync();
        await view.LoadAsync(drive);
        await shown;
    }

    private void ReviewMoves_Click(object sender, RoutedEventArgs e) => AppServices.Window?.Navigate("apps", AppsQuery.SafeOnSystemDrive);

    private void OpenHistory_Click(object sender, RoutedEventArgs e) => AppServices.Window?.Navigate("history");

    /// <summary>Asks the helper (one administrator prompt) to finish or roll back interrupted administrator moves.</summary>
    private async void FinishElevated_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsRecoveringElevated = true;
        try
        {
            var items = await AppServices.WithHelperAsync(ops => ops.RecoverAsync());
            AppServices.RecoveredAtStartup = AppServices.RecoveredAtStartup.Concat(items).ToList();
        }
        catch (SpaceShift.Core.Elevation.HelperDeclinedException)
        {
            // Asked again next time.
        }
        catch (Exception ex)
        {
            CrashLog.Write("Finishing administrator moves failed", ex);
        }
        finally
        {
            ViewModel.IsRecoveringElevated = false;
            ViewModel.Refresh();
        }
    }

    private void Recommendation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) AppServices.Window?.Navigate("app", id);
    }
}
