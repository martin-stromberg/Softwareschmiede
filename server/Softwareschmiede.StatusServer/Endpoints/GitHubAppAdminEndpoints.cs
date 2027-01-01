using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Maschinelle Admin-API zur Verwaltung der GitHub-App-Anbindungen.
/// Die Authentifizierung nutzt dasselbe Relay-Token-Verfahren wie der SignalR-Relay;
/// die API gibt niemals Private Keys oder Webhook Secrets zurück.</summary>
internal static class GitHubAppAdminEndpoints
{
    private const string BaseRoute = "/api/admin/github-apps";

    /// <summary>Registriert die Admin-API-Endpunkte.</summary>
    /// <param name="app">Die Endpoint-Route-Builder-Instanz.</param>
    public static void MapGitHubAppAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(BaseRoute);
        group.AddEndpointFilter(async (context, next) =>
        {
            var token = ExtractToken(context.HttpContext);
            var validator = context.HttpContext.RequestServices.GetRequiredService<RelayTokenValidator>();
            if (!await validator.IsValidAsync(token, context.HttpContext.RequestAborted).ConfigureAwait(false))
            {
                context.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
                return Results.Unauthorized();
            }

            return await next(context).ConfigureAwait(false);
        });

        group.MapGet("/", async (
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.ListAsync(cancellationToken).ConfigureAwait(false)));

        group.MapGet("/status", async (
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetStatusAsync(cancellationToken).ConfigureAwait(false)));

        group.MapGet("/migration", async (
            GitHubAppMigrationDiagnosticsService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false)));

        group.MapGet("/{id:guid}", async (
            Guid id,
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
        {
            var connection = await service.GetAsync(id, cancellationToken).ConfigureAwait(false);
            return connection is null ? Results.NotFound() : Results.Ok(connection);
        });

        group.MapGet("/{id:guid}/status", async (
            Guid id,
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
        {
            var connection = await service.GetAsync(id, cancellationToken).ConfigureAwait(false);
            return connection is null
                ? Results.NotFound()
                : Results.Ok(new GitHubAppConnectionStatusResponse(
                    connection.Id,
                    connection.HasPrivateKey,
                    connection.HasWebhookSecret,
                    connection.IsComplete));
        });

        group.MapPost("/", async (
            GitHubAppConnectionRequest request,
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var created = await service.CreateAsync(request.ToInput(), cancellationToken).ConfigureAwait(false);
                return Results.Created($"{BaseRoute}/{created.Id}", created);
            }
            catch (ArgumentException ex)
            {
                return ValidationProblem(ex);
            }
        });

        group.MapPut("/{id:guid}", async (
            Guid id,
            GitHubAppConnectionRequest request,
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var updated = await service.UpdateAsync(id, request.ToInput(), cancellationToken).ConfigureAwait(false);
                return updated is null ? Results.NotFound() : Results.Ok(updated);
            }
            catch (ArgumentException ex)
            {
                return ValidationProblem(ex);
            }
        });

        group.MapDelete("/{id:guid}", async (
            Guid id,
            GitHubAppConnectionService service,
            CancellationToken cancellationToken) =>
            await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)
                ? Results.NoContent()
                : Results.NotFound());
    }

    private static string? ExtractToken(HttpContext context)
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return authorization["Bearer ".Length..].Trim();

        // Anders als beim SignalR-Relay ist für diese normale JSON-HTTP-API kein
        // Query-Token nötig. Er wird bewusst nicht akzeptiert, damit hochwertige
        // Token nicht in URLs, Proxy-Logs oder Browser-Verläufen landen.
        return null;
    }

    private static IResult ValidationProblem(ArgumentException ex)
        => Results.Problem(
            title: "Die GitHub-App-Anbindung ist ungültig.",
            detail: ex.Message,
            statusCode: StatusCodes.Status400BadRequest);

    private sealed record GitHubAppConnectionRequest(
        string Name,
        long AppId,
        string PrivateKey,
        string WebhookSecret)
    {
        public GitHubAppConnectionInput ToInput()
            => new(Name, AppId, PrivateKey, WebhookSecret);
    }

    private sealed record GitHubAppConnectionStatusResponse(
        Guid Id,
        bool HasPrivateKey,
        bool HasWebhookSecret,
        bool IsComplete);
}
