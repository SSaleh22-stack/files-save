using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using SpaceShift.Core.Models;
using SpaceShift.Core.Scanning;
using Windows.Management.Deployment;

namespace SpaceShift.Core.Uninstalling;

public enum UninstallOutcome
{
    Uninstalled,
    /// <summary>The person said no, in the uninstaller or to Windows' administrator prompt.</summary>
    Cancelled,
    /// <summary>The person stopped waiting and Windows still lists the app.</summary>
    StillInstalled,
    /// <summary>The program that should uninstall the app is missing.</summary>
    NoUninstaller,
    Failed,
}

public sealed record UninstallResult(UninstallOutcome Outcome, string? Error = null, bool NeedsRestart = false);

public enum UninstallStage
{
    Running,
    /// <summary>The uninstaller closed but Windows still lists the app: it goes on in another program, or was cancelled.</summary>
    Closed,
    /// <summary>Windows no longer lists the app; its last files are being removed.</summary>
    Finishing,
}

/// <summary>
/// Uninstalls an app the way Windows does: a desktop app with its own uninstaller, a Store app through Windows.
/// SpaceShift never takes an installed app apart itself.
/// </summary>
public static partial class AppUninstaller
{
    private const int AlreadyGone = 1605, UserCancelled = 1602, RestartNeeded = 3010, RestartStarted = 1641, PromptDeclined = 1223;

    /// <summary>Things other apps may depend on: runtimes, redistributables, drivers.</summary>
    public static bool IsSharedComponent(InstalledApp app) => SharedComponent().IsMatch(app.Name);

    [GeneratedRegex(@"\b(redistributable|runtime|webview2|drivers?|\.net|directx|sdk|jre|jdk)\b|^java\b", RegexOptions.IgnoreCase)]
    private static partial Regex SharedComponent();

    /// <summary>Starts the app's uninstaller and waits until Windows no longer lists the app. Cancelling only stops the waiting.</summary>
    public static Task<UninstallResult> UninstallAsync(InstalledApp app, IProgress<UninstallStage>? stage = null, IProgress<int>? percent = null,
        CancellationToken stopWaiting = default) =>
        app.Kind == AppKind.Store
            ? RemoveStoreAppAsync(app, percent)
            : RunAsync(app, Start, Win32AppScanner.IsListed, TimeSpan.FromSeconds(1), stage, stopWaiting);

    /// <summary>A started uninstaller: whether it has closed, and how it ended when Windows can tell.</summary>
    internal interface IRunning : IDisposable
    {
        bool HasExited { get; }
        int? ExitCode { get; }
    }

    internal static async Task<UninstallResult> RunAsync(InstalledApp app, Func<UninstallCommand, IRunning?> start, Func<InstalledApp, bool> isListed,
        TimeSpan poll, IProgress<UninstallStage>? stage, CancellationToken stopWaiting)
    {
        if (!UninstallCommand.IsOffered(app) || UninstallCommand.Parse(app.UninstallCommand) is not { } command)
            return new UninstallResult(UninstallOutcome.NoUninstaller);

        IRunning? running;
        try { running = start(command); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == PromptDeclined) { return new UninstallResult(UninstallOutcome.Cancelled); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { return new UninstallResult(UninstallOutcome.Failed, ex.Message); }

        using (running)
        {
            stage?.Report(UninstallStage.Running);
            bool closed = false;
            try
            {
                while (true)
                {
                    bool exited = running is null || running.HasExited;
                    int? code = exited && command.IsWindowsInstaller ? running?.ExitCode : null;
                    if (!isListed(app) || code == AlreadyGone)
                    {
                        stage?.Report(UninstallStage.Finishing);
                        await SettleAsync(app, running, poll, stopWaiting);
                        return new UninstallResult(UninstallOutcome.Uninstalled, NeedsRestart: code is RestartNeeded or RestartStarted);
                    }
                    // Windows Installer does the work before it closes, so its answer is final. Other uninstallers' codes mean nothing dependable.
                    if (code == UserCancelled) return new UninstallResult(UninstallOutcome.Cancelled);
                    if (code is not (null or 0 or RestartNeeded or RestartStarted))
                        return new UninstallResult(UninstallOutcome.Failed, new Win32Exception(code.Value).Message + $" ({code})");
                    if (exited && !closed)
                    {
                        closed = true;
                        stage?.Report(UninstallStage.Closed);
                    }
                    await Task.Delay(poll, stopWaiting);
                }
            }
            catch (OperationCanceledException)
            {
                return new UninstallResult(isListed(app) ? UninstallOutcome.StillInstalled : UninstallOutcome.Uninstalled);
            }
        }
    }

    /// <summary>
    /// Uninstallers take the app off Windows' list before, or while, they delete its files. Waits until the uninstaller
    /// has closed and the app's folder has stopped changing, so files on their way out aren't shown as left behind.
    /// </summary>
    private static async Task SettleAsync(InstalledApp app, IRunning? running, TimeSpan poll, CancellationToken ct)
    {
        for (int i = 0; i < 60 && running is { HasExited: false }; i++) await Task.Delay(poll, ct);
        long before = -1;
        for (int i = 0; i < 60; i++)
        {
            long now = app.InstallLocation is { } folder && Directory.Exists(folder)
                ? await Task.Run(() => { var s = Sizing.FolderSizer.Measure(folder); return s.Files + s.Directories; }, ct)
                : 0;
            if (now == before) return;
            before = now;
            await Task.Delay(poll * 2, ct);
        }
    }

    private static IRunning? Start(UninstallCommand command)
    {
        // Through the shell, so that Windows asks for administrator permission when the uninstaller needs it.
        // Not started in the app's own folder: that would keep the folder from being deleted.
        var process = Process.Start(new ProcessStartInfo(command.Program, command.Arguments)
        {
            UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory,
        });
        return process is null ? null : new RunningProcess(process);
    }

    private sealed class RunningProcess(Process process) : IRunning
    {
        public bool HasExited
        {
            get
            {
                try { return process.HasExited; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return true; } // Not ours to look at.
            }
        }

        public int? ExitCode
        {
            get
            {
                try { return process.ExitCode; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return null; }
            }
        }

        public void Dispose() => process.Dispose();
    }

    private static async Task<UninstallResult> RemoveStoreAppAsync(InstalledApp app, IProgress<int>? percent)
    {
        try
        {
            var manager = new PackageManager();
            var package = manager.FindPackagesForUser(string.Empty, app.PackageFamilyName).FirstOrDefault();
            if (package is null) return new UninstallResult(UninstallOutcome.Uninstalled);
            var operation = manager.RemovePackageAsync(package.Id.FullName);
            operation.Progress = (_, p) => percent?.Report((int)p.percentage);
            var result = await operation;
            if (result.ExtendedErrorCode is { } error && error.HResult != 0)
                return new UninstallResult(UninstallOutcome.Failed, string.IsNullOrWhiteSpace(result.ErrorText) ? error.Message : result.ErrorText);
            return manager.FindPackagesForUser(string.Empty, app.PackageFamilyName).Any()
                ? new UninstallResult(UninstallOutcome.Failed)
                : new UninstallResult(UninstallOutcome.Uninstalled);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new UninstallResult(UninstallOutcome.Failed, ex.Message);
        }
    }
}
