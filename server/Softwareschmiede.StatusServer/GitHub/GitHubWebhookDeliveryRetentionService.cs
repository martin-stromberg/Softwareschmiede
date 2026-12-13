using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Erzwingt die verbindliche 30-Tage-Retention serverseitiger
/// GitHub-Webhook-Rohpayloads. Nur der Payload-Bytespeicher wird physikalisch geleert;
/// der inhaltsfreie Eingangsbeleg mit Delivery-Id, Metadaten und Integritäts-Hash bleibt
/// als Deduplizierungs-/Nachverarbeitungsschutz erhalten. Transportseitige Arbeitsaufträge
/// besitzen eine eigene, getrennte Retention und bleiben unberührt.</summary>
public sealed class GitHubWebhookDeliveryRetentionService
{
    /// <summary>Verbindliche v1-Default-Retention serverseitiger Webhook-Rohpayloads.</summary>
    public static readonly TimeSpan RawPayloadRetention = TimeSpan.FromDays(30);

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Retention-Dienst.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubWebhookDeliveryRetentionService(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Leert die Rohpayloads aller Webhook-Eingangsbelege, deren Empfangszeitpunkt die
    /// 30-Tage-Frist überschritten hat. Der Schwellwert ist exklusiv: Ein Beleg exakt am Stichtag
    /// bleibt vollständig erhalten. Bereits geleerte Belege werden nicht erneut gezählt.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Anzahl der in diesem Lauf von ihrer Rohpayload befreiten Belege.</returns>
    public async Task<int> CleanupRetainedAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = _timeProvider.GetUtcNow().Subtract(RawPayloadRetention);
        return await _db.GitHubWebhookDeliveries
            .Where(x => x.ReceivedUtc < cutoff && x.RawPayload.Length > 0)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RawPayload, Array.Empty<byte>()), cancellationToken)
            .ConfigureAwait(false);
    }
}
