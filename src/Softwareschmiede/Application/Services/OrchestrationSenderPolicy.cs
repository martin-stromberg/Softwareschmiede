using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnis der verbindlichen Absenderprüfung eines normalisierten Orchestrierungsereignisses.</summary>
/// <param name="Allowed"><see langword="true"/>, wenn der Absender berechtigt ist.</param>
/// <param name="Reason">Maschinenlesbarer, geheimnisfreier Grund der Entscheidung.</param>
public sealed record OrchestrationSenderVerdict(bool Allowed, string Reason)
{
    /// <summary>Zugelassen mit der erfüllten Regel.</summary>
    public static OrchestrationSenderVerdict Allow(string rule) => new(true, rule);

    /// <summary>Abgelehnt mit geheimnisfreiem Grund.</summary>
    public static OrchestrationSenderVerdict Reject(string reason) => new(false, reason);
}

/// <summary>Verifizierbarer Kontext der eigenen GitHub-App für die Absenderprüfung.</summary>
/// <param name="OwnAppBotLogin">Der verifizierte Bot-Login der eigenen GitHub-App
/// (<c>&lt;app-slug&gt;[bot]</c>) aus den Installations-/App-Metadaten der internen Aktivierung;
/// <see langword="null"/>, wenn keine verifizierbaren Metadaten vorliegen — die
/// Eigene-App-Regel ist dann schlicht nicht erfüllbar (fail-closed).</param>
public sealed record OrchestrationSenderVerificationContext(string? OwnAppBotLogin)
{
    /// <summary>Kontext ohne verifizierbare eigene App-Metadaten.</summary>
    public static readonly OrchestrationSenderVerificationContext Empty = new((string?)null);
}

/// <summary>Verbindliche Absenderprüfung der Orchestrierung (Entscheidung aus
/// <c>inventory/github-event-mapping.md</c>). Zugelassen sind ausschließlich
/// (1) Owner-Gleichheit über <c>sender.node_id == repository.owner.node_id</c>,
/// (2) die eigene GitHub-App als verifizierter <c>&lt;app-slug&gt;[bot]</c> mit
/// <c>sender.type == "Bot"</c> sowie (3) versionierte, dokumentierte Automatisierungskonten
/// der Allowlist mit <c>sender.type == "Bot"</c>. Organisationsmitglieder ohne Owner-Gleichheit
/// sind nicht zugelassen; frei wählbare Logins oder Anzeigenamen reichen niemals.
/// Die Bewertung erfolgt für jedes Ereignis neu anhand der verifizierbaren technischen
/// Identitäten — Umbenennungen oder Übertragungen führen damit automatisch zur Neubewertung
/// statt zur impliziten Vertrauensübernahme.</summary>
public static class OrchestrationSenderPolicy
{
    /// <summary>Versionierte, dokumentierte Allowlist der GitHub-Automatisierungskonten.
    /// Version 1 — Änderungen werden in <c>docs/help/orchestrierung.md</c> dokumentiert.</summary>
    public static readonly IReadOnlyList<string> AutomationBotAllowlist =
    [
        "github-actions[bot]",
        "app/github-actions",
        "dependabot[bot]",
        "github-advanced-security[bot]",
    ];

    /// <summary>Bewertet den Absender eines normalisierten Ereignisses gegen das verbindliche Regelwerk.</summary>
    /// <param name="normalized">Das serverseitig normalisierte Ereignis.</param>
    /// <param name="context">Der verifizierbare Kontext der eigenen GitHub-App.</param>
    /// <returns>Die Entscheidung samt maschinenlesbarem, geheimnisfreiem Grund.</returns>
    public static OrchestrationSenderVerdict Evaluate(ScmNormalizedEvent normalized, OrchestrationSenderVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(normalized);
        ArgumentNullException.ThrowIfNull(context);

        var sender = normalized.Sender;
        if (sender is null)
        {
            return OrchestrationSenderVerdict.Reject("sender-missing: Das Ereignis enthält keine Sender-Identität.");
        }

        // Regel 1: Owner-Gleichheit über verifizierbare Node-IDs — niemals über frei wählbare Logins.
        if (!string.IsNullOrWhiteSpace(sender.NodeId)
            && !string.IsNullOrWhiteSpace(normalized.Repository.Owner.NodeId)
            && string.Equals(sender.NodeId, normalized.Repository.Owner.NodeId, StringComparison.Ordinal))
        {
            return OrchestrationSenderVerdict.Allow("owner-match: sender.node_id entspricht repository.owner.node_id.");
        }

        // Die Automatisierungsregeln verlangen ausnahmslos den verifizierbaren Typ "Bot".
        if (!string.Equals(sender.Type, "Bot", StringComparison.Ordinal))
        {
            return OrchestrationSenderVerdict.Reject(
                "sender-not-authorized: Der Absender ist weder owner-gleich noch ein verifizierbares Automatisierungskonto (sender.type ist nicht \"Bot\").");
        }

        // Regel 2: Die eigene GitHub-App als verifizierter <app-slug>[bot].
        if (!string.IsNullOrWhiteSpace(context.OwnAppBotLogin)
            && !string.IsNullOrWhiteSpace(sender.Login)
            && string.Equals(sender.Login, context.OwnAppBotLogin, StringComparison.Ordinal))
        {
            return OrchestrationSenderVerdict.Allow("own-app: Absender ist die eigene GitHub-App (verifizierter Bot-Login).");
        }

        // Regel 3: Versionierte Allowlist der GitHub-Automatisierungskonten.
        if (!string.IsNullOrWhiteSpace(sender.Login)
            && AutomationBotAllowlist.Any(login => string.Equals(login, sender.Login, StringComparison.Ordinal)))
        {
            return OrchestrationSenderVerdict.Allow("automation-allowlist: Absender ist ein zugelassenes GitHub-Automatisierungskonto.");
        }

        return OrchestrationSenderVerdict.Reject(
            "sender-not-authorized: Der Absender ist weder owner-gleich noch die eigene App noch ein allowlistet Automatisierungskonto.");
    }
}
