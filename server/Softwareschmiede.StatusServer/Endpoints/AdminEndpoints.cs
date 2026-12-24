using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using msTools.Updater;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Registriert die Admin-Verwaltungs-Endpunkte (Policy <c>AdminOnly</c>):
/// Benutzerverwaltung, Relay-Tokens und Server-Einstellungen.
/// Alle POST-Handler folgen dem Post/Redirect/Get-Muster: Bei Erfolg wird auf die
/// jeweilige GET-Seite umgeleitet und die Meldung als fester <c>?msg=</c>-Schlüssel
/// übergeben (ein Browser-Refresh sendet dann kein Formular erneut). „Nicht
/// gefunden"-Fehlschläge — das Zielobjekt der Mutation existiert ohnehin nicht
/// mehr — werden ebenfalls per Redirect als <c>?err=</c>-Schlüssel transportiert;
/// übrige fachliche Fehlschläge rendern die Seite direkt mit der Fehlermeldung,
/// damit der Fehler im Kontext erscheint (bewusster Tradeoff: F5 auf einer
/// Fehlerseite sendet die Anfrage erneut, erzeugt aber kein Duplikat).
/// Beide Query-Parameter werden über <see cref="StatusMessages"/> auf feste
/// deutsche Texte aufgelöst — ein präparierter Link kann keinen Freitext als
/// Statusmeldung rendern.
/// Ausnahme/Sonderfall Token-Anlage: Der Klartext wird über den einmaligen
/// <see cref="RelayTokenPlaintextStore"/> an <c>GET /admin/tokens?created=…</c>
/// übergeben — so entsteht auch hier bei einem Refresh kein zweites Token.</summary>
public static class AdminEndpoints
{
    /// <summary>Mappt die Admin-Endpunkte.</summary>
    /// <param name="app">Der Endpoint-Route-Builder.</param>
    /// <returns>Der Builder für die Verkettung.</returns>
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/admin/users", GetUsers).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/users", PostUser).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/users/{id}/role", PostUserRole).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/users/{id}/deactivate", PostUserDeactivate).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/users/{id}/activate", PostUserActivate).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapGet("/admin/users/{id}/delete", GetUserDeleteConfirm).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/users/{id}/delete", PostUserDelete).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/users/{id}/unlock", PostUserUnlock).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();

        app.MapGet("/admin/tokens", GetTokens).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/tokens", PostToken).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapGet("/admin/tokens/{id:long}/revoke", GetTokenRevokeConfirm).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/tokens/{id:long}/revoke", PostTokenRevoke).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapGet("/admin/tokens/{id:long}/consumer-kind", GetTokenConsumerKindConfirm).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/tokens/{id:long}/consumer-kind", PostTokenConsumerKind).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapGet("/admin/events/errors", GetEventErrorStates).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/events/errors/{id:guid}/requeue", PostEventErrorRequeue).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapGet("/admin/events/errors/{id:guid}/dismiss", GetEventErrorDismissConfirm).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/events/errors/{id:guid}/dismiss", PostEventErrorDismiss).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();

        app.MapGet("/admin/settings", GetSettings).RequireAuthorization(StatusRoles.AdminOnlyPolicy);
        app.MapPost("/admin/settings/session-duration", PostSessionDuration).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/settings/update", PostUpdateSettings).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/settings/update/check", PostUpdateCheck).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/settings/update/install", PostUpdateInstall).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();
        app.MapPost("/admin/settings/update/lock-reset", PostUpdateLockReset).RequireAuthorization(StatusRoles.AdminOnlyPolicy).RequireAntiforgery();

        return app;
    }

    private static async Task<IResult> GetUsers(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery,
        string? msg,
        string? err)
    {
        var (message, isError) = StatusMessages.Resolve(msg, err);
        return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, message, isError).ConfigureAwait(false);
    }

    private static async Task<IResult> PostUser(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var userName = form["username"].ToString().Trim();
        var password = form["password"].ToString();
        var role = form["role"].ToString();

        if (userName.Length == 0)
            return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, "Der Benutzername darf nicht leer sein.", isError: true).ConfigureAwait(false);
        if (password.Length < PasswordPolicy.MinLength)
            return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, $"Das Passwort muss mindestens {PasswordPolicy.MinLength} Zeichen lang sein.", isError: true).ConfigureAwait(false);
        if (!StatusRoles.All.Contains(role))
            return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, "Unbekannte Berechtigungsstufe.", isError: true).ConfigureAwait(false);

        var result = await userAdmin.CreateUserAsync(userName, password, role, httpContext.RequestAborted).ConfigureAwait(false);
        return result.Succeeded
            ? RedirectWithMessage("/admin/users", StatusMessages.UserCreated)
            : await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, result.Error, isError: true).ConfigureAwait(false);
    }

    private static async Task<IResult> PostUserRole(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var role = form["role"].ToString();
        if (!StatusRoles.All.Contains(role))
            return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, "Unbekannte Berechtigungsstufe.", isError: true).ConfigureAwait(false);

        var result = await userAdmin.SetRoleAsync(id, role, httpContext.RequestAborted).ConfigureAwait(false);
        if (result.Succeeded)
            return RedirectWithMessage("/admin/users", StatusMessages.RoleChanged);
        return result.IsNotFound
            ? RedirectWithError("/admin/users", StatusMessages.UserNotFound)
            : await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery, result.Error, isError: true).ConfigureAwait(false);
    }

    private static async Task<IResult> PostUserDeactivate(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
        => await RunUserActionAsync(httpContext, userManager, userAdmin, antiforgery,
            userAdmin.SetDeactivatedAsync(id, deactivated: true, httpContext.RequestAborted),
            StatusMessages.UserDeactivated).ConfigureAwait(false);

    private static async Task<IResult> PostUserActivate(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
        => await RunUserActionAsync(httpContext, userManager, userAdmin, antiforgery,
            userAdmin.SetDeactivatedAsync(id, deactivated: false, httpContext.RequestAborted),
            StatusMessages.UserActivated).ConfigureAwait(false);

    private static async Task<IResult> GetUserDeleteConfirm(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
    {
        // Das Listenitem liefert Rolle, Kontostatus und IsLastActiveAdmin für die
        // Profilkarte der Bestätigungsseite (inkl. Deaktivieren-Alternative).
        var users = await userAdmin.ListUsersAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var target = users.FirstOrDefault(u => u.Id == id);
        if (target is null)
        {
            return await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery,
                "Der Benutzer wurde nicht gefunden.", isError: true).ConfigureAwait(false);
        }

        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderUserDeleteConfirm(user, target),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> PostUserDelete(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
        => await RunUserActionAsync(httpContext, userManager, userAdmin, antiforgery,
            userAdmin.DeleteUserAsync(id, httpContext.RequestAborted),
            StatusMessages.UserDeleted).ConfigureAwait(false);

    private static async Task<IResult> PostUserUnlock(
        string id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery)
        => await RunUserActionAsync(httpContext, userManager, userAdmin, antiforgery,
            userAdmin.ResetLockoutAsync(id, httpContext.RequestAborted),
            StatusMessages.LockoutReset).ConfigureAwait(false);

    private static async Task<IResult> GetTokens(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        RelayTokenPlaintextStore plaintextStore,
        IAntiforgery antiforgery,
        string? msg,
        string? err,
        Guid? created)
    {
        // Einmal-Anzeige: Der Klartext eines frisch angelegten Tokens liegt nur im
        // Single-Use-Store — Take() liefert ihn genau einmal; ein Refresh des
        // ?created=-Links zeigt danach einen Hinweis statt des Klartexts.
        string? plaintext = null;
        var (message, isError) = StatusMessages.Resolve(msg, err);
        if (created is { } key)
        {
            plaintext = plaintextStore.Take(key);
            if (plaintext is null && message is null)
            {
                message = "Der Klartext des Tokens wurde bereits angezeigt oder ist nicht mehr abrufbar " +
                    "— das Token selbst ist angelegt und in der Liste sichtbar.";
            }
        }

        return await RenderTokensAsync(httpContext, userManager, tokenService, antiforgery,
            message, isError, createdToken: plaintext).ConfigureAwait(false);
    }

    private static async Task<IResult> PostToken(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        RelayTokenPlaintextStore plaintextStore,
        ScmBackfillRequestSignal backfillSignal,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var label = form["label"].ToString().Trim();
        // Kein stiller Classic-Rückfall mehr (#586): Die Consumer-Art muss ausdrücklich
        // und gültig gewählt werden — fehlende wie ungültige Angaben sind
        // Validierungsfehler mit Kontext-Rendering, niemals eine implizite Annahme.
        var consumerKindValue = form["consumerKind"].ToString();
        ScmWorkOrderConsumerKind consumerKind = default;
        var consumerKindIsValid = !string.IsNullOrWhiteSpace(consumerKindValue)
            && Enum.TryParse(consumerKindValue, ignoreCase: true, out consumerKind)
            && Enum.IsDefined(consumerKind);
        if (!consumerKindIsValid)
        {
            return await RenderTokensAsync(httpContext, userManager, tokenService, antiforgery,
                string.IsNullOrWhiteSpace(consumerKindValue)
                    ? "Bitte wählen Sie die Consumer-Art ausdrücklich aus — es gibt keinen stillen Standard."
                    : "Die Consumer-Art ist unbekannt.",
                isError: true,
                formLabel: label,
                formConsumerKind: null).ConfigureAwait(false);
        }

        if (label.Length is 0 or > RelayTokenService.MaxLabelLength)
        {
            return await RenderTokensAsync(httpContext, userManager, tokenService, antiforgery,
                $"Das Label muss zwischen 1 und {RelayTokenService.MaxLabelLength} Zeichen lang sein.",
                isError: true,
                formLabel: label,
                formConsumerKind: consumerKind).ConfigureAwait(false);
        }

        var created = await tokenService.CreateAsync(label, consumerKind, httpContext.RequestAborted).ConfigureAwait(false);
        backfillSignal.Request();
        var key = plaintextStore.Store(created.Plaintext);
        return Results.Redirect($"{PageShell.BasePath}/admin/tokens?created={key}");
    }

    private static async Task<IResult> GetTokenConsumerKindConfirm(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery)
        => await RenderTokenConsumerKindConfirmAsync(id, httpContext, userManager, tokenService, antiforgery)
            .ConfigureAwait(false);

    private static async Task<IResult> PostTokenConsumerKind(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        ScmBackfillRequestSignal backfillSignal,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        if (form["confirmChange"].Count == 0)
        {
            return await RenderTokenConsumerKindConfirmAsync(id, httpContext, userManager, tokenService,
                antiforgery,
                "Bitte bestätigen Sie die Umhängung — markieren Sie dazu das Bestätigungsfeld.",
                isError: true).ConfigureAwait(false);
        }

        var consumerKindValue = form["consumerKind"].ToString();
        ScmWorkOrderConsumerKind consumerKind = default;
        var consumerKindIsValid = !string.IsNullOrWhiteSpace(consumerKindValue)
            && Enum.TryParse(consumerKindValue, ignoreCase: true, out consumerKind)
            && Enum.IsDefined(consumerKind);
        if (!consumerKindIsValid)
        {
            return await RenderTokenConsumerKindConfirmAsync(id, httpContext, userManager, tokenService,
                antiforgery,
                "Bitte wählen Sie die neue Consumer-Art ausdrücklich aus — es gibt keinen stillen Standard.",
                isError: true).ConfigureAwait(false);
        }

        // No-Op ehrlich melden: Ist die gewählte Art bereits die aktive, wird nicht
        // geändert — die Erfolgsmeldung darf dann keine Änderung behaupten.
        var current = await tokenService.FindAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        if (current is not null && current.RevokedUtc is null && current.ConsumerKind == consumerKind)
            return RedirectWithMessage("/admin/tokens", StatusMessages.TokenConsumerKindUnchanged);

        var changed = await tokenService.ChangeConsumerKindAsync(id, consumerKind, httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (!changed)
            return RedirectWithError("/admin/tokens", StatusMessages.TokenNotFound);

        // Die Umhängung kann die erste aktive Generation der Zielart beginnen —
        // die Nachrüstung des Horizonts wird sofort angestoßen statt zum nächsten Intervall.
        backfillSignal.Request();
        return RedirectWithMessage("/admin/tokens", StatusMessages.TokenConsumerKindChanged);
    }

    /// <summary>Lädt das Token und rendert die Bestätigungsseite der Consumer-Art-Änderung;
    /// nicht gefundene oder bereits widerrufene Tokens landen als Fehlermeldung auf der Token-Liste.</summary>
    private static async Task<IResult> RenderTokenConsumerKindConfirmAsync(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false)
    {
        var token = await tokenService.FindAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        if (token is null || token.RevokedUtc is not null)
        {
            return await RenderTokensAsync(httpContext, userManager, tokenService, antiforgery,
                token is null ? "Das Token wurde nicht gefunden." : "Das Token ist bereits widerrufen.",
                isError: true).ConfigureAwait(false);
        }

        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderTokenConsumerKindConfirm(user, token, message, isError),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> GetEventErrorStates(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ScmWorkOrderStore workOrders,
        GitHubAppConnectionService connectionService,
        IAntiforgery antiforgery,
        string? msg,
        string? err)
    {
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        var totalFailed = await workOrders.CountTerminalFailedAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var failedOrders = await workOrders.ListTerminalFailedAsync(200, httpContext.RequestAborted).ConfigureAwait(false);
        var rejectionStates = await connectionService.ListWebhookRejectionStatesAsync(httpContext.RequestAborted)
            .ConfigureAwait(false);
        var (message, isError) = StatusMessages.Resolve(msg, err);
        return Results.Content(
            AdminPagesComposer.RenderEventErrorStates(user, failedOrders, totalFailed, rejectionStates, message, isError),
            PageShell.HtmlContentType);
    }

    /// <summary>Gibt einen endgültig fehlgeschlagenen Auftrag nach Ursachenbehebung
    /// erneut zur Verarbeitung frei (nicht destruktiv, daher Inline-POST ohne
    /// Bestätigungsseite). Die Administrator-Handlung wird audit-protokolliert.</summary>
    private static async Task<IResult> PostEventErrorRequeue(
        Guid id,
        HttpContext httpContext,
        ScmWorkOrderStore workOrders,
        ILoggerFactory loggerFactory)
    {
        var requeued = await workOrders.RequeueFailedAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        var logger = loggerFactory.CreateLogger(typeof(AdminEndpoints));
        if (requeued)
        {
            logger.LogInformation(
                "Audit: Administrator {AdminUser} hat den endgültig fehlgeschlagenen Arbeitsauftrag {WorkOrderId} erneut zur Verarbeitung freigegeben.",
                httpContext.User.Identity?.Name ?? "unbekannt",
                id);
            return RedirectWithMessage("/admin/events/errors", StatusMessages.WorkOrderRequeued);
        }

        logger.LogInformation(
            "Audit: Administrator {AdminUser} versuchte die erneute Freigabe des Arbeitsauftrags {WorkOrderId} — nicht gefunden oder nicht endgültig fehlgeschlagen.",
            httpContext.User.Identity?.Name ?? "unbekannt",
            id);
        return RedirectWithError("/admin/events/errors", StatusMessages.WorkOrderNotFailed);
    }

    /// <summary>Bestätigungsseite der Quittierung (Löschung) eines endgültig
    /// fehlgeschlagenen Auftrags — destruktive Handlung nach dem etablierten
    /// GET → Bestätigungs-POST-Muster.</summary>
    private static async Task<IResult> GetEventErrorDismissConfirm(
        Guid id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ScmWorkOrderStore workOrders,
        IAntiforgery antiforgery)
        => await RenderEventErrorDismissConfirmAsync(id, httpContext, userManager, workOrders, antiforgery)
            .ConfigureAwait(false);

    private static async Task<IResult> PostEventErrorDismiss(
        Guid id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ScmWorkOrderStore workOrders,
        IAntiforgery antiforgery,
        ILoggerFactory loggerFactory)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        if (form["confirmDismiss"].Count == 0)
        {
            return await RenderEventErrorDismissConfirmAsync(id, httpContext, userManager, workOrders,
                antiforgery,
                "Bitte bestätigen Sie die Quittierung — markieren Sie dazu das Bestätigungsfeld.",
                isError: true).ConfigureAwait(false);
        }

        var logger = loggerFactory.CreateLogger(typeof(AdminEndpoints));
        var dismissed = await workOrders.DismissFailedAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        if (dismissed)
        {
            logger.LogInformation(
                "Audit: Administrator {AdminUser} hat den endgültig fehlgeschlagenen Arbeitsauftrag {WorkOrderId} quittiert (gelöscht).",
                httpContext.User.Identity?.Name ?? "unbekannt",
                id);
            return RedirectWithMessage("/admin/events/errors", StatusMessages.WorkOrderDismissed);
        }

        logger.LogInformation(
            "Audit: Administrator {AdminUser} versuchte die Quittierung des Arbeitsauftrags {WorkOrderId} — nicht gefunden oder nicht endgültig fehlgeschlagen.",
            httpContext.User.Identity?.Name ?? "unbekannt",
            id);
        return RedirectWithError("/admin/events/errors", StatusMessages.WorkOrderNotFailed);
    }

    /// <summary>Lädt den Auftrag und rendert die Quittierungs-Bestätigungsseite;
    /// nicht (mehr) endgültig fehlgeschlagene Aufträge landen als Fehlermeldung
    /// auf der Fehlersicht.</summary>
    private static async Task<IResult> RenderEventErrorDismissConfirmAsync(
        Guid id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ScmWorkOrderStore workOrders,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false)
    {
        var order = await workOrders.GetByIdAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        if (order is null || order.Status != ScmWorkOrderStatus.Failed)
        {
            return RedirectWithError("/admin/events/errors", StatusMessages.WorkOrderNotFailed);
        }

        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderWorkOrderDismissConfirm(user, order, message, isError),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> GetTokenRevokeConfirm(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery)
        => await RenderTokenRevokeConfirmAsync(id, httpContext, userManager, tokenService, antiforgery)
            .ConfigureAwait(false);

    private static async Task<IResult> PostTokenRevoke(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery)
    {
        // Pflichtbestätigung wie bei confirmDowntime: Fehlt die Checkbox, wird die
        // Bestätigungsseite direkt mit der Fehlermeldung erneut gerendert (kein
        // Redirect — die Meldung soll im Kontext der Aktion stehen).
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        if (form["confirmRevoke"].Count == 0)
        {
            return await RenderTokenRevokeConfirmAsync(id, httpContext, userManager, tokenService,
                antiforgery,
                "Bitte bestätigen Sie den Widerruf — markieren Sie dazu das Bestätigungsfeld.",
                isError: true).ConfigureAwait(false);
        }

        var revoked = await tokenService.RevokeAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        return revoked
            ? RedirectWithMessage("/admin/tokens", StatusMessages.TokenRevoked)
            : RedirectWithError("/admin/tokens", StatusMessages.TokenNotFound);
    }

    /// <summary>Lädt das Token und rendert die Widerruf-Bestätigungsseite;
    /// nicht gefundene oder bereits widerrufene Tokens landen als Fehlermeldung
    /// auf der Token-Liste (anonymisiert bleibt dabei nichts — die Id war ohnehin
    /// bekannt).</summary>
    private static async Task<IResult> RenderTokenRevokeConfirmAsync(
        long id,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false)
    {
        var token = await tokenService.FindAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
        if (token is null || token.RevokedUtc is not null)
        {
            return await RenderTokensAsync(httpContext, userManager, tokenService, antiforgery,
                token is null ? "Das Token wurde nicht gefunden." : "Das Token ist bereits widerrufen.",
                isError: true).ConfigureAwait(false);
        }

        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderTokenRevokeConfirm(user, token, message, isError),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> GetSettings(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAntiforgery antiforgery,
        string? msg,
        string? err)
    {
        var (message, isError) = StatusMessages.Resolve(msg, err);
        return await RenderSettingsAsync(httpContext, userManager, settings, updateService, antiforgery,
            message, isError).ConfigureAwait(false);
    }

    private static async Task<IResult> PostSessionDuration(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        if (!int.TryParse(form["minutes"], out var minutes)
            || minutes is < ServerSettingsService.MinSessionDurationMinutes
                or > ServerSettingsService.MaxSessionDurationMinutes)
        {
            return await RenderSettingsAsync(httpContext, userManager, settings, updateService, antiforgery,
                $"Die Sitzungsdauer muss eine ganze Zahl zwischen {ServerSettingsService.MinSessionDurationMinutes} " +
                $"und {ServerSettingsService.MaxSessionDurationMinutes} Minuten sein.", isError: true).ConfigureAwait(false);
        }

        await settings.SetSessionDurationAsync(minutes, httpContext.RequestAborted).ConfigureAwait(false);
        return RedirectWithMessage("/admin/settings", StatusMessages.SettingsSaved);
    }

    private static async Task<IResult> PostUpdateSettings(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);

        var channel = StatusServerUpdateSettingsCodec.TryParseChannel(form["channel"].ToString());
        if (channel is null)
        {
            return await RenderUpdateSettingsErrorAsync(httpContext, userManager, settings, updateService,
                antiforgery, "Unbekannter Release-Kanal.").ConfigureAwait(false);
        }

        var mode = StatusServerUpdateSettingsCodec.TryParseMode(form["mode"].ToString());
        if (mode is null)
        {
            return await RenderUpdateSettingsErrorAsync(httpContext, userManager, settings, updateService,
                antiforgery, "Unbekannter Automatisierungsmodus.").ConfigureAwait(false);
        }

        TimeOnly? installTime = null;
        var installTimeValue = form["installTime"].ToString();
        if (mode == StatusServerAutomationMode.CheckAndInstall)
        {
            if (!StatusServerUpdateSettingsCodec.TryParseInstallTime(installTimeValue, out var parsedTime))
            {
                return await RenderUpdateSettingsErrorAsync(httpContext, userManager, settings, updateService,
                    antiforgery, "Die Installationsuhrzeit muss im Format HH:mm angegeben werden.").ConfigureAwait(false);
            }

            installTime = parsedTime;
        }
        else if (StatusServerUpdateSettingsCodec.TryParseInstallTime(installTimeValue, out var parsedTime))
        {
            installTime = parsedTime;
        }

        var updateSettings = new StatusServerUpdateSettings(channel.Value, mode.Value, installTime);
        await settings.SetUpdateSettingsAsync(updateSettings, httpContext.RequestAborted).ConfigureAwait(false);
        await updateService.ApplySettingsAsync(updateSettings).ConfigureAwait(false);
        return RedirectWithMessage("/admin/settings", StatusMessages.UpdateSettingsSaved);
    }

    private static async Task<IResult> PostUpdateCheck(
        HttpContext httpContext,
        StatusServerUpdateService updateService)
    {
        var result = await updateService.CheckAndDownloadAsync(httpContext.RequestAborted).ConfigureAwait(false);
        return result.Outcome == AutoUpdateOutcome.Failed
            ? RedirectWithError("/admin/settings", StatusMessages.UpdateCheckFailed)
            : RedirectWithMessage("/admin/settings", StatusMessages.UpdateCheckDone);
    }

    private static async Task<IResult> PostUpdateInstall(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAutoUpdatePackageStore packageStore,
        IAntiforgery antiforgery)
    {
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
        if (form["confirmDowntime"].Count == 0)
        {
            return await RenderUpdateSettingsErrorAsync(httpContext, userManager, settings, updateService,
                antiforgery,
                "Bitte bestätigen Sie die Downtime — der Server wird während der Installation neu gestartet.")
                .ConfigureAwait(false);
        }

        var result = await updateService.StartInstallAsync(confirmDowntime: true, httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (result.Outcome == AutoUpdateOutcome.Failed)
            return RedirectWithError("/admin/settings", StatusMessages.UpdateInstallFailed);
        if (result.Code != AutoUpdateResultCode.InstallationStarted)
        {
            // Kein Installationsanlauf (kein bereites Paket, übersprungen oder
            // abgebrochen) — der Server läuft weiter, also greift das
            // Post/Redirect/Get-Muster statt der statischen Neustart-Seite.
            return RedirectWithMessage("/admin/settings", StatusMessages.UpdateInstallNotStarted);
        }

        // Kein Redirect: Das Installationsskript stoppt den Prozess — ein
        // Redirect-Ziel könnte danach nicht mehr ausgeliefert werden.
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderUpdateInstallStarted(user, packageStore.LogPath),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> PostUpdateLockReset(
        HttpContext httpContext,
        StatusServerUpdateService updateService)
    {
        var reset = await updateService.ResetLockAsync(httpContext.RequestAborted).ConfigureAwait(false);
        return reset
            ? RedirectWithMessage("/admin/settings", StatusMessages.UpdateLockReset)
            : RedirectWithError("/admin/settings", StatusMessages.UpdateLockResetFailed);
    }

    private static async Task<IResult> RenderUpdateSettingsErrorAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAntiforgery antiforgery,
        string errorMessage)
        => await RenderSettingsAsync(httpContext, userManager, settings, updateService, antiforgery,
            errorMessage, isError: true).ConfigureAwait(false);

    /// <summary>Baut die Post/Redirect/Get-Umleitung auf eine GET-Seite mit der
    /// Statusmeldung als festem <c>msg</c>-Schlüssel (die Zielseite löst ihn über
    /// <see cref="StatusMessages"/> auf und rendert den Text HTML-escaped).</summary>
    private static IResult RedirectWithMessage(string path, string messageKey)
        => Results.Redirect($"{PageShell.BasePath}{path}?msg={messageKey}");

    /// <summary>Baut die Post/Redirect/Get-Umleitung auf eine GET-Seite mit der
    /// Fehlermeldung als festem <c>err</c>-Schlüssel.</summary>
    private static IResult RedirectWithError(string path, string errorKey)
        => Results.Redirect($"{PageShell.BasePath}{path}?err={errorKey}");

    private static async Task<IResult> RunUserActionAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery,
        Task<UserAdminResult> action,
        string successKey)
    {
        var result = await action.ConfigureAwait(false);
        if (result.Succeeded)
            return RedirectWithMessage("/admin/users", successKey);
        return result.IsNotFound
            ? RedirectWithError("/admin/users", StatusMessages.UserNotFound)
            : await RenderUsersAsync(httpContext, userManager, userAdmin, antiforgery,
                result.Error, isError: true).ConfigureAwait(false);
    }

    private static async Task<IResult> RenderUsersAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        UserAdminService userAdmin,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false)
    {
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        var users = await userAdmin.ListUsersAsync(httpContext.RequestAborted).ConfigureAwait(false);
        return Results.Content(AdminPagesComposer.RenderUserList(user, users, message, isError), PageShell.HtmlContentType);
    }

    private static async Task<IResult> RenderTokensAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        RelayTokenService tokenService,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false,
        string? createdToken = null,
        string? formLabel = null,
        ScmWorkOrderConsumerKind? formConsumerKind = null)
    {
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        var tokens = await tokenService.ListAsync(httpContext.RequestAborted).ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderTokenList(user, tokens, message, isError, createdToken, formLabel, formConsumerKind),
            PageShell.HtmlContentType);
    }

    private static async Task<IResult> RenderSettingsAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ServerSettingsService settings,
        StatusServerUpdateService updateService,
        IAntiforgery antiforgery,
        string? message = null,
        bool isError = false)
    {
        var user = await EndpointSecurityExtensions
            .BuildUserContextAsync(httpContext, userManager, antiforgery)
            .ConfigureAwait(false);
        var minutes = await settings.GetSessionDurationAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var updateSettings = await settings.GetUpdateSettingsAsync(httpContext.RequestAborted).ConfigureAwait(false);
        var updateStatus = await updateService.GetStatusAsync(httpContext.RequestAborted).ConfigureAwait(false);
        return Results.Content(
            AdminPagesComposer.RenderSettings(user, minutes, updateSettings, updateStatus, message, isError),
            PageShell.HtmlContentType);
    }
}
