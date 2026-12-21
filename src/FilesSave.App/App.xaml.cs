using FilesSave.App.Localization;
using FilesSave.App.Services;
using Microsoft.UI.Xaml;

namespace FilesSave.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        L10n.SetLanguage(AppServices.Settings.Language);
        // The theme is chosen at start-up; changing it in Settings asks for a restart.
        if (AppServices.Settings.Theme == "light") RequestedTheme = ApplicationTheme.Light;
        else if (AppServices.Settings.Theme == "dark") RequestedTheme = ApplicationTheme.Dark;

        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var argv = Environment.GetCommandLineArgs();
        int demo = Array.IndexOf(argv, "--demo-app");
        if (demo >= 0 && demo + 1 < argv.Length) AppServices.DemoAppFolder = argv[demo + 1];

        // Finish or roll back anything a crash or power cut interrupted, before showing anything.
        try
        {
            AppServices.RecoveredAtStartup = AppServices.RecoverAll();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Recovery at startup failed", ex);
        }

        _window = new MainWindow();
        _window.Activate();
        _ = AppServices.Inventory.RefreshAsync();
        _ = UpdateRulesQuietlyAsync();
    }

    private static async Task UpdateRulesQuietlyAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            await AppServices.CheckRulesAsync(force: false);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Rule update check failed", ex);
        }
    }

    /// <summary>Recreates the window so a new language (and its layout direction) applies everywhere.</summary>
    public void RebuildWindow(string page)
    {
        L10n.SetLanguage(AppServices.Settings.Language);
        var old = _window;
        _window = new MainWindow(page);
        _window.Activate();
        old?.Close();
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        CrashLog.Write("Unhandled exception", e.Exception);
    }
}

internal static class CrashLog
{
    public static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilesSave", "errors.log");

    public static void Write(string what, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"[{DateTime.Now:O}] {what}: {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
