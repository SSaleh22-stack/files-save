using System.Diagnostics;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core;
using SpaceShift.Core.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class SettingsPage : Page
{
    private static readonly string[] Languages = ["system", "en", "ar"];
    private static readonly string[] Themes = ["light", "dark", "system"];
    private readonly string _themeAtStart = AppServices.Settings.Theme;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _loading = true;
        var s = AppServices.Settings;
        LanguageChoice.Items[0] = L10n.T("Settings_LanguageSystem");
        LanguageChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, s.Language));

        ThemeChoice.Items.Clear();
        foreach (var key in new[] { "Settings_ThemeLight", "Settings_ThemeDark", "Settings_ThemeSystem" }) ThemeChoice.Items.Add(L10n.T(key));
        ThemeChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Themes, s.Theme));
        ThemeRestart.IsOpen = false;

        ModeChoice.Items.Clear();
        ModeChoice.Items.Add(L10n.T("Settings_ModeSimple"));
        ModeChoice.Items.Add(L10n.T("Settings_ModeAdvanced"));
        ModeChoice.SelectedIndex = s.Mode == AppMode.Advanced ? 1 : 0;

        HashToggle.IsOn = s.VerifyByHash;
        BackupToggle.IsOn = s.KeepBackup;
        FolderName.Text = s.TargetFolderName;
        AdvancedCard.Visibility = s.Mode == AppMode.Advanced ? Visibility.Visible : Visibility.Collapsed;

        JournalPath.Text = L10n.F("Settings_DataPath", Path.GetDirectoryName(AppServices.Journal.DatabasePath));
        VersionText.Text = L10n.F("Settings_Version", AppInfo.Version);
        AutoRulesToggle.IsOn = s.AutoUpdateRules;
        ShowRulesStatus(null);
        UpdateService.Changed += Update_Changed;
        ShowUpdate();
        _loading = false;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        UpdateService.Changed -= Update_Changed;
        base.OnNavigatedFrom(e);
    }

    // ---------------------------------------------------------------- updates

    private void Update_Changed(object? sender, EventArgs e) => ShowUpdate();

    private void ShowUpdate()
    {
        var state = UpdateService.State;
        var update = UpdateService.Update;
        var version = update?.Version.ToString(3) ?? string.Empty;
        bool installHere = update is not null && update.CanInstall && UpdateService.CanInstallItself;

        UpdateStatus.Text = state switch
        {
            UpdateState.Checking => L10n.T("Update_Checking"),
            UpdateState.UpToDate => L10n.F("Update_UpToDate", AppInfo.Version),
            UpdateState.Available when installHere => L10n.F("Update_Available", version, Fmt.Bytes(update!.InstallerBytes)),
            UpdateState.Available when !UpdateService.CanInstallItself => L10n.F("Update_AvailablePortable", version),
            UpdateState.Available => L10n.F("Update_AvailableManual", version),
            UpdateState.Downloading => L10n.F("Update_Downloading", version, (int)Math.Round(UpdateService.Progress * 100)),
            UpdateState.Ready => L10n.F("Update_Ready", version),
            UpdateState.CheckFailed => L10n.T("Update_CheckFailed"),
            UpdateState.DownloadFailed => L10n.T("Update_DownloadFailed"),
            UpdateState.NotSigned => L10n.F("Update_NotSigned", version),
            UpdateState.Busy => L10n.T("Update_Busy"),
            _ => L10n.F("Update_Current", AppInfo.Version),
        };

        bool offer = update is not null && state is UpdateState.Available or UpdateState.DownloadFailed or UpdateState.Busy or UpdateState.Ready;
        bool install = offer && installHere;
        InstallUpdateButton.Content = L10n.T(state == UpdateState.Ready ? "Update_InstallNow" : "Update_Install");
        InstallUpdateButton.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
        DownloadPageButton.Visibility = (offer && !install) || state == UpdateState.NotSigned ? Visibility.Visible : Visibility.Collapsed;
        WhatsNewLink.Visibility = install || state == UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        CancelUpdateButton.Visibility = state == UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdatesButton.Visibility = state is UpdateState.Downloading or UpdateState.Ready ? Visibility.Collapsed : Visibility.Visible;
        CheckUpdatesButton.IsEnabled = state != UpdateState.Checking;
        UpdateProgress.Visibility = state == UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.Value = UpdateService.Progress * 100;
        UpdateRing.IsActive = state == UpdateState.Checking;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await UpdateService.CheckAsync();

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateService.WorkInProgress()) return;
        if (!await UpdateService.DownloadAsync()) return;
        // The user may have left the page while it downloaded: the button waits for them on the way back.
        if (!IsLoaded || XamlRoot is null || UpdateService.Update is not { } update) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.F("Update_ConfirmTitle", update.Version.ToString(3)),
            Content = new TextBlock { Text = L10n.T("Update_ConfirmBody"), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.T("Update_InstallNow"),
            CloseButtonText = L10n.T("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (UpdateService.WorkInProgress()) return;
        await UpdateService.InstallAsync();
    }

    private void CancelUpdate_Click(object sender, RoutedEventArgs e) => UpdateService.CancelDownload();

    private async void UpdatePage_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.OpenUriAsync(UpdateService.Update?.PageUrl ?? AppInfo.ReleasesUrl);

    private void ShowRulesStatus(string? extra)
    {
        var checkedAt = AppServices.Settings.RulesCheckedUtc is { } t ? Fmt.When(t) : L10n.T("Settings_RulesNever");
        RulesStatus.Text = L10n.F("Settings_RulesStatus", AppServices.Rules.Version, AppServices.Rules.Rules.Count, checkedAt)
                           + (extra is null ? string.Empty : Environment.NewLine + extra);
    }

    private async void CheckRules_Click(object sender, RoutedEventArgs e)
    {
        CheckRulesButton.IsEnabled = false;
        RulesProgress.IsActive = true;
        try
        {
            var result = await AppServices.CheckRulesAsync(force: true);
            ShowRulesStatus(result switch
            {
                { Error: not null } => L10n.T("Settings_RulesFailed"),
                { Updated: true } => L10n.F("Settings_RulesUpdated", result.Version),
                _ => L10n.T("Settings_RulesUpToDate"),
            });
        }
        catch (Exception ex)
        {
            CrashLog.Write("Rule update check failed", ex);
            ShowRulesStatus(L10n.T("Settings_RulesFailed"));
        }
        finally
        {
            CheckRulesButton.IsEnabled = true;
            RulesProgress.IsActive = false;
        }
    }

    private void AutoRules_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppServices.Settings.AutoUpdateRules = AutoRulesToggle.IsOn;
        AppServices.SaveSettings();
    }

    private async void Report_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.ReportProblemAsync(string.Empty, "(Describe what you were doing and what went wrong)");

    private async void Releases_Click(object sender, RoutedEventArgs e) =>
        await ShellActions.OpenUriAsync(AppInfo.ReleasesUrl);

    private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageChoice.SelectedIndex < 0) return;
        var code = Languages[LanguageChoice.SelectedIndex];
        if (code == AppServices.Settings.Language) return;
        AppServices.Settings.Language = code;
        AppServices.SaveSettings();
        ((App)Application.Current).RebuildWindow("settings");
    }

    private void Theme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeChoice.SelectedIndex < 0) return;
        AppServices.Settings.Theme = Themes[ThemeChoice.SelectedIndex];
        AppServices.SaveSettings();
        ThemeRestart.IsOpen = AppServices.Settings.Theme != _themeAtStart;
    }

    private void RestartNow_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        Application.Current.Exit();
    }

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModeChoice.SelectedIndex < 0) return;
        AppServices.SetMode(ModeChoice.SelectedIndex == 1 ? AppMode.Advanced : AppMode.Simple);
        AdvancedCard.Visibility = AppServices.IsAdvanced ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Hash_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppServices.Settings.VerifyByHash = HashToggle.IsOn;
        AppServices.SaveSettings();
    }

    private void Backup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppServices.Settings.KeepBackup = BackupToggle.IsOn;
        AppServices.SaveSettings();
    }

    private void FolderName_LostFocus(object sender, RoutedEventArgs e)
    {
        var name = MovePlanner.SanitizeFolderName(FolderName.Text);
        FolderName.Text = name;
        if (name == AppServices.Settings.TargetFolderName) return;
        AppServices.Settings.TargetFolderName = name;
        AppServices.SaveSettings();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) =>
        ShellActions.OpenFolder(Path.GetDirectoryName(AppServices.Journal.DatabasePath)!);
}
