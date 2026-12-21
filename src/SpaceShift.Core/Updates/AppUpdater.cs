using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using SpaceShift.Core.Rules;

namespace SpaceShift.Core.Updates;

/// <summary>A newer release on GitHub.</summary>
/// <param name="InstallerName">The installer for this PC's architecture, when the release has one.</param>
/// <param name="SignatureUrl">The installer's signature; without it the app won't install the release itself.</param>
public sealed record UpdateInfo(Version Version, string PageUrl, string? InstallerName, string? InstallerUrl, long InstallerBytes,
    string? SignatureUrl)
{
    public bool CanInstall => InstallerName is not null && InstallerUrl is not null && SignatureUrl is not null;
}

/// <summary><see cref="Update"/> is null when there is nothing newer, or when the check failed (<see cref="Error"/>).</summary>
public sealed record UpdateCheckResult(UpdateInfo? Update, string? Error);

public enum UpdateDownloadStatus { Ready, NotSigned, Failed, Cancelled }

public sealed record UpdateDownloadResult(UpdateDownloadStatus Status, VerifiedInstaller? Installer, string? Error);

/// <summary>
/// A downloaded installer whose signature checked out. The file stays open (others may read it, nobody may
/// change or delete it) until this is disposed, so it can't be swapped between the check and the installer reading it.
/// </summary>
public sealed class VerifiedInstaller : IDisposable
{
    private readonly FileStream _lock;

    internal VerifiedInstaller(string path, FileStream lockHandle)
    {
        Path = path;
        _lock = lockHandle;
    }

    public string Path { get; }

    public void Dispose() => _lock.Dispose();
}

/// <summary>
/// Checks GitHub for a newer release and downloads its installer. Nothing runs unless the installer is signed
/// with the project's key (<see cref="ReleaseSignature"/>), so taking over the GitHub account or the download
/// isn't enough to make the app install something else.
/// </summary>
public static class AppUpdater
{
    private const long MaxInstallerBytes = 1L << 30;

    public static Version CurrentVersion => ParseVersion(AppInfo.Version) ?? new Version(0, 0, 0);

    /// <summary>"x64" or "arm64", as in the installer's file name.</summary>
    public static string Architecture => RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

    /// <summary>"v1.2.0", "1.2.0" or "1.2.0-beta" → 1.2.0; null for anything else.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var core = text.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(core, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    /// <summary>Reads GitHub's "latest release" answer: the release if it is newer than <paramref name="current"/>, otherwise null.</summary>
    public static UpdateInfo? ReadLatestRelease(string json, Version current, string architecture)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        var version = ParseVersion(Text(root, "tag_name"));
        if (version is null || version <= current) return null;

        var page = Text(root, "html_url") is { } url && IsGitHub(url) ? url : AppInfo.ReleasesUrl;
        var name = $"SpaceShift-{version.ToString(3)}-win-{architecture}.msi";
        string? installerUrl = null, signatureUrl = null;
        long bytes = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var link = Text(asset, "browser_download_url");
                if (link is null || !IsGitHub(link)) continue;
                var assetName = Text(asset, "name");
                if (assetName == name)
                {
                    installerUrl = link;
                    bytes = asset.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : 0;
                }
                else if (assetName == name + ".sig")
                {
                    signatureUrl = link;
                }
            }
        }
        return new UpdateInfo(version, page, installerUrl is null ? null : name, installerUrl, bytes, signatureUrl);
    }

    public static async Task<UpdateCheckResult> CheckAsync(HttpClient http, Version? current = null, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AppInfo.LatestReleaseApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return new UpdateCheckResult(null, null); // no release yet
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(ct);
            return new UpdateCheckResult(ReadLatestRelease(json, current ?? CurrentVersion, Architecture), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return new UpdateCheckResult(null, ex.Message);
        }
    }

    /// <summary>
    /// Downloads the installer into <paramref name="folder"/> (emptied first) and checks its signature.
    /// Only a <see cref="UpdateDownloadStatus.Ready"/> result carries an installer; anything that fails the check is deleted.
    /// </summary>
    public static async Task<UpdateDownloadResult> DownloadAsync(HttpClient http, UpdateInfo update, string folder,
        IProgress<double>? progress = null, string publicKey = RulesUpdater.PublicKey, CancellationToken ct = default)
    {
        if (!update.CanInstall) return new UpdateDownloadResult(UpdateDownloadStatus.NotSigned, null, null);

        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder)) TryDelete(old);
        var path = Path.Combine(folder, update.InstallerName!);
        var partial = path + ".part";
        try
        {
            var signature = (await http.GetStringAsync(update.SignatureUrl, ct)).Trim();
            if (signature.Length is 0 or > 1024) return new UpdateDownloadResult(UpdateDownloadStatus.NotSigned, null, null);

            using (var response = await http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? update.InstallerBytes;
                if (total > MaxInstallerBytes) throw new InvalidDataException("The installer is larger than expected.");
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read, lastPercent = -1;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (done > MaxInstallerBytes) throw new InvalidDataException("The installer is larger than expected.");
                    if (total > 0 && (int)(done * 100 / total) is var percent && percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(Math.Min(1.0, percent / 100.0));
                    }
                }
            }
            File.Move(partial, path, overwrite: true);

            var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!ReleaseSignature.Verify(update.InstallerName!, handle, signature, publicKey))
            {
                handle.Dispose();
                TryDelete(path);
                return new UpdateDownloadResult(UpdateDownloadStatus.NotSigned, null, null);
            }
            handle.Position = 0;
            return new UpdateDownloadResult(UpdateDownloadStatus.Ready, new VerifiedInstaller(path, handle), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(partial);
            return new UpdateDownloadResult(UpdateDownloadStatus.Cancelled, null, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException
                                       or UnauthorizedAccessException)
        {
            TryDelete(partial);
            return new UpdateDownloadResult(UpdateDownloadStatus.Failed, null, ex.Message);
        }
    }

    private static bool IsGitHub(string url) => url.StartsWith("https://github.com/", StringComparison.Ordinal);

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
