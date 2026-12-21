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

    private void Recommendation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) AppServices.Window?.Navigate("app", id);
    }
}
