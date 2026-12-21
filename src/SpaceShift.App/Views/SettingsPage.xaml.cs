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
        _loading = false;
    }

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
