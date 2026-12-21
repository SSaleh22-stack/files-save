using FilesSave.App.Localization;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FilesSave.App.Views;

/// <summary>User folders and Cleanup: planned for the public beta (PRD release plan).</summary>
public sealed partial class ComingSoonPage : Page
{
    public ComingSoonPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var which = e.Parameter as string ?? "folders";
        Tag = which;
        bool folders = which == "folders";
        PageTitle.Text = L10n.T(folders ? "Nav_UserFolders" : "Nav_Cleanup");
        PageIcon.Glyph = folders ? "\uE8B7" : "\uE74D";
        Description.Text = L10n.T(folders ? "Soon_Folders" : "Soon_Cleanup");
    }
}
