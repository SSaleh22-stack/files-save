using FilesSave.App.Services;
using FilesSave.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FilesSave.App.Views;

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
        ViewModel.Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed -= OnInventoryChanged;
        AppServices.Inventory.PropertyChanged -= OnInventoryPropertyChanged;
    }

    private void OnInventoryChanged(object? sender, EventArgs e) => ViewModel.Refresh();

    private void OnInventoryPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ViewModel.Refresh();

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
        catch (FilesSave.Core.Elevation.HelperDeclinedException)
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
