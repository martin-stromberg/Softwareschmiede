using System.Text.Json;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>HTTP-Pull-Endpunkte der versionierten SCM-Arbeitsauftrags-Abholschnittstelle.</summary>
internal static class ScmWorkOrderEndpoints
{
    private const string BaseRoute = "/api/scm/work-orders/v1";
    private const int DefaultPageSize = 10;
    private const int MaximumPageSize = 50;
    private const int MaximumInstanceIdLength = 200;
    private const int MaximumLeaseDurationSeconds = 24 * 60 * 60;

    /// <summary>Registriert die SCM-Arbeitsauftrags-Endpunkte in der HTTP-Pipeline.</summary>
    /// <param name="app">Die Webanwendung.</param>
    internal static void MapScmWorkOrderEndpoints(this WebApplication app)
    {
        var group = app.MapGroup(BaseRoute);

        group.MapGet("/pending", async (
            HttpContext httpContext,
            RelayTokenValidator tokenValidator,
            ScmWorkOrderStore store,
            int? maxCount,
            int? eventContractVersion,
            CancellationToken cancellationToken) =>
        {
            if (!await IsAuthorizedAsync(httpContext, tokenValidator, cancellationToken).ConfigureAwait(false))
                return Results.Unauthorized();

            var effectiveMaxCount = Math.Clamp(maxCount ?? DefaultPageSize, 1, MaximumPageSize);
            var orders = await store.ListAvailableForEventContractAsync(
                    effectiveMaxCount,
                    includeExtendedEventContract: eventContractVersion >= ScmNormalizedEventContractVersion.Current,
                    cancellationToken)
                .ConfigureAwait(false);
            return Results.Json(new ScmWorkOrderPendingResponse(
                ScmWorkOrderPullProtocolVersion.Current,
                orders.Select(ToDto).ToArray()));
        });

        group.MapPost("/{orderId:guid}/claims", async (
            Guid orderId,
            HttpContext httpContext,
            ScmWorkOrderClaimRequest? request,
            RelayTokenValidator tokenValidator,
            ScmWorkOrderStore store,
            CancellationToken cancellationToken) =>
        {
            if (!await IsAuthorizedAsync(httpContext, tokenValidator, cancellationToken).ConfigureAwait(false))
                return Results.Unauthorized();
            if (!TryValidateInstanceRequest(request?.InstanceId, request?.LeaseDurationSeconds, out var error))
                return Results.BadRequest(new { error });

            if (await store.GetByIdAsync(orderId, cancellationToken).ConfigureAwait(false) is null)
                return Results.NotFound(new ScmWorkOrderClaimResponse(false, null, null, "not-found"));

            var leaseDuration = TimeSpan.FromSeconds(request!.LeaseDurationSeconds);
            var claimed = await store.TryReserveAsync(orderId, request.InstanceId.Trim(), leaseDuration, cancellationToken)
                .ConfigureAwait(false);
            if (!claimed)
            {
                return Results.Json(
                    new ScmWorkOrderClaimResponse(false, null, null, "already-claimed-or-not-due"),
                    statusCode: StatusCodes.Status409Conflict);
            }

            var order = await store.GetByIdAsync(orderId, cancellationToken).ConfigureAwait(false);
            if (order is null)
                return Results.NotFound(new ScmWorkOrderClaimResponse(false, null, null, "not-found"));

            var dto = ToDto(order);
            return Results.Json(new ScmWorkOrderClaimResponse(true, dto, dto.LeaseUntilUtc, null));
        });

        group.MapPost("/{orderId:guid}/claims/release", async (
            Guid orderId,
            HttpContext httpContext,
            ScmWorkOrderReleaseRequest? request,
            RelayTokenValidator tokenValidator,
            ScmWorkOrderStore store,
            CancellationToken cancellationToken) =>
        {
            if (!await IsAuthorizedAsync(httpContext, tokenValidator, cancellationToken).ConfigureAwait(false))
                return Results.Unauthorized();
            if (!TryValidateInstanceId(request?.InstanceId, out var error))
                return Results.BadRequest(new { error });

            var released = await store.ReleaseAsync(orderId, request!.InstanceId.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (!released)
            {
                return Results.Json(
                    new ScmWorkOrderReleaseResponse(false, "not-held-by-instance"),
                    statusCode: StatusCodes.Status409Conflict);
            }

            return Results.Json(new ScmWorkOrderReleaseResponse(true, null));
        });

        group.MapPost("/{orderId:guid}/completion", async (
            Guid orderId,
            HttpContext httpContext,
            ScmWorkOrderCompletionRequest? request,
            RelayTokenValidator tokenValidator,
            ScmWorkOrderStore store,
            CancellationToken cancellationToken) =>
        {
            if (!await IsAuthorizedAsync(httpContext, tokenValidator, cancellationToken).ConfigureAwait(false))
                return Results.Unauthorized();
            if (!TryValidateCompletionRequest(request, out var error))
                return Results.BadRequest(new { error });

            var accepted = request!.Status switch
            {
                ScmWorkOrderCompletionKind.Completed => await store.MarkCompletedAsync(
                    orderId, request.InstanceId.Trim(), cancellationToken).ConfigureAwait(false),
                ScmWorkOrderCompletionKind.Failed => await store.RecordFailureAsync(
                    orderId, request.InstanceId.Trim(), request.Error!.Trim(), cancellationToken).ConfigureAwait(false),
                _ => false,
            };
            if (!accepted)
            {
                return Results.Json(
                    new ScmWorkOrderCompletionResponse(false, null, "not-running-or-not-held-by-instance"),
                    statusCode: StatusCodes.Status409Conflict);
            }

            var order = await store.GetByIdAsync(orderId, cancellationToken).ConfigureAwait(false);
            return Results.Json(new ScmWorkOrderCompletionResponse(true, order?.Status.ToString(), null));
        });
    }

    private static async Task<bool> IsAuthorizedAsync(
        HttpContext httpContext,
        RelayTokenValidator tokenValidator,
        CancellationToken cancellationToken)
        => await tokenValidator.IsValidAsync(ExtractToken(httpContext.Request), cancellationToken).ConfigureAwait(false);

    private static string? ExtractToken(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return authorization[7..].Trim();

        var queryToken = request.Query["access_token"].ToString();
        return string.IsNullOrWhiteSpace(queryToken) ? null : queryToken;
    }

    private static bool TryValidateInstanceRequest(string? instanceId, int? leaseDurationSeconds, out string error)
    {
        if (!TryValidateInstanceId(instanceId, out error))
            return false;
        if (leaseDurationSeconds is null or < 1 or > MaximumLeaseDurationSeconds)
        {
            error = $"leaseDurationSeconds muss zwischen 1 und {MaximumLeaseDurationSeconds} liegen.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateInstanceId(string? instanceId, out string error)
    {
        if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Trim().Length > MaximumInstanceIdLength)
        {
            error = $"instanceId ist erforderlich und darf höchstens {MaximumInstanceIdLength} Zeichen enthalten.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateCompletionRequest(ScmWorkOrderCompletionRequest? request, out string error)
    {
        if (request is null)
        {
            error = "Der Anfragekörper ist erforderlich.";
            return false;
        }
        if (!TryValidateInstanceId(request.InstanceId, out error))
            return false;
        if (!Enum.IsDefined(request.Status))
        {
            error = "status muss Completed oder Failed sein.";
            return false;
        }
        if (request.Status == ScmWorkOrderCompletionKind.Failed && string.IsNullOrWhiteSpace(request.Error))
        {
            error = "error ist bei Failed erforderlich.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static ScmWorkOrderDto ToDto(ScmWorkOrder order)
    {
        var observation = JsonSerializer.Deserialize<ScmEventObservation>(order.EventJson, ScmWorkOrderStore.JsonOptions)
            ?? throw new InvalidOperationException($"Der Auftrag {order.Id} enthält kein deserialisierbares SCM-Ereignis.");
        return new ScmWorkOrderDto(
            order.Id,
            order.ScmType,
            order.ProviderInstallationKey,
            order.EventType,
            order.ReferenceKind,
            order.ReferenceNumber,
            order.ReferenceNodeId,
            order.ReferenceUrl,
            order.EventTimestampUtc,
            order.AttemptCount,
            order.CreatedUtc,
            order.LeaseUntilUtc,
            observation);
    }
}
