using Softwareschmiede.StatusServer.GitHub;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Öffentliche GitHub-Webhook-Endpunkte. Diese Endpunkte hängen bewusst
/// nicht an der menschlichen Cookie-Anmeldung; Authentizität entsteht ausschließlich
/// durch die HMAC-Signatur des jeweils zugeordneten GitHub-App-Webhook-Secrets.</summary>
internal static class GitHubWebhookEndpoints
{
    private const long MaxPayloadBytes = 32L * 1024 * 1024;
    private const string DeliveryHeader = "X-GitHub-Delivery";
    private const string EventHeader = "X-GitHub-Event";
    private const string SignatureHeader = "X-Hub-Signature-256";

    /// <summary>Registriert den öffentlichen Webhook-Endpunkt.</summary>
    /// <param name="app">Die Endpoint-Route-Builder-Instanz.</param>
    public static void MapGitHubWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/github-apps/{connectionId:guid}/webhook", HandleAsync)
            .AllowAnonymous();
    }

    private static async Task<IResult> HandleAsync(
        Guid connectionId,
        HttpRequest request,
        GitHubAppConnectionService connectionService,
        IGitHubWebhookIngestionService ingestionService,
        GitHubInstallationWebhookProcessor installationProcessor,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(GitHubWebhookEndpoints));
        var connection = await connectionService.GetAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return Results.NotFound();

        if (!connection.HasWebhookSecret)
        {
            logger.LogError(
                "GitHub-Webhook verworfen: Anbindung {ConnectionId} hat kein lesbares Webhook Secret.",
                connectionId);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!TryGetSingleHeader(request, DeliveryHeader, out var deliveryId)
            || !TryGetSingleHeader(request, EventHeader, out var eventType)
            || deliveryId.Trim().Length is 0 or > GitHubWebhookIngestionService.MaxDeliveryIdLength
            || eventType.Trim().Length is 0 or > GitHubWebhookIngestionService.MaxEventTypeLength)
        {
            return Results.BadRequest(new GitHubWebhookErrorResponse("missing_or_invalid_github_headers"));
        }

        byte[] rawPayload;
        try
        {
            rawPayload = await ReadBodyWithLimitAsync(request.Body, MaxPayloadBytes, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PayloadTooLargeException)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var webhookSecret = await connectionService.GetWebhookSecretAsync(connectionId, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(webhookSecret))
        {
            logger.LogError(
                "GitHub-Webhook verworfen: Webhook Secret der Anbindung {ConnectionId} konnte nicht gelesen werden.",
                connectionId);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!GitHubWebhookSignatureValidator.IsValid(
                webhookSecret,
                rawPayload,
                GetSingleHeaderValueOrNull(request, SignatureHeader)))
        {
            logger.LogInformation(
                "GitHub-Webhook verworfen: ungültige Signatur für Anbindung {ConnectionId}, Delivery {DeliveryId}, Event {EventType}, {PayloadBytes} Bytes.",
                connectionId,
                deliveryId,
                eventType,
                rawPayload.Length);

            // Fehlerzustand ohne Log-Lektüre sichtbar machen: Die Ablehnung wird je
            // Anbindung gezählt und in der Server-Administration angezeigt — aber nur,
            // wenn die Delivery-Kennung dem GitHub-Format (GUID) entspricht. Der Endpunkt
            // ist internetexponiert; beliebiger Scanner-Traffic mit präparierten Headern
            // darf den Dauerfehler-Alarm nicht auslösen, ohne dass je eine echte
            // GitHub-Zustellung verloren ging. GitHub wiederholt 4xx-Zustellungen nicht —
            // der Verlust einer echten Zustellung ist endgültig, darum zählt der Eingang
            // als erkennbarer Dauerfehler. Best-effort: Ein Zählfehler darf den
            // unveränderten Eingangspfad (Antwort 401) niemals beeinflussen.
            if (Guid.TryParse(deliveryId, out _))
            {
                try
                {
                    await connectionService.RecordWebhookRejectionAsync(connectionId, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception countingException) when (countingException is not OperationCanceledException)
                {
                    logger.LogWarning(
                        countingException,
                        "Die Ablehnungszählung für Anbindung {ConnectionId} konnte nicht fortgeschrieben werden.",
                        connectionId);
                }
            }

            return Results.Unauthorized();
        }

        try
        {
            var result = await ingestionService.StoreAsync(
                    connectionId,
                    deliveryId,
                    eventType,
                    rawPayload,
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.IsDuplicate)
            {
                logger.LogInformation(
                    "GitHub-Webhook-Duplikat quittiert: Anbindung {ConnectionId}, Delivery {DeliveryId}, Event {EventType}.",
                    connectionId,
                    deliveryId,
                    eventType);
            }
            else
            {
                logger.LogInformation(
                    "GitHub-Webhook angenommen: Anbindung {ConnectionId}, Delivery {DeliveryId}, Event {EventType}, {PayloadBytes} Bytes, Beleg {DeliveryRowId}.",
                    connectionId,
                    deliveryId,
                    eventType,
                    rawPayload.Length,
                    result.DeliveryRowId);

                // Reaktiver Primärweg der Installationserkennung: best-effort — die
                // durable Entgegennahme ist bereits erfolgt, ein Verarbeitungsfehler
                // darf die Zustellquittierung nicht beeinflussen (der periodische
                // API-Abgleich zieht jeden verpassten Zustand nach).
                if (GitHubInstallationWebhookProcessor.HandlesEventType(eventType))
                {
                    try
                    {
                        var processing = await installationProcessor.ProcessAsync(
                                connectionId, eventType, rawPayload, cancellationToken)
                            .ConfigureAwait(false);
                        logger.LogInformation(
                            "Installations-Webhook verarbeitet: Anbindung {ConnectionId}, Delivery {DeliveryId}, Event {EventType}, Ausgang {Outcome} — {Detail}.",
                            connectionId,
                            deliveryId,
                            eventType,
                            processing.Outcome,
                            processing.Detail);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception processingException)
                    {
                        logger.LogError(
                            processingException,
                            "Installations-Webhook der Anbindung {ConnectionId}, Delivery {DeliveryId} konnte nicht verarbeitet werden — der periodische Abgleich korrigiert den Bestand.",
                            connectionId,
                            deliveryId);
                    }
                }
            }

            return Results.Json(
                new GitHubWebhookAcceptedResponse(result.IsDuplicate ? "duplicate" : "accepted"),
                statusCode: StatusCodes.Status202Accepted);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "GitHub-Webhook konnte nicht dauerhaft gespeichert werden: Anbindung {ConnectionId}, Delivery {DeliveryId}, Event {EventType}.",
                connectionId,
                deliveryId,
                eventType);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    private static bool TryGetSingleHeader(HttpRequest request, string name, out string value)
    {
        value = string.Empty;
        if (!request.Headers.TryGetValue(name, out var values) || values.Count != 1)
            return false;

        value = values[0] ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static string? GetSingleHeaderValueOrNull(HttpRequest request, string name)
        => TryGetSingleHeader(request, name, out var value) ? value : null;

    private static async Task<byte[]> ReadBodyWithLimitAsync(
        Stream body,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > maximumBytes)
                throw new PayloadTooLargeException();
            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private sealed class PayloadTooLargeException : Exception;

    private sealed record GitHubWebhookAcceptedResponse(string Status);

    private sealed record GitHubWebhookErrorResponse(string Error);
}
