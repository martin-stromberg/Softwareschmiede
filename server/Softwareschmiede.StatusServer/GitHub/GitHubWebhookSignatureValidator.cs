using System.Security.Cryptography;
using System.Text;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Validiert GitHub-Webhook-Signaturen aus <c>X-Hub-Signature-256</c>
/// gegen den exakten rohen Request-Body.</summary>
internal static class GitHubWebhookSignatureValidator
{
    private const string SignaturePrefix = "sha256=";
    private const int Sha256HexLength = 64;

    /// <summary>Prüft eine GitHub-HMAC-SHA256-Signatur zeitkonstant.</summary>
    /// <param name="webhookSecret">Das der Anbindung zugeordnete Webhook Secret.</param>
    /// <param name="rawPayload">Der exakte, unveränderte Request-Body.</param>
    /// <param name="signatureHeader">Der vollständige Signaturheader.</param>
    /// <returns><see langword="true"/>, wenn Format und Digest gültig sind.</returns>
    public static bool IsValid(string? webhookSecret, byte[] rawPayload, string? signatureHeader)
    {
        if (string.IsNullOrEmpty(webhookSecret) || rawPayload is null || string.IsNullOrEmpty(signatureHeader))
            return false;

        if (!signatureHeader.StartsWith(SignaturePrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var suppliedHex = signatureHeader[SignaturePrefix.Length..].Trim();
        if (suppliedHex.Length != Sha256HexLength)
            return false;

        byte[] suppliedDigest;
        try
        {
            suppliedDigest = Convert.FromHexString(suppliedHex);
        }
        catch (FormatException)
        {
            return false;
        }

        var expectedDigest = HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret), rawPayload);
        return SecretComparer.FixedTimeEquals(expectedDigest, suppliedDigest);
    }
}
