using System.Security.Cryptography;
using System.Text;

namespace FilesSave.Core.Rules;

/// <summary>
/// Community rule updates. The rules file on GitHub is signed with the project's private key;
/// the app only accepts a download whose ECDSA P-256 signature checks out against the public key below
/// and whose version is newer than what it already has.
/// </summary>
public static class RulesUpdater
{
    /// <summary>Public half of the rules signing key (SubjectPublicKeyInfo, base64). The private half never leaves the maintainer's PC.</summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAETCjKuS19Fsbw8AnXk+++dUjaTPYeJHpTSE9a0v0jd3ANfedxIfdIe8n3sUYiyK6xEp+nxnZq80nqF6dMreU8SA==";

    public static string CacheFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilesSave", "rules");

    /// <summary>The built-in rules, or the downloaded ones when they are valid and newer.</summary>
    public static RulesDatabase LoadBest(string? cacheFolder = null, string publicKey = PublicKey)
    {
        var builtIn = RulesDatabase.LoadBuiltIn();
        var cached = LoadCached(cacheFolder ?? CacheFolder, publicKey);
        return cached is not null && cached.Version > builtIn.Version ? cached : builtIn;
    }

    private static RulesDatabase? LoadCached(string folder, string publicKey)
    {
        try
        {
            var json = Path.Combine(folder, "apps.json");
            var sig = Path.Combine(folder, "apps.json.sig");
            if (!File.Exists(json) || !File.Exists(sig)) return null;
            var data = File.ReadAllBytes(json);
            if (!Verify(data, File.ReadAllText(sig), publicKey)) return null;
            return RulesDatabase.FromJson(Encoding.UTF8.GetString(data));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Downloads the signed rules; keeps them only if the signature is valid and the version is newer.</summary>
    public static async Task<RulesUpdateResult> CheckAsync(HttpClient http, int currentVersion, string? baseUrl = null,
        string? cacheFolder = null, string publicKey = PublicKey, CancellationToken ct = default)
    {
        baseUrl ??= AppInfo.RawRulesBaseUrl;
        cacheFolder ??= CacheFolder;
        try
        {
            var data = await http.GetByteArrayAsync(baseUrl + "apps.json", ct);
            var signature = (await http.GetStringAsync(baseUrl + "apps.json.sig", ct)).Trim();
            if (!Verify(data, signature, publicKey))
                return new RulesUpdateResult(false, currentVersion, "The downloaded rules aren't signed by the project; ignored.");
            var downloaded = RulesDatabase.FromJson(Encoding.UTF8.GetString(data));
            if (downloaded.Version <= currentVersion)
                return new RulesUpdateResult(false, currentVersion, null);
            Directory.CreateDirectory(cacheFolder);
            await File.WriteAllBytesAsync(Path.Combine(cacheFolder, "apps.json"), data, ct);
            await File.WriteAllTextAsync(Path.Combine(cacheFolder, "apps.json.sig"), signature, ct);
            return new RulesUpdateResult(true, downloaded.Version, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            return new RulesUpdateResult(false, currentVersion, ex.Message);
        }
    }

    public static bool Verify(byte[] data, string signatureBase64, string publicKeyBase64)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyData(data, Convert.FromBase64String(signatureBase64), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static string Sign(byte[] data, string privateKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    /// <summary>A new P-256 key pair: (private key PEM, public key base64).</summary>
    public static (string PrivatePem, string PublicBase64) CreateKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }
}

public sealed record RulesUpdateResult(bool Updated, int Version, string? Error);
