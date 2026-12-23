using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.App.Views;
using SpaceShift.Core.ExternalDrives;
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

        WatchExternalDrives();
        Navigate(startPage ?? "home", parameter);
    }

    // ---- external drives

    private ExternalDrive? _connected;

    private void WatchExternalDrives()
    {
        var external = AppServices.ExternalDrives;
        void UpdateBadge()
        {
            ExternalBadge.Value = external.Drives.Count;
            ExternalBadge.Visibility = external.Drives.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            // The drive the notice is about was unplugged.
            if (_connected is not null && external.Find(_connected) is null) HideConnected();
        }
        void OnConnected(object? sender, ExternalDrive drive)
        {
            if (CurrentPageTag == "external") return; // It just appeared on the page in front of them.
            _connected = drive;
            ConnectedBar.Title = L10n.F("Ext_ConnectedTitle", DriveItemViewModel.NameOf(drive));
            ConnectedBar.Message = L10n.T(drive.IsReadable ? "Ext_ConnectedMessage" : "Ext_ConnectedUnreadable");
            ConnectedScanButton.Content = L10n.T(drive.IsReadable ? "Ext_Scan" : "Ext_ShowDrive");
            ConnectedBar.IsOpen = true;
        }
        void OnUpdated(object? sender, EventArgs e) => UpdateBadge();

        external.Updated += OnUpdated;
        external.Connected += OnConnected;
        var watcher = new DeviceWatcher(WinRT.Interop.WindowNative.GetWindowHandle(this), external.RefreshSoon);
        Closed += (_, _) =>
        {
            external.Updated -= OnUpdated;
            external.Connected -= OnConnected;
            watcher.Dispose();
        };
        external.Relocalize();
        UpdateBadge();
        external.RefreshSoon();
    }

    private void HideConnected()
    {
        _connected = null;
        ConnectedBar.IsOpen = false;
    }

    private void ConnectedScan_Click(object sender, RoutedEventArgs e)
    {
        var item = _connected is null ? null : AppServices.ExternalDrives.Find(_connected);
        Navigate("external");
        if (item is { CanScan: true }) _ = item.ScanAsync();
    }

    /// <summary>Shows a page by its tag: home, apps, app, move, history, settings, folders, cleanup, external, map, uninstaller.</summary>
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
            "external" => typeof(ExternalDrivesPage),
            "uninstaller" => typeof(UninstallerPage),
            "map" => typeof(DiskMapPage),
            "help" => typeof(HelpPage),
            _ => typeof(HomePage),
        };
        if (page == "external") HideConnected();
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
        ExternalDrivesPage => "external",
        UninstallerPage => "uninstaller",
        DiskMapPage => "map",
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
        ConnectedScanButton.IsEnabled = !locked;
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
