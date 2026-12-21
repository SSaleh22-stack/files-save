using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class MovePage : Page
{
    public MoveViewModel ViewModel { get; } = new();

    public MovePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is not MoveRequest request || request.Items.Count == 0)
        {
            AppServices.Window?.Navigate("home");
            return;
        }
        ViewModel.Prepare(request);
        await ViewModel.RunAsync();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => ViewModel.Cancel();

    private void History_Click(object sender, RoutedEventArgs e) => AppServices.Window?.Navigate("history");

    private void BackToApp_Click(object sender, RoutedEventArgs e)
    {
        var id = ViewModel.Request?.AppId;
        if (id is not null && AppServices.Inventory.Find(id) is not null) AppServices.Window?.Navigate("app", id);
        else AppServices.Window?.Navigate(ViewModel.IsBringBack ? "history" : "apps");
    }

    private void RestartAsAdmin_Click(object sender, RoutedEventArgs e) => ShellActions.RestartAsAdministrator();

    private async void Report_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.ReportProblemAsync(ViewModel.ResultTitle, ViewModel.ResultMessage);
}
