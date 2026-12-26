using System.Globalization;
using System.Text;
using System.Text.Json;
using Softwareschmiede.Domain.Entities;

namespace Softwareschmiede.Application.Services;

/// <summary>Erzeugt die nutzerseitige, geheimnisfreie Ereigniszeile eines zugestellten
/// Orchestrierungsereignisses. Die Kuratierung arbeitet nach einer bewusst kleinen Allowlist:
/// Ereignisart, Quellobjekt, Repository, Auslöser und Zeitpunkt. Weder der vollständige
/// normalisierte JSON-Datensatz noch Rohpayloads, Ereignis-Bodytexte, Host-Prompts oder
/// Boundary-Marker gelangen in die Anzeigezeile.</summary>
public static class ProjectOrchestrationEventTranscriptCurator
{
    /// <summary>Erzeugt die kuratierte Anzeigezeile eines Ereignisses. Fehlende Felder führen
    /// zu einer neutralen Darstellung; es wird niemals auf die Rohpayload ausgewichen.</summary>
    public static string Curate(ProjectOrchestrationEvent orchestrationEvent)
    {
        ArgumentNullException.ThrowIfNull(orchestrationEvent);

        string? referenceKind = null;
        int? referenceNumber = null;
        string? referenceTitle = null;
        string? repositoryFullName = null;
        string? actorLogin = null;
        if (!string.IsNullOrWhiteSpace(orchestrationEvent.NormalizedPayload))
        {
            try
            {
                using var document = JsonDocument.Parse(orchestrationEvent.NormalizedPayload);
                var root = document.RootElement;
                if (TryGetProperty(root, "Reference", out var reference))
                {
                    referenceKind = GetString(reference, "Kind");
                    referenceNumber = GetInt32(reference, "Number");
                    referenceTitle = GetString(reference, "TitleOrName");
                }
                if (TryGetProperty(root, "Repository", out var repository))
                    repositoryFullName = GetString(repository, "FullName");
                if (TryGetProperty(root, "Sender", out var sender))
                    actorLogin = GetString(sender, "Login");
                if (string.IsNullOrWhiteSpace(actorLogin) && TryGetProperty(root, "Actor", out var actor))
                    actorLogin = GetString(actor, "Login");
            }
            catch (JsonException)
            {
                // Eine beschädigte oder zukünftig abweichende Normalform ist kein Grund, auf die
                // Rohpayload zurückzufallen. Die neutrale Darstellung unten bleibt geheimnisfrei.
            }
        }

        var kindText = TranslateKind(orchestrationEvent.Kind, orchestrationEvent.EventType);
        var source = FormatSourceObject(referenceKind, referenceNumber, referenceTitle, repositoryFullName);
        var timeText = orchestrationEvent.OccurredUtc.ToUniversalTime().ToString("dd.MM.yyyy HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
        var actorText = string.IsNullOrWhiteSpace(actorLogin)
            ? string.Empty
            : $" — ausgelöst von {Sanitize(actorLogin, 80)}";
        return Sanitize($"{kindText}: {source} — {timeText}{actorText}", 500);
    }

    /// <summary>Neutrale leseseitige Ersatzdarstellung eines alten Ereignisbatch-Eintrags,
    /// dessen Ereignisdaten nicht mehr aufgelöst werden können. Der technische Promptinhalt der
    /// Originalzeile wird bewusst nicht übernommen.</summary>
    public static string CreateLegacyUnavailableText()
        => "Ältere Ereignisaufzeichnung: Ein früherer Ereignisbatch wurde zugestellt. Die ursprüngliche technische Aufzeichnung bleibt gespeichert, wird aber nicht als Chat-Text dargestellt.";

    /// <summary>Neutrale leseseitige Ersatzdarstellung eines technischen Host-/Initialprompts
    /// aus Altbeständen.</summary>
    public static string CreateLegacyTechnicalHostText()
        => "Ältere technische Aufzeichnung: Ein früherer Host- oder Systemprompt wird aus Gründen der Lesbarkeit und Geheimnisminimierung nicht als Chat-Text dargestellt.";

    private static string TranslateKind(string? kind, string? eventType)
    {
        var effective = !string.IsNullOrWhiteSpace(kind) ? kind : eventType;
        return effective switch
        {
            "issueOpened" => "Issue erstellt",
            "issueCommentAdded" => "Issue-Kommentar hinzugefügt",
            "pullRequestOpened" => "Pull Request erstellt",
            "pullRequestCommentAdded" => "Pull-Request-Kommentar hinzugefügt",
            "issueAssigned" => "Issue zugewiesen",
            "pullRequestAssigned" => "Pull Request zugewiesen",
            "pullRequestReviewRequested" => "Pull-Request-Review angefordert",
            "issueClosed" => "Issue geschlossen",
            "pullRequestClosed" => "Pull Request geschlossen",
            "issueReopened" => "Issue wiedereröffnet",
            "securityVulnerabilityOpened" => "Security-Hinweis erstellt oder wiedereröffnet",
            "securityVulnerabilityClosed" => "Security-Hinweis geschlossen",
            "workflowRunFailed" => "Workflow-Lauf fehlgeschlagen oder handlungsbedürftig",
            { Length: > 0 } value => "Orchestrierungsereignis " + Sanitize(value, 120),
            _ => "Orchestrierungsereignis",
        };
    }

    private static string FormatSourceObject(string? referenceKind, int? referenceNumber, string? referenceTitle, string? repositoryFullName)
    {
        var objectText = referenceKind?.ToLowerInvariant() switch
        {
            "issue" when referenceNumber.HasValue => $"Issue #{referenceNumber.Value}",
            "pullrequest" or "pull_request" or "pull-request" when referenceNumber.HasValue => $"Pull Request #{referenceNumber.Value}",
            "securityalert" or "security_alert" or "security-alert" when referenceNumber.HasValue => $"Security-Hinweis #{referenceNumber.Value}",
            "workflowrun" or "workflow_run" or "workflow-run" when referenceNumber.HasValue => $"Workflow-Lauf #{referenceNumber.Value}",
            { Length: > 0 } known when referenceNumber.HasValue => Sanitize(known, 80) + " #" + referenceNumber.Value,
            { Length: > 0 } known => Sanitize(known, 80),
            _ when referenceNumber.HasValue => "Ereignisobjekt #" + referenceNumber.Value,
            _ => "Repository-Ereignis",
        };
        if (!string.IsNullOrWhiteSpace(referenceTitle))
            objectText += " „" + Sanitize(referenceTitle, 160) + "“";
        return string.IsNullOrWhiteSpace(repositoryFullName)
            ? objectText
            : objectText + " in " + Sanitize(repositoryFullName, 200);
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement property)
    {
        property = default;
        if (element.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var candidate in element.EnumerateObject())
        {
            if (string.Equals(candidate.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                property = candidate.Value;
                return true;
            }
        }
        return false;
    }

    private static string? GetString(JsonElement element, string propertyName)
        => TryGetProperty(element, propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static int? GetInt32(JsonElement element, string propertyName)
        => TryGetProperty(element, propertyName, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value)
            ? value
            : null;

    private static string Sanitize(string text, int maximumLength)
    {
        var builder = new StringBuilder(Math.Min(text.Length, maximumLength));
        foreach (var character in text)
        {
            if (!char.IsControl(character))
                builder.Append(character);
            if (builder.Length >= maximumLength)
                break;
        }
        return builder.ToString().Trim();
    }
}
