using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace SpaceShift.App;

public sealed partial class MainWindow : Window
{
    private bool _syncingSelection;

    public MainWindow(string? startPage = null, object? parameter = null)
    {
        InitializeComponent();
        AppServices.Window = this;

        Title = "SpaceShift";
        // Pre-release builds (0.3.0-beta) say so in the title bar; releases don't.
        StageTag.Visibility = SpaceShift.Core.AppInfo.Version.Contains('-') ? Visibility.Visible : Visibility.Collapsed;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SystemBackdrop = new MicaBackdrop();
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        Root.FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // The built-in Settings item only exists once the NavigationView template is applied.
        Nav.Loaded += (_, _) =>
        {
            if (Nav.SettingsItem is NavigationViewItem settings) settings.Content = L10n.T("Nav_Settings");
        };

        var scale = ShellActions.ScaleFor(WinRT.Interop.WindowNative.GetWindowHandle(this));
        AppWindow.Resize(new SizeInt32((int)(1280 * scale), (int)(820 * scale)));
        CaptionInset.Width = new GridLength(Math.Max(138, AppWindow.TitleBar.RightInset / scale));

        Navigate(startPage ?? "home", parameter);
    }

    /// <summary>Shows a page by its tag: home, apps, app, move, history, settings, folders, cleanup.</summary>
    public void Navigate(string page, object? parameter = null)
    {
        Type type = page switch
        {
            "apps" => typeof(AppsPage),
            "app" => typeof(AppDetailsPage),
            "move" => typeof(MovePage),
            "history" => typeof(HistoryPage),
            "settings" => typeof(SettingsPage),
            "folders" => typeof(FoldersPage),
            "cleanup" => typeof(CleanupPage),
            "help" => typeof(HelpPage),
            _ => typeof(HomePage),
        };
        ContentFrame.Navigate(type, parameter, new DrillInNavigationTransitionInfo());
        SelectNavItem(page switch { "app" or "move" => "apps", _ => page });
    }

    public string CurrentPageTag => ContentFrame.Content switch
    {
        AppsPage => "apps",
        HistoryPage => "history",
        SettingsPage => "settings",
        FoldersPage => "folders",
        CleanupPage => "cleanup",
        HelpPage => "help",
        _ => "home",
    };

    /// <summary>While a move runs, the user can't leave the page or switch language.</summary>
    public void SetNavigationLocked(bool locked)
    {
        foreach (var item in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>()) item.IsEnabled = !locked;
        if (Nav.SettingsItem is NavigationViewItem settings) settings.IsEnabled = !locked;
        SearchBox.IsEnabled = !locked;
        LanguageButton.IsEnabled = !locked;
    }

    private void SelectNavItem(string tag)
    {
        _syncingSelection = true;
        try
        {
            if (tag == "settings")
            {
                Nav.SelectedItem = Nav.SettingsItem;
                return;
            }
            Nav.SelectedItem = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingSelection) return;
        if (args.IsSettingsSelected) Navigate("settings");
        else if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag) Navigate(tag);
    }

    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.Language = L10n.IsRightToLeft ? "en" : "ar";
        AppServices.SaveSettings();
        ((App)Application.Current).RebuildWindow(CurrentPageTag);
    }

    // ---- search

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text.Trim();
        sender.ItemsSource = text.Length == 0
            ? null
            : AppServices.Inventory.Apps
                .Where(a => a.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
                .Take(8)
                .Select(a => new SearchSuggestion(a.Id, a.Name))
                .ToList();
    }

    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is SearchSuggestion s) sender.Text = s.Name;
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is SearchSuggestion chosen)
        {
            Navigate("app", chosen.Id);
        }
        else if (!string.IsNullOrWhiteSpace(args.QueryText))
        {
            var exact = AppServices.Inventory.Apps.FirstOrDefault(a =>
                a.Name.Equals(args.QueryText.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (exact is not null) Navigate("app", exact.Id);
            else Navigate("apps", args.QueryText.Trim());
        }
        sender.Text = string.Empty;
        sender.ItemsSource = null;
    }

    private sealed record SearchSuggestion(string Id, string Name)
    {
        public override string ToString() => Name;
    }
}
