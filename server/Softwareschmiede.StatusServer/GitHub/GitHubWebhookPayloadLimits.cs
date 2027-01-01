using System.Security.Cryptography;
using System.Text;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Einheitliche Größen- und Integritätsregeln für GitHub-Webhook-Rohpayloads.</summary>
public static class GitHubWebhookPayloadLimits
{
    /// <summary>Maximale durable bzw. transportierte Rohpayload-Größe je Ereignis (256 KiB).</summary>
    public const int MaximumRawPayloadBytes = 256 * 1024;

    /// <summary>Erzeugt die durable bzw. transportierte Nutzlast, höchstens auf 256 KiB trunkiert.</summary>
    /// <param name="rawPayload">Die vollständige Originalpayload.</param>
    /// <returns>Die unveränderte oder trunkierte Payload.</returns>
    public static byte[] TruncateForStorage(byte[] rawPayload)
    {
        ArgumentNullException.ThrowIfNull(rawPayload);
        if (rawPayload.Length <= MaximumRawPayloadBytes)
            return rawPayload;
        var length = FindUtf8PrefixLength(rawPayload, MaximumRawPayloadBytes);
        var truncated = new byte[length];
        Buffer.BlockCopy(rawPayload, 0, truncated, 0, length);
        return truncated;
    }

    /// <summary>Bildet den kleingeschriebenen SHA-256-Hexdigest der vollständigen Originalpayload.</summary>
    /// <param name="rawPayload">Die vollständige Originalpayload vor jeder Trunkierung.</param>
    /// <returns>Der SHA-256-Hexdigest in Kleinbuchstaben.</returns>
    public static string CreateOriginalSha256(byte[] rawPayload)
    {
        ArgumentNullException.ThrowIfNull(rawPayload);
        return Convert.ToHexString(SHA256.HashData(rawPayload)).ToLowerInvariant();
    }

    // Schneidet eine am Ende unvollständige UTF-8-Sequenz vollständig ab. Dadurch bleibt
    // auch die transportierte Textform innerhalb der 256-KiB-Grenze und enthält keine
    // Ersatzzeichen, die den Rohinhalt zusätzlich verändern würden.
    private static int FindUtf8PrefixLength(byte[] payload, int length)
    {
        if (length == 0 || payload[length - 1] < 0x80)
            return length;

        var sequenceStart = length - 1;
        while (sequenceStart > 0 && (payload[sequenceStart] & 0xC0) == 0x80)
            sequenceStart--;

        var lead = payload[sequenceStart];
        if (lead < 0x80)
            return length;
        var expectedLength = lead switch
        {
            >= 0xC2 and <= 0xDF => 2,
            >= 0xE0 and <= 0xEF => 3,
            >= 0xF0 and <= 0xF4 => 4,
            _ => 1,
        };
        return length - sequenceStart == expectedLength ? length : sequenceStart;
    }

    /// <summary>Wandelt die durable UTF-8-Nutzlast für den JSON-Transport in eine Zeichenfolge um.</summary>
    /// <param name="storedPayload">Die bereits ggf. trunkierte Payload.</param>
    /// <returns>Der UTF-8-Text der gespeicherten Payload.</returns>
    public static string ToTransportString(byte[] storedPayload)
    {
        ArgumentNullException.ThrowIfNull(storedPayload);
        return Encoding.UTF8.GetString(storedPayload);
    }
}
