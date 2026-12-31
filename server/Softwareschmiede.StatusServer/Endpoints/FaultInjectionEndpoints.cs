using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Verwaltete Fehlerinjektion für Gatter-Proben der Fehlerklasse 'server'.
/// Ein eigenständiger, ausschließlich mit dem Admin-Maschinentoken erreichbarer Schalter,
/// der die SCM-Arbeitsauftrags-Abholung für ein begrenztes Zeitfenster mit echten
/// HTTP-503-Antworten beantwortet. Die Injektion ist bewusst:
/// - nur über den Maschinen-Endpunkt schaltbar (niemals durch Consumer-Zugriff),
/// - zeitlich selbstbegrenzend (die Heilung ist eingebaut, kein Rückkehrpfad-Risiko),
/// - im Server-Log und in der Antwort als Injektion kenntlich.</summary>
internal static class FaultInjectionEndpoints
{
    /// <summary>Zustand der laufenden 503-Injektion; null = keine Injektion aktiv.</summary>
    private static DateTimeOffset? scm503AktivBisUtc;

    /// <summary>Maximale Dauer einer Injektion — Schutz gegen versehentlich endlose Ausfälle.</summary>
    private static readonly TimeSpan MaxDauer = TimeSpan.FromHours(2);

    /// <summary>Ob die SCM-Arbeitsauftrags-Endpunkte gerade mit 503 antworten sollen.</summary>
    internal static bool Scm503IstAktiv =>
        scm503AktivBisUtc is { } bis && bis > DateTimeOffset.UtcNow;

    /// <summary>Registriert den Injektions-Schalter in der HTTP-Pipeline.</summary>
    internal static void MapFaultInjectionEndpoints(this WebApplication app)
    {
        // POST /api/admin/fault-injection/scm-503?durationMinutes=20  (aktivieren)
        // DELETE /api/admin/fault-injection/scm-503                   (sofort heilen)
        var group = app.MapGroup("/api/admin/fault-injection");

        group.MapPost("/scm-503", (
            HttpContext httpContext,
            McpAdminAccessValidator validator,
            int? durationMinutes,
            ILoggerFactory loggerFactory) =>
        {
            var token = ExtractBearer(httpContext);
            if (!validator.IsValid(token))
                return Results.Unauthorized();

            var minuten = Math.Clamp(durationMinutes ?? 20, 1, (int)MaxDauer.TotalMinutes);
            scm503AktivBisUtc = DateTimeOffset.UtcNow.AddMinutes(minuten);
            var logger = loggerFactory.CreateLogger("Softwareschmiede.StatusServer.FaultInjection");
            logger.LogWarning(
                "FEHLERINJEKTION aktiviert: scm-503 für {Minuten} min bis {Bis} (token {Fingerprint})",
                minuten, scm503AktivBisUtc, token is null ? "?" : McpAdminAccessValidator.Fingerprint(token));
            return Results.Json(new { aktiv = true, bisUtc = scm503AktivBisUtc });
        });

        group.MapDelete("/scm-503", (
            HttpContext httpContext,
            McpAdminAccessValidator validator,
            ILoggerFactory loggerFactory) =>
        {
            var token = ExtractBearer(httpContext);
            if (!validator.IsValid(token))
                return Results.Unauthorized();

            var warAktiv = Scm503IstAktiv;
            scm503AktivBisUtc = null;
            var logger = loggerFactory.CreateLogger("Softwareschmiede.StatusServer.FaultInjection");
            logger.LogWarning("FEHLERINJEKTION beendet: scm-503 (war aktiv: {WarAktiv})", warAktiv);
            return Results.Json(new { aktiv = false, warAktiv });
        });

        group.MapGet("/scm-503", (
            HttpContext httpContext,
            McpAdminAccessValidator validator) =>
        {
            var token = ExtractBearer(httpContext);
            if (!validator.IsValid(token))
                return Results.Unauthorized();
            return Results.Json(new { aktiv = Scm503IstAktiv, bisUtc = scm503AktivBisUtc });
        });
    }

    private static string? ExtractBearer(HttpContext httpContext)
    {
        var header = httpContext.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return header["Bearer ".Length..].Trim();
        return null;
    }
}
