using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Registriert die Repository-Statistik-Endpunkte: die HTML-Statistikseite
/// je numerischer Repository-Id sowie den manuellen Refresh (POST mit Antiforgery
/// und Post/Redirect/Get). Beide Routen erfordern die bestehende Seitenzugriffs-Richtlinie;
/// anonyme Aufrufe werden wie bei den übrigen Seiten auf Login/Setup weitergeleitet.</summary>
public static class RepositoryStatisticsEndpoints
{
    /// <summary>Mappt die Repository-Statistik-Endpunkte.</summary>
    /// <param name="app">Der Endpoint-Route-Builder.</param>
    /// <returns>Der Builder für die Verkettung.</returns>
    public static IEndpointRouteBuilder MapRepositoryStatisticsEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/repositories/{id:long}/statistics", GetStatistics)
            .RequireAuthorization(StatusRoles.PageAccessPolicy);
        app.MapPost("/repositories/{id:long}/statistics/refresh", PostRefresh)
            .RequireAuthorization(StatusRoles.PageAccessPolicy)
            .RequireAntiforgery();

        return app;
    }

    private static async Task<IResult> GetStatistics(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IAntiforgery antiforgery,
        RepositoryStatisticsViewModelFactory viewModelFactory,
        RepositoryStatisticsPageComposer composer,
        RepositoryStatisticsSyncRequestService requestService,
        RepositoryCatalogService catalogService,
        ILogger<RepositoryCatalogService> catalogLogger,
        CancellationToken cancellationToken)
    {
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);

        var messageKey = httpContext.Request.Query["m"].ToString();
        var model = await viewModelFactory.BuildAsync(id, NullIfEmpty(messageKey), cancellationToken).ConfigureAwait(false);
        if (model is null)
        {
            // Gezielte Katalogauffrischung ausschließlich vor der 404-Entscheidung:
            // Konfiguration samt ID-Auflösung sowie die kleinen indizierten
            // Installations-/SCM-Bestände. Bereits bekannte Repositories zahlen auf
            // jedem Meta-Refresh weder synchrone GitHub-Auflösung noch Katalog-N+1.
            try
            {
                await catalogService.EnsureConfiguredAndSystemSourcesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Die Katalogpflege ist kumulativ und best-effort. GitHub-Störungen,
                // Rate-Limits oder andere Auffrischungsfehler dürfen die kontrollierte
                // Seitenantwort niemals in einen 500er verwandeln.
                catalogLogger.LogWarning(ex, "Repository-Katalog-Auffrischung vor der Statistikseite fehlgeschlagen; der vorhandene Katalogstand wird verwendet.");
            }

            model = await viewModelFactory.BuildAsync(id, NullIfEmpty(messageKey), cancellationToken).ConfigureAwait(false);
            if (model is null)
            {
                return Results.Content(
                    composer.RenderNotFound(id, user),
                    PageShell.HtmlContentType,
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        // On-Demand-Auslösung: ein veralteter oder fehlender Stand wird beim Seitenaufruf
        // fachlich angefordert; die Anfrage selbst ist günstig und respektiert Backoff/Frische.
        var alreadyActive = model.ScanActive;
        if (!alreadyActive)
        {
            await requestService.RequestAsync(id, force: false, "page-view", cancellationToken).ConfigureAwait(false);
            // Nach dem Einreihen den aktualisierten Zustand für die erste Fortschrittsanzeige lesen.
            model = await viewModelFactory.BuildAsync(id, NullIfEmpty(messageKey), cancellationToken).ConfigureAwait(false)
                ?? model;
        }

        return Results.Content(composer.Render(model, user), PageShell.HtmlContentType);
    }

    private static async Task<IResult> PostRefresh(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IAntiforgery antiforgery,
        RepositoryStatisticsSyncRequestService requestService,
        RepositoryStatisticsPageComposer composer,
        CancellationToken cancellationToken)
    {
        var result = await requestService.RequestAsync(id, force: true, "manual", cancellationToken).ConfigureAwait(false);
        if (result.Outcome == RepositoryStatisticsSyncRequestOutcome.UnknownRepository)
        {
            // Kontrollierte Rückmeldung bei unbekannter Id statt kommentarlosem Redirect.
            var user = await EndpointSecurityExtensions
                .BuildUserContextAsync(httpContext, userManager, antiforgery)
                .ConfigureAwait(false);
            return Results.Content(
                composer.RenderNotFound(id, user),
                PageShell.HtmlContentType,
                statusCode: StatusCodes.Status404NotFound);
        }

        var messageKey = result.Outcome switch
        {
            RepositoryStatisticsSyncRequestOutcome.Enqueued => StatusMessages.StatisticsRefreshQueued,
            RepositoryStatisticsSyncRequestOutcome.AlreadyActive => StatusMessages.StatisticsRefreshAlreadyActive,
            RepositoryStatisticsSyncRequestOutcome.RetryPending => StatusMessages.StatisticsRefreshNotBefore,
            _ => null,
        };

        // PRG: der Redirect verhindert versehentliches erneutes Absenden des Formulars.
        var location = $"{PageShell.BasePath}/repositories/{id}/statistics";
        if (messageKey is not null)
        {
            location += "?m=" + messageKey;
        }

        return Results.Redirect(location);
    }

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;
}
