using System.Security.Cryptography;
using System.Text;

namespace SpaceShift.Core.Updates;

/// <summary>
/// Release installers are signed with the project's key (the same ECDSA P-256 key as the app rules) in
/// "&lt;file&gt;.sig" next to them. The signature covers the file's name and its content, so a signed file can't be
/// passed off under another name, such as an old installer renamed to look like a newer version.
/// </summary>
public static class ReleaseSignature
{
    public static string Sign(string path, string privateKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        using var file = File.OpenRead(path);
        return Convert.ToBase64String(key.SignHash(Hash(Path.GetFileName(path), file), DSASignatureFormat.Rfc3279DerSequence));
    }

    /// <summary>True when <paramref name="signatureBase64"/> is the project's signature of <paramref name="name"/> with this content.</summary>
    public static bool Verify(string name, Stream content, string signatureBase64, string publicKeyBase64)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyHash(Hash(name, content), Convert.FromBase64String(signatureBase64.Trim()),
                DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    private static byte[] Hash(string name, Stream content)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes("SpaceShift release\n" + name + "\n"));
        var buffer = new byte[1 << 20];
        int read;
        while ((read = content.Read(buffer, 0, buffer.Length)) > 0) sha.AppendData(buffer, 0, read);
        return sha.GetHashAndReset();
    }
}
