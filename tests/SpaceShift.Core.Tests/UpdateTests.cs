using System.Net;
using SpaceShift.Core.Rules;
using SpaceShift.Core.Updates;

namespace SpaceShift.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly TempArea _area = new();
    private static readonly (string PrivatePem, string PublicBase64) Key = RulesUpdater.CreateKey();

    public void Dispose() => _area.Dispose();

    [Theory]
    [InlineData("v1.2.0", "1.2.0")]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("v1.2", "1.2.0")]
    [InlineData("1.3.0-beta", "1.3.0")]
    [InlineData("1.1.0+eec3015", "1.1.0")]
    public void Versions_are_read_from_tags(string tag, string expected) =>
        Assert.Equal(Version.Parse(expected), AppUpdater.ParseVersion(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    public void Anything_else_is_not_a_version(string? tag) => Assert.Null(AppUpdater.ParseVersion(tag));

    [Fact]
    public void A_newer_release_with_a_signed_installer_can_be_installed()
    {
        var update = AppUpdater.ReadLatestRelease(Release("v1.2.0"), new Version(1, 1, 0), "x64");

        Assert.NotNull(update);
        Assert.Equal(new Version(1, 2, 0), update!.Version);
        Assert.Equal("SpaceShift-1.2.0-win-x64.msi", update.InstallerName);
        Assert.Equal(Url("SpaceShift-1.2.0-win-x64.msi"), update.InstallerUrl);
        Assert.Equal(Url("SpaceShift-1.2.0-win-x64.msi.sig"), update.SignatureUrl);
        Assert.Equal(1234, update.InstallerBytes);
        Assert.True(update.CanInstall);
    }

    [Theory]
    [InlineData("v1.1.0")]
    [InlineData("v1.0.0")]
    public void The_same_or_an_older_release_is_not_an_update(string tag) =>
        Assert.Null(AppUpdater.ReadLatestRelease(Release(tag), new Version(1, 1, 0), "x64"));

    [Fact]
    public void Drafts_and_pre_releases_are_ignored()
    {
        Assert.Null(AppUpdater.ReadLatestRelease(Release("v9.0.0", extra: "\"draft\": true,"), new Version(1, 1, 0), "x64"));
        Assert.Null(AppUpdater.ReadLatestRelease(Release("v9.0.0", extra: "\"prerelease\": true,"), new Version(1, 1, 0), "x64"));
    }

    [Fact]
    public void Without_a_signature_or_an_installer_for_this_PC_only_the_page_is_offered()
    {
        var unsigned = AppUpdater.ReadLatestRelease(Release("v1.2.0", signed: false), new Version(1, 1, 0), "x64");
        Assert.NotNull(unsigned);
        Assert.False(unsigned!.CanInstall);

        var arm = AppUpdater.ReadLatestRelease(Release("v1.2.0"), new Version(1, 1, 0), "arm64");
        Assert.NotNull(arm);
        Assert.False(arm!.CanInstall);
        Assert.StartsWith("https://github.com/", arm.PageUrl);
    }

    [Fact]
    public void Downloads_from_outside_GitHub_are_not_used()
    {
        var json = Release("v1.2.0").Replace("https://github.com/SSaleh22-stack/files-save/releases/download/", "https://example.com/");
        var update = AppUpdater.ReadLatestRelease(json, new Version(1, 1, 0), "x64");
        Assert.NotNull(update);
        Assert.False(update!.CanInstall);
    }

    [Fact]
    public void A_signature_covers_the_name_and_every_byte()
    {
        var file = _area.P("SpaceShift-1.2.0-win-x64.msi");
        Directory.CreateDirectory(_area.Root);
        File.WriteAllBytes(file, Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray());
        var signature = ReleaseSignature.Sign(file, Key.PrivatePem);

        using (var good = File.OpenRead(file))
            Assert.True(ReleaseSignature.Verify("SpaceShift-1.2.0-win-x64.msi", good, signature, Key.PublicBase64));
        // An old installer renamed to look newer doesn't pass.
        using (var renamed = File.OpenRead(file))
            Assert.False(ReleaseSignature.Verify("SpaceShift-9.0.0-win-x64.msi", renamed, signature, Key.PublicBase64));
        // Another key doesn't pass (here: the project's real key).
        using (var otherKey = File.OpenRead(file))
            Assert.False(ReleaseSignature.Verify("SpaceShift-1.2.0-win-x64.msi", otherKey, signature, RulesUpdater.PublicKey));
        // One changed byte doesn't pass.
        var bytes = File.ReadAllBytes(file);
        bytes[150_000] ^= 1;
        Assert.False(ReleaseSignature.Verify("SpaceShift-1.2.0-win-x64.msi", new MemoryStream(bytes), signature, Key.PublicBase64));
        Assert.False(ReleaseSignature.Verify("SpaceShift-1.2.0-win-x64.msi", new MemoryStream(bytes), "not base64!", Key.PublicBase64));
    }

    [Fact]
    public async Task A_signed_download_is_ready_and_stays_locked_until_disposed()
    {
        var installer = Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7)).ToArray();
        var signature = SignBytes("SpaceShift-1.2.0-win-x64.msi", installer);
        using var http = new HttpClient(new FakeGitHub(installer, signature));
        var reports = new List<double>();

        var result = await AppUpdater.DownloadAsync(http, Update(), _area.P("updates"), new SyncProgress(reports.Add), Key.PublicBase64);

        Assert.Equal(UpdateDownloadStatus.Ready, result.Status);
        Assert.NotNull(result.Installer);
        Assert.Equal(installer, File.ReadAllBytes(result.Installer!.Path));
        Assert.Equal(1.0, reports.Last());
        Assert.ThrowsAny<IOException>(() => File.Delete(result.Installer.Path));
        result.Installer.Dispose();
        File.Delete(result.Installer.Path);
    }

    [Fact]
    public async Task A_download_with_a_bad_signature_is_deleted()
    {
        var installer = new byte[50_000];
        var signature = SignBytes("SpaceShift-1.2.0-win-x64.msi", new byte[50_001]);
        using var http = new HttpClient(new FakeGitHub(installer, signature));

        var result = await AppUpdater.DownloadAsync(http, Update(), _area.P("updates"), null, Key.PublicBase64);

        Assert.Equal(UpdateDownloadStatus.NotSigned, result.Status);
        Assert.Null(result.Installer);
        Assert.Empty(Directory.GetFiles(_area.P("updates")));
    }

    [Fact]
    public async Task A_failed_download_leaves_nothing_behind()
    {
        using var http = new HttpClient(new FakeGitHub(null, "sig"));

        var result = await AppUpdater.DownloadAsync(http, Update(), _area.P("updates"), null, Key.PublicBase64);

        Assert.Equal(UpdateDownloadStatus.Failed, result.Status);
        Assert.Empty(Directory.GetFiles(_area.P("updates")));
    }

    [Fact]
    public async Task A_release_the_app_cant_verify_is_never_downloaded()
    {
        var unsigned = Update() with { SignatureUrl = null };
        using var http = new HttpClient(new FakeGitHub(new byte[10], "sig"));

        var result = await AppUpdater.DownloadAsync(http, unsigned, _area.P("updates"), null, Key.PublicBase64);

        Assert.Equal(UpdateDownloadStatus.NotSigned, result.Status);
        Assert.False(Directory.Exists(_area.P("updates")));
    }

    [Fact]
    public async Task The_check_reads_GitHubs_latest_release()
    {
        using var newer = new HttpClient(new FakeGitHub(null, null, Release("v1.2.0")));
        var found = await AppUpdater.CheckAsync(newer, new Version(1, 1, 0));
        Assert.Null(found.Error);
        Assert.Equal(new Version(1, 2, 0), found.Update?.Version);

        using var none = new HttpClient(new FakeGitHub(null, null, null));
        var nothing = await AppUpdater.CheckAsync(none, new Version(1, 1, 0));
        Assert.Null(nothing.Error);
        Assert.Null(nothing.Update);

        using var broken = new HttpClient(new FakeGitHub(null, null, "{ not json"));
        Assert.NotNull((await AppUpdater.CheckAsync(broken, new Version(1, 1, 0))).Error);
    }

    // ---------------------------------------------------------------- helpers

    private static string Url(string name) => "https://github.com/SSaleh22-stack/files-save/releases/download/v1.2.0/" + name;

    private static UpdateInfo Update() => new(new Version(1, 2, 0), "https://github.com/SSaleh22-stack/files-save/releases/tag/v1.2.0",
        "SpaceShift-1.2.0-win-x64.msi", Url("SpaceShift-1.2.0-win-x64.msi"), 0, Url("SpaceShift-1.2.0-win-x64.msi.sig"));

    private static string Release(string tag, bool signed = true, string extra = "")
    {
        var v = tag.TrimStart('v');
        var sig = signed
            ? $$""", { "name": "SpaceShift-{{v}}-win-x64.msi.sig", "size": 96, "browser_download_url": "{{Url($"SpaceShift-{v}-win-x64.msi.sig")}}" }"""
            : "";
        return $$"""
            {
              "tag_name": "{{tag}}", {{extra}}
              "html_url": "https://github.com/SSaleh22-stack/files-save/releases/tag/{{tag}}",
              "assets": [
                { "name": "SpaceShift-{{v}}-win-x64.msi", "size": 1234, "browser_download_url": "{{Url($"SpaceShift-{v}-win-x64.msi")}}" },
                { "name": "SpaceShift-{{v}}-win-x64.zip", "size": 999, "browser_download_url": "{{Url($"SpaceShift-{v}-win-x64.zip")}}" }{{sig}}
              ]
            }
            """;
    }

    private string SignBytes(string name, byte[] content)
    {
        var path = _area.P("signing", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return ReleaseSignature.Sign(path, Key.PrivatePem);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>Answers like GitHub: the latest-release API, the installer (null: a server error) and its signature.</summary>
    private sealed class FakeGitHub(byte[]? installer, string? signature, string? latestJson = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            HttpResponseMessage response =
                url.StartsWith("https://api.github.com/", StringComparison.Ordinal)
                    ? latestJson is null ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent(latestJson) }
                : url.EndsWith(".sig", StringComparison.Ordinal)
                    ? signature is null ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent(signature + "\n") }
                : installer is null ? new(HttpStatusCode.InternalServerError) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(installer) };
            return Task.FromResult(response);
        }
    }
}
