using System.Text.Json;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Reine Hilfslogik zum sicheren Extrahieren von <c>owner/repo</c> und numerischen
/// Repository-Ids aus GitHub-URLs und Webhook-JSON. Es werden ausschließlich
/// <c>github.com</c>-Hosts berücksichtigt; Payloads werden nicht geloggt.</summary>
public static class GitHubRepositoryObservationParser
{
    /// <summary>Extrahiert <c>owner/repo</c> aus einer GitHub-URL
    /// (z. B. Repository-, Issue- oder Pull-Request-URLs).</summary>
    /// <param name="url">Die zu prüfende URL.</param>
    /// <returns>Der vollständige Name oder <c>null</c>, wenn die URL nicht eindeutig
    /// einem <c>github.com</c>-Repository zugeordnet werden kann.</returns>
    public static string? TryParseFullNameFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return null;
        }

        var owner = segments[0];
        var name = segments[1];
        if (!IsValidNamePart(owner) || !IsValidNamePart(name))
        {
            return null;
        }

        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return owner + "/" + name;
    }

    /// <summary>Extrahiert numerische Repository-Id und vollständigen Namen aus der
    /// <c>repository</c>-Struktur einer signaturvalidierten Webhook-Payload.</summary>
    /// <param name="rawPayload">Die rohe JSON-Payload.</param>
    /// <returns>Id und vollständiger Name oder <c>null</c> bei fehlenden/ungültigen Feldern.</returns>
    public static (long RepositoryId, string FullName)? TryParseWebhookRepository(byte[]? rawPayload)
    {
        if (rawPayload is null || rawPayload.Length == 0)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawPayload);
            if (!document.RootElement.TryGetProperty("repository", out var repository)
                || repository.ValueKind != JsonValueKind.Object
                || !repository.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.Number
                || !repository.TryGetProperty("full_name", out var fullNameElement)
                || fullNameElement.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var fullName = fullNameElement.GetString();
            if (string.IsNullOrWhiteSpace(fullName) || !fullName.Contains('/'))
            {
                return null;
            }

            return (idElement.GetInt64(), fullName);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Prüft, ob ein einzelner Namesteil als GitHub-Owner/-Repository-Name plausibel ist.</summary>
    private static bool IsValidNamePart(string part)
    {
        if (string.IsNullOrWhiteSpace(part) || part.Length > 200)
        {
            return false;
        }

        foreach (var c in part)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
