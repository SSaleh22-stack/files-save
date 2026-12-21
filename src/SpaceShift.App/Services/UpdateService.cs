using System.Diagnostics;
using SpaceShift.Core;
using SpaceShift.Core.Updates;
using Microsoft.UI.Xaml;

namespace SpaceShift.App.Services;

internal enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Ready, CheckFailed, DownloadFailed, NotSigned, Busy }

/// <summary>
/// Settings > Updates. Kept here rather than on the page, so a check or a download carries on when the user
/// goes to another page and the page shows where it is on the way back.
/// </summary>
internal static class UpdateService
{
    private static CancellationTokenSource? _download;

    public static UpdateState State { get; private set; }

    /// <summary>The newer release found by the last check.</summary>
    public static UpdateInfo? Update { get; private set; }

    /// <summary>The downloaded installer, once its signature checked out (<see cref="UpdateState.Ready"/>).</summary>
    public static VerifiedInstaller? ReadyInstaller { get; private set; }

    public static double Progress { get; private set; }

    public static event EventHandler? Changed;

    /// <summary>Installed with the MSI (the helper sits next to the app), so the app can run the new installer itself.
    /// The portable copy sends the user to the release page instead.</summary>
    public static bool CanInstallItself => AppServices.HelperPath is not null;

    private static string DownloadFolder => Path.Combine(Path.GetTempPath(), "SpaceShift-update");

    public static async Task CheckAsync()
    {
        if (State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready) return;
        Set(UpdateState.Checking);
        using var http = CreateClient(TimeSpan.FromSeconds(20));
        var result = await AppUpdater.CheckAsync(http);
        Update = result.Update;
        Set(result.Error is not null ? UpdateState.CheckFailed : Update is null ? UpdateState.UpToDate : UpdateState.Available);
    }

    /// <summary>Downloads the update and checks its signature. True when it is <see cref="UpdateState.Ready"/> to install.</summary>
    public static async Task<bool> DownloadAsync()
    {
        if (ReadyInstaller is not null)
        {
            Set(UpdateState.Ready);
            return true;
        }
        if (Update is null || State is UpdateState.Downloading or UpdateState.Checking) return false;
        _download = new CancellationTokenSource();
        Progress = 0;
        Set(UpdateState.Downloading);
        try
        {
            using var http = CreateClient(Timeout.InfiniteTimeSpan);
            var progress = new Progress<double>(p =>
            {
                Progress = p;
                Changed?.Invoke(null, EventArgs.Empty);
            });
            var result = await AppUpdater.DownloadAsync(http, Update, DownloadFolder, progress, ct: _download.Token);
            if (result.Error is not null) CrashLog.Write("Update download failed", new IOException(result.Error));
            ReadyInstaller = result.Installer;
            Set(result.Status switch
            {
                UpdateDownloadStatus.Ready => UpdateState.Ready,
                UpdateDownloadStatus.NotSigned => UpdateState.NotSigned,
                UpdateDownloadStatus.Cancelled => UpdateState.Available,
                _ => UpdateState.DownloadFailed,
            });
            return State == UpdateState.Ready;
        }
        finally
        {
            _download.Dispose();
            _download = null;
        }
    }

    public static void CancelDownload() => _download?.Cancel();

    /// <summary>Moves and other operations must not be cut off by the app closing for the installer.</summary>
    public static bool WorkInProgress()
    {
        if (AppServices.Journal.Unfinished().Count == 0) return false;
        Set(UpdateState.Busy);
        return true;
    }

    /// <summary>Starts the installer, then closes the app so the installer can replace its files.</summary>
    public static async Task InstallAsync()
    {
        if (ReadyInstaller is null) return;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) { UseShellExecute = false };
        start.ArgumentList.Add("/i");
        start.ArgumentList.Add(ReadyInstaller.Path);
        using var process = Process.Start(start);
        // The installer stays locked until the app exits: give msiexec time to open it first.
        await Task.Run(() =>
        {
            try { process?.WaitForInputIdle(10_000); }
            catch (InvalidOperationException) { }
        });
        await Task.Delay(1500);
        Application.Current.Exit();
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SpaceShift/" + AppInfo.Version);
        return http;
    }

    private static void Set(UpdateState state)
    {
        State = state;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
