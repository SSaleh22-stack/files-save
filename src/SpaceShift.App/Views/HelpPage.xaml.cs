using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.Views;

/// <summary>Help in the app's language, one expandable section per topic (Help_N_Title / Help_N_Body).</summary>
public sealed partial class HelpPage : Page
{
    public HelpPage()
    {
        InitializeComponent();
        int count = int.TryParse(L10n.T("Help_Count"), out var n) ? n : 0;
        for (int i = 1; i <= count; i++)
        {
            Sections.Children.Add(new Expander
            {
                Header = L10n.T($"Help_{i}_Title"),
                Content = new TextBlock
                {
                    Text = L10n.T($"Help_{i}_Body"),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    LineHeight = 22,
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                IsExpanded = i == 1,
            });
        }
    }

    private async void Report_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.ReportProblemAsync(string.Empty, "(Describe what you were doing and what went wrong)");

    private async void Releases_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.OpenUriAsync(AppInfo.ReleasesUrl);
}
