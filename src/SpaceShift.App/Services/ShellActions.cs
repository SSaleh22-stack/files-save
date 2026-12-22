using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpaceShift.App.Services;

/// <summary>Things the app asks Windows to do: open a folder, open Settings, restart as administrator.</summary>
public static class ShellActions
{
    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    /// <summary>Opens the folder a file or folder is in, with it selected. Never opens the file itself.</summary>
    public static void ShowInFolder(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    public static void OpenRecycleBin() =>
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = true });

    /// <summary>Puts text on the clipboard (a folder path, for example).</summary>
    public static void CopyText(string text)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
    }

    public static async Task OpenUriAsync(string uri) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri(uri));

    /// <summary>
    /// Opens a GitHub issue in the browser, filled in with the app version, Windows version, what happened
    /// and the last errors (user name removed). Nothing is sent until the user submits it there.
    /// </summary>
    public static Task ReportProblemAsync(string title, string whatHappened, string? details = null)
    {
        details ??= RecentErrors();
        return OpenUriAsync(SpaceShift.Core.ProblemReport.BuildIssueUrl(title, whatHappened, details));
    }

    private static string? RecentErrors()
    {
        try
        {
            if (!File.Exists(CrashLog.FilePath)) return null;
            var text = File.ReadAllText(CrashLog.FilePath);
            return text.Length > 1500 ? text[^1500..] : text;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static bool IsAdministrator()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>Starts the app again elevated (a UAC prompt), then exits this instance.</summary>
    public static bool RestartAsAdministrator()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // The user said no to the UAC prompt.
        }
        Microsoft.UI.Xaml.Application.Current.Exit();
        return true;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public static double ScaleFor(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }
}
