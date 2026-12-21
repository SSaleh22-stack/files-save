using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class AppsPage : Page
{
    public AppsViewModel ViewModel { get; } = new();

    public AppsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel.ApplyQuery(e.Parameter as string);
        AppServices.Inventory.Changed += OnInventoryChanged;
        ViewModel.Load();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Inventory.Changed -= OnInventoryChanged;
    }

    private void OnInventoryChanged(object? sender, EventArgs e) => ViewModel.Load();

    private void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AppItemViewModel item) AppServices.Window?.Navigate("app", item.Id);
    }
}
