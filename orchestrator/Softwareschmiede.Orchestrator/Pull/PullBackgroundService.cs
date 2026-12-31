using System.Net;
using System.Net.Http;
using Softwareschmiede.Orchestrator.Ingestion;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Orchestrator.Pull;

/// <summary>
/// Pull-Hintergrunddienst der Schicht (a): ruft den V2-Work-Order-Strom kontinuierlich ab,
/// nimmt jede Order in der Reihenfolge claim → durable speichern → completion an (diese
/// Reihenfolge ist die Absturzsicherheit: wer zwischen Claim und Completion stirbt, bekommt
/// die Order nach Lease-Ablauf erneut geliefert, und die Dedupe erkennt sie).
///
/// Fehlerklassifizierung von Tag eins: netzwerk / authentifizierung / server / fachlich /
/// unbekannt — die Klasse steuert Backoff und Meldungstext, kein generisches „Fehler".
/// </summary>
public sealed class PullBackgroundService(
    ILogger<PullBackgroundService> logger,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    OperationsDiary diary,
    ComponentHealthRegistry components,
    IngestionStore store) : BackgroundService
{
    /// <summary>Die klassifizierten Fehlerkategorien der Abrufkette.</summary>
    public enum FailureClass
    {
        Netzwerk,
        Authentifizierung,
        Server,
        Fachlich,
        Unbekannt,
    }

    private static readonly TimeSpan MinBackoff = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("pull");

        var baseUrl = configuration["ScmPull:BaseUrl"];
        var tokenFilePath = configuration["ScmPull:TokenFilePath"]
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Softwareschmiede.Orchestrator", "secrets", "v2-relay-token.txt");
        var pageSize = configuration.GetValue("ScmPull:PageSize", 50);
        var idleInterval = TimeSpan.FromSeconds(configuration.GetValue("ScmPull:IdleIntervalSeconds", 30));
        var instanceId = $"orchestrator-{Environment.MachineName}-{Environment.ProcessId}";

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(tokenFilePath))
        {
            WriteDiary("error", "pull", "config-fehlt", new { baseUrl = baseUrl is null, tokenFile = tokenFilePath is null });
            logger.LogError("ScmPull:BaseUrl oder ScmPull:TokenFilePath fehlt — Pull-Dienst nicht gestartet.");
            return;
        }

        // Das Token wird zu Beginn jedes Zyklus gelesen statt einmalig beim Dienststart:
        // Eine serverseitige Token-Rotation muss ohne Orchestrierer-Neustart greifen koennen,
        // und die Gatter-Probe der Fehlerklasse authentifizierung wirkt nur bei Laufzeitlektuere.
        string relayToken;
        try
        {
            relayToken = (await File.ReadAllTextAsync(tokenFilePath, stoppingToken).ConfigureAwait(false)).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteDiary("error", "pull", "token-unlesbar", new { datei = tokenFilePath, fehler = ex.Message });
            logger.LogError(ex, "Relay-Token-Datei {Pfad} nicht lesbar — Pull-Dienst nicht gestartet.", tokenFilePath);
            return;
        }

        var apiBase = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/scm/work-orders/v1/");
        var client = new ScmWorkOrderPullClient(httpClientFactory.CreateClient("scm-pull"));
        var backoff = MinBackoff;

        WriteDiary("info", "pull", "start", new { ziel = apiBase.ToString(), instanz = instanceId });

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                try
                {
                    relayToken = (await File.ReadAllTextAsync(tokenFilePath, stoppingToken).ConfigureAwait(false)).Trim();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    WriteDiary("error", "pull", "token-unlesbar", new { datei = tokenFilePath, fehler = ex.Message });
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
                    continue;
                }
                var response = await client.GetPendingAsync(
                    apiBase, relayToken, pageSize, ScmWorkOrderConsumerKind.SmartOrchestrationV2, stoppingToken).ConfigureAwait(false);

                backoff = MinBackoff; // Erfolg: Backoff zurücksetzen
                components.MarkHealthy("pull");

                foreach (var order in response.Orders)
                {
                    await ProcessOrderAsync(client, apiBase, relayToken, order, instanceId, stoppingToken).ConfigureAwait(false);
                }

                var wait = response.Orders.Count >= pageSize ? TimeSpan.Zero : idleInterval;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var failureClass = Classify(ex);
                WriteDiary("error", "pull", "abruf-fehler", new
                {
                    klasse = failureClass.ToString().ToLowerInvariant(),
                    fehler = ex.Message,
                    backoffSekunden = backoff.TotalSeconds,
                });
                logger.LogWarning(ex, "Pull-Fehler ({Klasse}), naechster Versuch in {Backoff}.", failureClass, backoff);
                await Task.Delay(backoff, stoppingToken).ConfigureAwait(false);
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
            }
        }

        WriteDiary("info", "pull", "stop", new { });
    }

    private async Task ProcessOrderAsync(
        ScmWorkOrderPullClient client,
        Uri apiBase,
        string relayToken,
        ScmWorkOrderDto order,
        string instanceId,
        CancellationToken cancellationToken)
    {
        // 1. Claim (Lease) — verlieren des Claims ist kein Fehler, sondern Mehrinstanz-Normalität.
        var claim = await client.ClaimAsync(
            apiBase, relayToken, order.OrderId, instanceId, 300,
            ScmWorkOrderConsumerKind.SmartOrchestrationV2, cancellationToken).ConfigureAwait(false);
        if (!claim.Claimed)
        {
            WriteDiary("info", "pull", "claim-verloren", new { orderId = order.OrderId, grund = claim.Reason });
            return;
        }

        // 2. Durable annehmen — erst nach erfolgreichem Speichern darf quittiert werden.
        var result = store.Store(order);
        if (result.SequenceGapExpected is not null)
        {
            WriteDiary("error", "pull", "sequenz-luecke", new
            {
                orderId = order.OrderId,
                erwartet = result.SequenceGapExpected,
                erhalten = result.SequenceGapReceived,
            });
        }

        WriteDiary("info", "pull", result.IsDuplicate ? "angenommen-duplikat" : "angenommen", new
        {
            orderId = order.OrderId,
            eventType = order.EventType,
            sequenz = order.ServerSequence,
            referenz = order.ReferenceUrl,
        });

        // 3. Completion quittieren.
        await client.CompleteAsync(
            apiBase, relayToken, order.OrderId, instanceId,
            ScmWorkOrderCompletionKind.Completed, error: null,
            ScmWorkOrderConsumerKind.SmartOrchestrationV2, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Klassifiziert einen Fehlschlag der Abrufkette in die handlungsleitende Kategorie.</summary>
    public static FailureClass Classify(Exception exception) => exception switch
    {
        HttpRequestException or TaskCanceledException or TimeoutException => FailureClass.Netzwerk,
        ScmWorkOrderPullApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => FailureClass.Authentifizierung,
        ScmWorkOrderPullApiException { StatusCode: >= HttpStatusCode.InternalServerError } => FailureClass.Server,
        ScmWorkOrderPullApiException { StatusCode: HttpStatusCode.BadRequest } => FailureClass.Fachlich,
        ScmWorkOrderPullApiException => FailureClass.Unbekannt,
        _ => FailureClass.Unbekannt,
    };

    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
            components.MarkHealthy("diary");
        else
            components.MarkFailed("diary", error);
    }
}
