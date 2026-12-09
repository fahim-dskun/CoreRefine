using System.Security.Cryptography;
using System.Text;

namespace CoreRefine.Rules;

/// <summary>
/// Authenticates externally distributed rule catalogs using ECDSA P-256 detached signatures.
/// Unlike bare SHA-256 hashes, cryptographic signature verification prevents an attacker from
/// substituting both a malicious rule catalog and its checksum.
/// </summary>
public static class RuleCatalogAuthenticator
{
    public static bool VerifyCatalogSignature(
        string catalogJson,
        string base64Signature,
        string publicKeySpkiBase64)
    {
        if (string.IsNullOrWhiteSpace(catalogJson) ||
            string.IsNullOrWhiteSpace(base64Signature) ||
            string.IsNullOrWhiteSpace(publicKeySpkiBase64))
        {
            return false;
        }

        try
        {
            byte[] data = Encoding.UTF8.GetBytes(catalogJson);
            byte[] signature = Convert.FromBase64String(base64Signature.Trim());
            byte[] publicKeyBytes = Convert.FromBase64String(publicKeySpkiBase64.Trim());

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(publicKeyBytes, out _);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
        catch
        {
            return false;
        }
    }

    public static (string SignatureBase64, string PublicKeySpkiBase64) SignForTesting(string catalogJson)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] data = Encoding.UTF8.GetBytes(catalogJson);
        byte[] sig = ecdsa.SignData(data, HashAlgorithmName.SHA256);
        byte[] spki = ecdsa.ExportSubjectPublicKeyInfo();
        return (Convert.ToBase64String(sig), Convert.ToBase64String(spki));
    }
}
