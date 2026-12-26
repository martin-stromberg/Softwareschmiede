using System.Text;
using msTools.Updater;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Pages;

/// <summary>Rendert die Admin-Verwaltungsseiten (Benutzer, Relay-Tokens, Einstellungen,
/// Update-Installation) im Design „Precision Operations" (JS-frei, HTML-encodiert,
/// ausschließlich Token-CSS aus <see cref="PageShell"/>).</summary>
public static class AdminPagesComposer
{
    /// <summary>Rendert die Benutzerverwaltung: Kennzahlen-Zeile, Tabelle aller
    /// Benutzer inkl. Rollen-Badge, Status-Pillen und Aktions-Controls sowie das
    /// Anlege-Formular mit Rollen-Optionskarten.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="users">Die Benutzerliste.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderUserList(
        PageUserContext user,
        IReadOnlyList<UserAdminListItem> users,
        string? message = null,
        bool isError = false)
    {
        var sb = new StringBuilder(9_000);
        PageShell.BeginPage(sb, "Benutzerverwaltung – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Benutzerverwaltung", "Administration");
        sb.Append("<p class=\"page-sub\">Verwaltung der Benutzerkonten, ")
            .Append("Berechtigungsstufen und des Kontostatus.</p>");
        PageShell.AppendMessage(sb, message, isError);

        var deactivated = users.Count(u => u.IsDeactivated);
        var locked = users.Count(u => !u.IsDeactivated && u.IsLockedOut);
        var active = users.Count - deactivated - locked;
        sb.Append("<div class=\"counts\">");
        AppendCountChip(sb, users.Count, "registriert");
        AppendCountChip(sb, active, "aktiv");
        AppendCountChip(sb, locked, "gesperrt");
        AppendCountChip(sb, deactivated, "deaktiviert");
        sb.Append("</div>");

        sb.Append("<section><div class=\"card-head\"><h2>Benutzer</h2><span class=\"chip type\">")
            .Append(users.Count).Append(users.Count == 1 ? " Konto" : " Konten").Append("</span></div>");
        sb.Append("<table><tr><th>Benutzername</th><th>Stufe</th><th>Status</th><th>Aktionen</th></tr>");
        foreach (var item in users)
            RenderUserRow(sb, user, item);
        sb.Append("</table>");
        if (users.Any(u => u.IsLastActiveAdmin))
        {
            sb.Append("<p class=\"note\"><strong>Hinweis:</strong> Der letzte aktive Administrator ")
                .Append("kann nicht deaktiviert, herabgestuft oder gelöscht werden.</p>");
        }

        sb.Append("</section>");

        sb.Append("<section><h2>Benutzer anlegen</h2>");
        sb.Append("<p class=\"muted\">Legt ein neues Konto mit rollenbasierter Zugriffsstufe an.</p>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Benutzername<input type=\"text\" name=\"username\" required autocomplete=\"off\" pattern=\"")
            .Append(UserNamePolicy.AllowedCharactersPattern).Append("\" title=\"")
            .Append(PageShell.E(UserNamePolicy.FieldHint)).Append("\"></label>");
        sb.Append("<p class=\"muted\">").Append(PageShell.E(UserNamePolicy.FieldHint)).Append("</p>");
        sb.Append("<label>Passwort (mindestens ").Append(PasswordPolicy.MinLength)
            .Append(" Zeichen)<input type=\"password\" name=\"password\" required minlength=\"")
            .Append(PasswordPolicy.MinLength).Append("\" autocomplete=\"new-password\"></label>");
        sb.Append("<label>Berechtigungsstufe</label>");
        sb.Append("<div class=\"opt-grid\">");
        AppendRoleOption(sb, StatusRoles.Ueberwacher, "Überwacher",
            "Nur Lesezugriff auf Status und Metriken.", isDefault: true);
        AppendRoleOption(sb, StatusRoles.Administration, "Administration",
            "Vollzugriff — Benutzer- und Tokenverwaltung.", isDefault: false);
        sb.Append("</div>");
        sb.Append("<button type=\"submit\">Benutzer anlegen</button>");
        sb.Append("</form></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Relay-Token-Verwaltung: Kennzahlen-Zeile, einmalige
    /// Klartext-Anzeige nach dem Anlegen, Token-Tabelle bzw. geführter
    /// Leer-Zustand und das Anlege-Formular.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="tokens">Die Token-Liste.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <param name="createdToken">Der Klartext eines gerade erzeugten Tokens (einmalige Anzeige).</param>
    /// <param name="formLabel">Der bei einer Validierungsfehler-Anzeige im Formular vorbelegte Label-Wert.</param>
    /// <param name="formConsumerKind">Die bei einer Validierungsfehler-Anzeige im Formular vorbelegte Consumer-Art.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderTokenList(
        PageUserContext user,
        IReadOnlyList<RelayToken> tokens,
        string? message = null,
        bool isError = false,
        string? createdToken = null,
        string? formLabel = null,
        ScmWorkOrderConsumerKind? formConsumerKind = null)
    {
        var sb = new StringBuilder(9_000);
        PageShell.BeginPage(sb, "Relay-Tokens – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Relay-Tokens", "Administration");
        sb.Append("<p class=\"page-sub\">Verwaltung der Zugriffstokens für App-Instanzen ")
            .Append("zur Übermittlung von Statusberichten an den <code>/relay</code>-Endpunkt.</p>");
        PageShell.AppendMessage(sb, message, isError);

        var revoked = tokens.Count(t => t.RevokedUtc is not null);
        sb.Append("<div class=\"counts\">");
        AppendCountChip(sb, tokens.Count, "registriert");
        AppendCountChip(sb, tokens.Count - revoked, "gültig");
        AppendCountChip(sb, revoked, "widerrufen");
        sb.Append("</div>");

        if (createdToken is not null)
        {
            sb.Append("<section><div class=\"token-once\"><strong>Neues Relay-Token erstellt.</strong> ")
                .Append("Der Klartext wird nur jetzt einmalig angezeigt — kopiere ihn und hinterlege ihn ")
                .Append("in den App-Einstellungen (Remote-Übersicht).<code>")
                .Append(PageShell.E(createdToken)).Append("</code>")
                .Append("<span class=\"muted\">Der Klartext wird nicht in der Datenbank hinterlegt — ")
                .Append("bei Verlust muss das Token widerrufen und neu erstellt werden.</span></div></section>");
        }

        if (tokens.Count == 0)
        {
            // Geführter Leer-Zustand: Erklärkarte neben dem Anlege-Formular.
            sb.Append("<div class=\"duo\"><section>");
            sb.Append("<h2>Noch keine Tokens vorhanden</h2>");
            sb.Append("<p class=\"muted\">Relay-Tokens autorisieren App-Instanzen, Statusberichte ")
                .Append("an den <code>/relay</code>-Endpunkt zu senden — ohne gültiges Token werden ")
                .Append("eingehende Meldungen mit <strong>HTTP 401</strong> abgelehnt.</p>");
            sb.Append("<ul class=\"tips\">")
                .Append("<li>Jede Instanz erhält ein eigenes Token — so lassen sich einzelne ")
                .Append("Systeme gezielt sperren.</li>")
                .Append("<li>Der Klartext wird nur einmal direkt nach dem Anlegen angezeigt; ")
                .Append("gespeichert wird nur der Hash.</li>")
                .Append("<li>Widerrufene Tokens bleiben in der Liste sichtbar, verlieren ")
                .Append("aber sofort ihre Gültigkeit.</li>")
                .Append("</ul>");
            sb.Append("</section><section>");
            AppendTokenCreateForm(sb, user, formLabel, formConsumerKind);
            sb.Append("</section></div>");
        }
        else
        {
            sb.Append("<section><div class=\"card-head\"><h2>Tokens</h2><span class=\"chip type\">")
                .Append(tokens.Count).Append(tokens.Count == 1 ? " Token" : " Tokens").Append("</span></div>");
            sb.Append("<table><tr><th>Bezeichnung</th><th>Consumer</th><th>Erstellt (UTC)</th><th>Status</th><th>Aktionen</th></tr>");
            foreach (var token in tokens)
            {
                sb.Append("<tr><td><strong>").Append(PageShell.E(token.Label)).Append("</strong></td><td>")
                    .Append(ConsumerKindLabel(token.ConsumerKind))
                    .Append("</td><td>")
                    .Append(token.CreatedUtc.ToString("dd.MM.yyyy HH:mm")).Append("</td><td>");
                if (token.RevokedUtc is { } revokedAt)
                {
                    sb.Append("<span class=\"pill err\">widerrufen ")
                        .Append(revokedAt.ToString("dd.MM.yyyy HH:mm")).Append(" UTC</span>");
                }
                else
                {
                    sb.Append("<span class=\"pill done\">gültig</span>");
                }

                sb.Append("</td><td>");
                if (token.RevokedUtc is null)
                {
                    // Consumer-Art-Änderung und Widerruf laufen über JS-freie Zwischenseiten
                    // (GET → Bestätigungs-POST).
                    sb.Append("<a class=\"action-link\" href=\"").Append(PageShell.BasePath).Append("/admin/tokens/")
                        .Append(token.Id).Append("/consumer-kind\">Consumer-Art ändern</a> ");
                    sb.Append("<a class=\"action-link danger\" href=\"").Append(PageShell.BasePath).Append("/admin/tokens/")
                        .Append(token.Id).Append("/revoke\">Widerrufen</a>");
                }
                else
                {
                    sb.Append("<form class=\"inline\"><button type=\"button\" disabled>Widerrufen</button></form>");
                }
                sb.Append("</td></tr>");
            }

            sb.Append("</table>");
            sb.Append("<p class=\"note\">Widerrufene Tokens verlieren sofort ihre Gültigkeit — ")
                .Append("Anmeldeversuche am <code>/relay</code>-Endpunkt werden danach mit ")
                .Append("<strong>HTTP 401</strong> abgelehnt.</p>");
            sb.Append("</section>");
            sb.Append("<section>");
            AppendTokenCreateForm(sb, user, formLabel, formConsumerKind);
            sb.Append("</section>");
        }

        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die JS-freie Bestätigungsseite vor dem unwiderruflichen
    /// Löschen eines Benutzerkontos (GET → Bestätigungs-POST auf denselben Pfad):
    /// Danger-Card mit Profil-Übersicht, Konsequenz-Hinweis und der Alternative
    /// „stattdessen deaktivieren".</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="target">Der zu löschende Benutzer (Listenitem inkl. Rolle und Status).</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderUserDeleteConfirm(PageUserContext user, UserAdminListItem target)
    {
        var sb = new StringBuilder(3_000);
        PageShell.BeginPage(sb, "Benutzer löschen – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Benutzer löschen", "Administration / Benutzerverwaltung");

        sb.Append("<section class=\"danger-card\"><div class=\"danger-band\"></div><div class=\"danger-inner\">");
        sb.Append("<div class=\"danger-icon\" aria-hidden=\"true\">!</div>");
        sb.Append("<h1>Benutzer „").Append(PageShell.E(target.UserName)).Append("“ löschen?</h1>");

        sb.Append("<div class=\"kv-grid\">");
        AppendKeyValue(sb, "Benutzername", PageShell.E(target.UserName));
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Berechtigungsstufe</span>")
            .Append("<span class=\"kv-value\">");
        PageShell.AppendRoleChip(sb, target.Role == StatusRoles.Administration);
        sb.Append("</span></div>");
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Aktueller Status</span>")
            .Append("<span class=\"kv-value\">");
        AppendUserStatusPill(sb, target);
        sb.Append("</span></div>");
        sb.Append("</div>");

        sb.Append("<div class=\"consequence\"><strong>Unwiderrufliche Auswirkung:</strong>")
            .Append("Das Konto wird endgültig gelöscht — die betroffene Person kann sich danach ")
            .Append("nicht mehr anmelden. Diese Aktion kann nicht rückgängig gemacht werden.</div>");

        if (target.IsLastActiveAdmin)
        {
            sb.Append("<p class=\"note\"><strong>Hinweis:</strong> Dies ist der letzte aktive ")
                .Append("Administrator — der Löschvorgang wird serverseitig abgelehnt.</p>");
        }

        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
            .Append(PageShell.E(target.Id)).Append("/delete\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<div class=\"actions\"><a class=\"btn secondary\" href=\"").Append(PageShell.BasePath)
            .Append("/admin/users\">Abbrechen</a>")
            .Append("<button type=\"submit\" class=\"danger\">Endgültig löschen</button></div>");
        sb.Append("</form>");

        if (!target.IsDeactivated && !target.IsLastActiveAdmin)
        {
            sb.Append("<div class=\"alt-strip\"><span>Benötigen Sie stattdessen eine vorübergehende ")
                .Append("Deaktivierung? Das Konto bleibt erhalten und kann jederzeit reaktiviert werden.</span>");
            sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
                .Append(PageShell.E(target.Id)).Append("/deactivate\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<button type=\"submit\">Stattdessen deaktivieren</button></form></div>");
        }

        sb.Append("</div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die JS-freie Bestätigungsseite vor dem unwiderruflichen
    /// Widerruf eines Relay-Tokens (GET → Bestätigungs-POST auf denselben Pfad):
    /// Danger-Card mit Token-Metadaten, Konsequenz-Hinweis (HTTP 401) und einer
    /// Pflicht-Checkbox (<c>confirmRevoke</c>), die der POST-Handler serverseitig prüft.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="token">Das zu widerrufende Token.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung (z. B. fehlende Bestätigung).</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderTokenRevokeConfirm(
        PageUserContext user,
        RelayToken token,
        string? message = null,
        bool isError = false)
    {
        var sb = new StringBuilder(3_000);
        PageShell.BeginPage(sb, "Token widerrufen – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Token widerrufen", "Administration / Relay-Tokens");

        sb.Append("<section class=\"danger-card\"><div class=\"danger-band\"></div><div class=\"danger-inner\">");
        PageShell.AppendMessage(sb, message, isError);
        sb.Append("<div class=\"danger-icon\" aria-hidden=\"true\">!</div>");
        sb.Append("<h1>Token „").Append(PageShell.E(token.Label)).Append("“ widerrufen?</h1>");

        sb.Append("<div class=\"kv-grid\">");
        AppendKeyValue(sb, "Bezeichnung", PageShell.E(token.Label));
        AppendKeyValue(sb, "Erstellt (UTC)", token.CreatedUtc.ToString("dd.MM.yyyy HH:mm"));
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Status</span>")
            .Append("<span class=\"kv-value\"><span class=\"pill done\">gültig</span></span></div>");
        sb.Append("</div>");

        sb.Append("<div class=\"consequence\"><strong>Unwiderrufliche Auswirkung:</strong>")
            .Append("Nach dem Widerruf wird jeder Verbindungsversuch mit diesem Token am ")
            .Append("<code>/relay</code>-Endpunkt mit <strong>HTTP 401</strong> abgewiesen. ")
            .Append("Für eine erneute Anbindung muss in der Zielinstanz ein neu erstelltes ")
            .Append("Token hinterlegt werden.</div>");

        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/tokens/")
            .Append(token.Id).Append("/revoke\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"confirmRevoke\" value=\"true\" required> ")
            .Append("Ich bestätige, dass das Token unwiderruflich widerrufen werden soll — ")
            .Append("verbundene Instanzen verlieren sofort ihren Zugang.</label>");
        sb.Append("<div class=\"actions\"><a class=\"btn secondary\" href=\"").Append(PageShell.BasePath)
            .Append("/admin/tokens\">Abbrechen</a>")
            .Append("<button type=\"submit\" class=\"danger\">Token unwiderruflich widerrufen</button></div>");
        sb.Append("</form></div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Bestätigungsseite zur Änderung der Consumer-Art eines
    /// Tokens (GET → Bestätigungs-POST auf denselben Pfad): ausdrückliche Neuwahl mit
    /// Warnhinweis auf die sofortige Stream-Umhängung und Pflichtbestätigung.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="token">Das zu ändernde Token.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderTokenConsumerKindConfirm(
        PageUserContext user,
        RelayToken token,
        string? message = null,
        bool isError = false)
    {
        var sb = new StringBuilder(3_500);
        PageShell.BeginPage(sb, "Consumer-Art ändern – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Consumer-Art ändern", "Administration / Relay-Tokens");

        sb.Append("<section class=\"danger-card\"><div class=\"danger-band\"></div><div class=\"danger-inner\">");
        PageShell.AppendMessage(sb, message, isError);
        sb.Append("<div class=\"danger-icon\" aria-hidden=\"true\">!</div>");
        sb.Append("<h1>Consumer-Art von „").Append(PageShell.E(token.Label)).Append("“ ändern?</h1>");

        sb.Append("<div class=\"kv-grid\">");
        AppendKeyValue(sb, "Bezeichnung", PageShell.E(token.Label));
        AppendKeyValue(sb, "Bisherige Consumer-Art", ConsumerKindLabel(token.ConsumerKind));
        sb.Append("</div>");

        sb.Append("<div class=\"consequence\"><strong>Achtung — sofortige Auswirkung:</strong> ")
            .Append("Ab dem Speichern liefert der Server für dieses Token nur noch Aufträge der neuen Art. ")
            .Append("Eine Instanz, die weiterhin die bisherige Art erwartet, erhält dann keine Aufträge mehr — ")
            .Append("der Server lehnt ihre Abrufe mit einer Fehlermeldung ab. ")
            .Append("Stellen Sie daher sicher, dass die Instanz zur neuen Art passt bzw. zeitnah umgestellt wird. ")
            .Append("Ereignisse, die vor der Umstellung eingegangen sind, werden für die neue Art nicht ")
            .Append("nachgeliefert — die Nachlieferung setzt erst ab dem Änderungszeitpunkt ein.</div>");

        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/tokens/")
            .Append(token.Id).Append("/consumer-kind\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Neue Consumer-Art<select name=\"consumerKind\" required>");
        AppendOption(sb, string.Empty, "— bitte ausdrücklich wählen —", true);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.Classic), "Klassische Überwachung", false);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.SmartOrchestration), "Smarte Orchestrierung", false);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.SmartOrchestrationV2), "Eigenständige Orchestrierung (V2)", false);
        sb.Append("</select></label>");
        sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"confirmChange\" value=\"true\" required> ")
            .Append("Ich bestätige die Änderung der Consumer-Art — die Instanz erhält ab sofort ")
            .Append("Aufträge der neuen Art.</label>");
        sb.Append("<div class=\"actions\"><a class=\"btn secondary\" href=\"").Append(PageShell.BasePath)
            .Append("/admin/tokens\">Abbrechen</a>")
            .Append("<button type=\"submit\" class=\"danger\">Consumer-Art ändern</button></div>");
        sb.Append("</form></div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    private static string ConsumerKindLabel(ScmWorkOrderConsumerKind kind)
        => kind switch
        {
            ScmWorkOrderConsumerKind.SmartOrchestration => "Smarte Orchestrierung",
            ScmWorkOrderConsumerKind.SmartOrchestrationV2 => "Eigenständige Orchestrierung (V2)",
            _ => "Klassische Überwachung",
        };

    /// <summary>Rendert die Fehlersicht der Ereignisverarbeitung: endgültig
    /// fehlgeschlagene Arbeitsaufträge (die niemals automatisch gelöscht werden) und
    /// die je Anbindung gezählten Webhook-Annahmefehler (401 am Eingang) als
    /// erkennbare Fehlerzustände — ohne Log-Lektüre auffindbar.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="failedOrders">Die endgültig fehlgeschlagenen Aufträge (neueste zuerst, begrenzt).</param>
    /// <param name="totalFailedCount">Die Gesamtzahl endgültig fehlgeschlagener Aufträge.</param>
    /// <param name="rejectionStates">Die Webhook-Ablehnungszustände der Anbindungen.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderEventErrorStates(
        PageUserContext user,
        IReadOnlyList<ScmWorkOrder> failedOrders,
        int totalFailedCount,
        IReadOnlyList<GitHubAppWebhookRejectionState> rejectionStates,
        string? message = null,
        bool isError = false)
    {
        var sb = new StringBuilder(9_000);
        PageShell.BeginPage(sb, "Ereignis-Fehlerzustände – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Ereignis-Fehlerzustände", "Administration");
        sb.Append("<p class=\"page-sub\">Dauerhafte Fehlerzustände der Ereignisverarbeitung: endgültig ")
            .Append("fehlgeschlagene Arbeitsaufträge und abgelehnte Webhook-Zustellungen. ")
            .Append("Diese Einträge verschwinden nicht von selbst: Fehlgeschlagene Aufträge werden ")
            .Append("niemals automatisch erneut verarbeitet und bleiben auch nach der Ursachenbehebung ")
            .Append("stehen, bis Sie sie hier erneut freigeben oder quittieren. Ereignisse, die in der ")
            .Append("Zwischenzeit verpasst wurden, liefert die Nachrüstung als <em>neue</em> Aufträge nach — ")
            .Append("nicht über die hier gelisteten.</p>");
        PageShell.AppendMessage(sb, message, isError);

        var rejectedTotal = rejectionStates.Sum(r => r.RejectedCount);
        sb.Append("<div class=\"counts\">");
        AppendCountChip(sb, totalFailedCount, "endgültig fehlgeschlagene Aufträge");
        AppendCountChip(sb, rejectedTotal, "abgelehnte Webhook-Zustellungen");
        sb.Append("</div>");

        if (totalFailedCount == 0 && rejectedTotal == 0)
        {
            sb.Append("<section><p class=\"muted\"><span class=\"pill done\">keine Fehlerzustände</span> ")
                .Append("Es liegen keine dauerhaften Fehler der Ereignisverarbeitung vor.</p></section>");
        }

        sb.Append("<section><div class=\"card-head\"><h2>Abgelehnte Webhook-Zustellungen</h2></div>");
        sb.Append("<p class=\"note\">Zustellungen mit GitHub-Delivery-Format, die am Eingang wegen ungültiger ")
            .Append("Signatur/Secret mit <strong>HTTP 401</strong> abgelehnt wurden. GitHub wiederholt solche ")
            .Append("Zustellungen <strong>nicht</strong> — ein Zähler über Null bedeutet mit hoher Wahrscheinlichkeit ")
            .Append("endgültig verlorene Ereignisse und erfordert die Korrektur des hinterlegten Webhook-Secrets. ")
            .Append("Angriffsverkehr ohne GitHub-Delivery-Format wird bewusst nicht mitgezählt; theoretisch kann ")
            .Append("auch präparierter Traffic mit gültig formatierter Kennung den Zähler erhöhen — der Zeitpunkt ")
            .Append("der letzten Ablehnung hilft bei der Einordnung.</p>");
        var anyRejections = rejectionStates.Any(r => r.RejectedCount > 0);
        if (!anyRejections)
        {
            sb.Append("<p class=\"muted\">Keine abgelehnten Zustellungen gezählt.</p>");
        }
        else
        {
            sb.Append("<table><tr><th>Anbindung</th><th>Abgelehnte Zustellungen</th><th>Letzte Ablehnung (UTC)</th></tr>");
            foreach (var state in rejectionStates.Where(r => r.RejectedCount > 0))
            {
                sb.Append("<tr><td><strong>").Append(PageShell.E(state.Name)).Append("</strong></td><td>")
                    .Append("<span class=\"pill err\">").Append(state.RejectedCount).Append("</span></td><td>")
                    .Append(state.LastRejectedUtc?.ToString("dd.MM.yyyy HH:mm:ss") ?? "—")
                    .Append("</td></tr>");
            }

            sb.Append("</table>");
        }

        sb.Append("</section>");

        sb.Append("<section><div class=\"card-head\"><h2>Endgültig fehlgeschlagene Arbeitsaufträge</h2><span class=\"chip type\">")
            .Append(totalFailedCount).Append("</span></div>");
        sb.Append("<p class=\"note\">Aufträge, die auch nach ").Append(ScmWorkOrderStore.MaxAttempts)
            .Append(" Versuchen nicht verarbeitet werden konnten. Sie werden <strong>nicht</strong> automatisch ")
            .Append("gelöscht und <strong>nicht</strong> automatisch erneut verarbeitet. Nach der Ursachenbehebung ")
            .Append("geben Sie den Auftrag mit <em>Erneut freigeben</em> wieder in die Verarbeitung; ")
            .Append("<em>Quittieren</em> entfernt ihn unwiderruflich aus dieser Liste (z. B. wenn das Ereignis ")
            .Append("obsolet ist oder bereits anderweitig nachgeliefert wurde).</p>");
        if (failedOrders.Count == 0)
        {
            sb.Append("<p class=\"muted\">Keine endgültig fehlgeschlagenen Aufträge vorhanden.</p>");
        }
        else
        {
            sb.Append("<table><tr><th>Repository</th><th>Ereignis</th><th>Consumer</th><th>Versuche</th><th>Fehlgeschlagen (UTC)</th><th>Letzte Diagnose</th><th>Aktionen</th></tr>");
            foreach (var order in failedOrders)
            {
                sb.Append("<tr><td><strong>")
                    .Append(PageShell.E(order.RepositoryOwner)).Append('/').Append(PageShell.E(order.RepositoryName))
                    .Append("</strong></td><td>")
                    .Append(PageShell.E(order.EventType)).Append(' ')
                    .Append(PageShell.E(order.ReferenceKind)).Append(" #").Append(order.ReferenceNumber)
                    .Append("</td><td>")
                    .Append(ConsumerKindLabel(order.ConsumerKind))
                    .Append("</td><td><span class=\"pill err\">").Append(order.AttemptCount).Append("</span></td><td>")
                    .Append(order.FailedUtc?.ToString("dd.MM.yyyy HH:mm:ss") ?? "—")
                    .Append("</td><td class=\"muted\">")
                    .Append(PageShell.E(order.LastError is { Length: > 200 } longError ? longError[..200] + "…" : order.LastError ?? "—"))
                    .Append("</td><td>");
                sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath)
                    .Append("/admin/events/errors/").Append(order.Id).Append("/requeue\">");
                PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
                sb.Append("<button type=\"submit\" title=\"Setzt den Versuchszähler zurück und gibt den Auftrag sofort wieder in die Verarbeitung.\">")
                    .Append("Erneut freigeben</button></form>");
                sb.Append("<a class=\"action-link danger\" href=\"").Append(PageShell.BasePath)
                    .Append("/admin/events/errors/").Append(order.Id).Append("/dismiss\">Quittieren</a>");
                sb.Append("</td></tr>");
            }

            sb.Append("</table>");
            if (totalFailedCount > failedOrders.Count)
            {
                sb.Append("<p class=\"muted\">Es werden die neuesten ").Append(failedOrders.Count)
                    .Append(" von ").Append(totalFailedCount).Append(" Aufträgen angezeigt.</p>");
            }
        }

        sb.Append("</section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Bestätigungsseite der Quittierung eines endgültig
    /// fehlgeschlagenen Arbeitsauftrags (GET → Bestätigungs-POST auf denselben Pfad):
    /// unwiderrufliche Entfernung mit Pflichtbestätigung.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="order">Der zu quittierende Auftrag.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderWorkOrderDismissConfirm(
        PageUserContext user,
        ScmWorkOrder order,
        string? message = null,
        bool isError = false)
    {
        ArgumentNullException.ThrowIfNull(order);
        var sb = new StringBuilder(3_500);
        PageShell.BeginPage(sb, "Auftrag quittieren – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Auftrag quittieren", "Administration / Ereignis-Fehler");

        sb.Append("<section class=\"danger-card\"><div class=\"danger-band\"></div><div class=\"danger-inner\">");
        PageShell.AppendMessage(sb, message, isError);
        sb.Append("<div class=\"danger-icon\" aria-hidden=\"true\">!</div>");
        sb.Append("<h1>Fehlgeschlagenen Auftrag quittieren?</h1>");

        sb.Append("<div class=\"kv-grid\">");
        AppendKeyValue(sb, "Repository", PageShell.E(order.RepositoryOwner) + "/" + PageShell.E(order.RepositoryName));
        AppendKeyValue(sb, "Ereignis", PageShell.E(order.EventType) + " " + PageShell.E(order.ReferenceKind) + " #" + order.ReferenceNumber);
        AppendKeyValue(sb, "Consumer-Art", ConsumerKindLabel(order.ConsumerKind));
        AppendKeyValue(sb, "Versuche", order.AttemptCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.Append("</div>");

        sb.Append("<div class=\"consequence\"><strong>Unwiderruflich:</strong> ")
            .Append("Die Quittierung entfernt den Auftrag dauerhaft aus der Fehlersicht — er wird ")
            .Append("<strong>nicht</strong> erneut verarbeitet. Wählen Sie diesen Weg nur, wenn das Ereignis ")
            .Append("obsolet ist oder bereits anderweitig nachgeliefert wurde. Soll der Auftrag dagegen ")
            .Append("nach der Ursachenbehebung noch verarbeitet werden, nutzen Sie stattdessen ")
            .Append("„Erneut freigeben“ in der Fehlersicht. Die Handlung wird audit-protokolliert.</div>");

        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/events/errors/")
            .Append(order.Id).Append("/dismiss\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"confirmDismiss\" value=\"true\" required> ")
            .Append("Ich bestätige, dass der Auftrag unwiderruflich entfernt werden soll — ")
            .Append("er wird nicht erneut verarbeitet.</label>");
        sb.Append("<div class=\"actions\"><a class=\"btn secondary\" href=\"").Append(PageShell.BasePath)
            .Append("/admin/events/errors\">Abbrechen</a>")
            .Append("<button type=\"submit\" class=\"danger\">Auftrag unwiderruflich quittieren</button></div>");
        sb.Append("</form></div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Einstellungsseite (Sitzungsdauer der Anmeldesession
    /// sowie die Update-Karte mit Statusanzeige, Kanal-/Modus-/Zeit-Formular,
    /// Warnkarte bei verwaister Sperre und den manuellen Update-Aktionen).</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="sessionMinutes">Die aktuell konfigurierte Sitzungsdauer in Minuten.</param>
    /// <param name="updateSettings">Die persistierten Update-Einstellungen.</param>
    /// <param name="updateStatus">Der aktuelle Update-Status.</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderSettings(
        PageUserContext user,
        int sessionMinutes,
        StatusServerUpdateSettings updateSettings,
        StatusServerUpdateStatus updateStatus,
        string? message = null,
        bool isError = false)
    {
        var sb = new StringBuilder(9_000);
        PageShell.BeginPage(sb, "Einstellungen – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Einstellungen", "Administration");
        sb.Append("<p class=\"page-sub\">Konfiguration von Sitzungsdauer und ")
            .Append("Software-Aktualisierungen des Status-Servers.</p>");
        PageShell.AppendMessage(sb, message, isError);

        sb.Append("<section><div class=\"card-head\"><h2>Sitzung</h2>")
            .Append("<span class=\"pill done\">Aktiv · ").Append(sessionMinutes).Append(" Min</span></div>");
        sb.Append("<p class=\"muted\">Dauer der Anmeldesession in Minuten (")
            .Append(ServerSettingsService.MinSessionDurationMinutes).Append("–")
            .Append(ServerSettingsService.MaxSessionDurationMinutes)
            .Append("). Nach Ablauf ist eine erneute Anmeldung erforderlich; ")
            .Append("die Einstellung gilt ab der nächsten Ausstellung der Anmelde-Cookies.</p>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/settings/session-duration\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Sitzungsdauer in Minuten<input type=\"number\" name=\"minutes\" required min=\"")
            .Append(ServerSettingsService.MinSessionDurationMinutes).Append("\" max=\"")
            .Append(ServerSettingsService.MaxSessionDurationMinutes).Append("\" value=\"")
            .Append(sessionMinutes).Append("\"></label>");
        sb.Append("<button type=\"submit\">Speichern</button>");
        sb.Append("</form></section>");

        AppendUpdateSection(sb, user, updateSettings, updateStatus);
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die statische Ergebnisseite nach dem erfolgreichen Start des
    /// Installationsskripts: Der Server wird vom Update-Skript gestoppt und neu
    /// gestartet — ein Redirect-Ziel könnte danach nicht mehr ausgeliefert werden,
    /// deshalb gibt es hier kein Post/Redirect/Get und kein automatisches Neuladen.</summary>
    /// <param name="user">Der Benutzerkontext des angemeldeten Administrators.</param>
    /// <param name="updateLogPath">Der Pfad des Skript-Protokolls
    /// (<c>IAutoUpdatePackageStore.LogPath</c> — derselbe Wert, den die
    /// Update-Karte als „Update-Protokoll" anzeigt).</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderUpdateInstallStarted(PageUserContext user, string updateLogPath)
    {
        var sb = new StringBuilder(2_500);
        PageShell.BeginPage(sb, "Update wird installiert – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Update wird installiert", "Administration / Einstellungen");
        sb.Append("<section class=\"status-card\">");
        sb.Append("<div class=\"done-icon\" aria-hidden=\"true\">✓</div>");
        sb.Append("<h1>Update wird installiert</h1>");
        sb.Append("<p>Der Server startet neu</p>");
        sb.Append("<p>Das Update-Paket wird eingespielt und der Status-Server dabei angehalten. ")
            .Append("Der Vorgang dauert typischerweise weniger als eine Minute — danach ist der Server ")
            .Append("unter der gewohnten Adresse wieder erreichbar; eine erneute Anmeldung kann nötig sein.</p>");
        sb.Append("<div class=\"note\">Details zum Verlauf stehen im Update-Protokoll (<code>")
            .Append(PageShell.E(updateLogPath)).Append("</code>).</div>");
        sb.Append("<div class=\"actions\"><a class=\"btn secondary\" href=\"").Append(PageShell.BasePath)
            .Append("/admin/settings\">Zurück zu den Einstellungen</a></div>");
        sb.Append("</section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    private static void AppendUpdateSection(
        StringBuilder sb,
        PageUserContext user,
        StatusServerUpdateSettings updateSettings,
        StatusServerUpdateStatus updateStatus)
    {
        sb.Append("<section><div class=\"card-head\"><h2>Updates</h2><span class=\"pill ")
            .Append(UpdateStatePillClass(updateStatus.State)).Append("\">")
            .Append(UpdateStateText(updateStatus.State)).Append("</span></div>");

        sb.Append("<div class=\"kv-grid\">");
        AppendKeyValue(sb, "Installierte Version", PageShell.E(updateStatus.InstalledVersion ?? "unbekannt"));
        AppendKeyValue(sb, "Verfügbare Version", PageShell.E(updateStatus.AvailableVersion ?? "—"));
        AppendKeyValue(sb, "Letzte Prüfung",
            updateStatus.LastCheckedAt?.LocalDateTime.ToString("dd.MM.yyyy HH:mm") ?? "—");
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Installationssperre</span>")
            .Append("<span class=\"kv-value\">");
        if (updateStatus.IsLocked)
        {
            sb.Append(updateStatus.IsLockStale
                ? "<span class=\"pill pause\">verwaist</span>"
                : "<span class=\"pill wait\">aktiv</span>");
        }
        else
        {
            sb.Append("<span class=\"pill done\">keine</span>");
        }

        sb.Append("</span></div>");
        if (updateStatus.UpdateLogPath is { } updateLogPath)
        {
            sb.Append("<div class=\"kv\"><span class=\"kv-label\">Update-Protokoll</span>")
                .Append("<span class=\"kv-value\"><code>").Append(PageShell.E(updateLogPath))
                .Append("</code></span></div>");
        }

        sb.Append("</div>");

        if (updateStatus.LastError is { } lastError)
        {
            sb.Append("<div class=\"msg err\">Letzter Fehler: ")
                .Append(PageShell.E(lastError)).Append("</div>");
        }

        if (updateStatus.IsLockStale)
        {
            sb.Append("<div class=\"warn-card\"><span>Eine gestartete Installation wurde nicht ")
                .Append("abgeschlossen — die Sperre ist verwaist. Falls kein Update mehr läuft, ")
                .Append("kann sie zurückgesetzt werden.</span>");
            sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/settings/update/lock-reset\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<button type=\"submit\">Update-Sperre zurücksetzen</button></form></div>");
        }

        sb.Append("<h3>Kanal und Automatisierung</h3>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/settings/update\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Release-Kanal<select name=\"channel\">");
        AppendOption(sb, StatusServerUpdateSettingsCodec.FormatChannel(StatusServerUpdateChannel.Stable),
            "Stable (nur endgültige Releases)",
            updateSettings.Channel == StatusServerUpdateChannel.Stable);
        AppendOption(sb, StatusServerUpdateSettingsCodec.FormatChannel(StatusServerUpdateChannel.ReleaseCandidate),
            "Pre-Release (inkl. Vorabversionen)",
            updateSettings.Channel == StatusServerUpdateChannel.ReleaseCandidate);
        sb.Append("</select></label>");
        sb.Append("<label>Automatisierung<select name=\"mode\">");
        AppendOption(sb, StatusServerUpdateSettingsCodec.FormatMode(StatusServerAutomationMode.Off),
            "Aus — nur manuelle Aktionen",
            updateSettings.Mode == StatusServerAutomationMode.Off);
        AppendOption(sb, StatusServerUpdateSettingsCodec.FormatMode(StatusServerAutomationMode.CheckOnly),
            "Nur prüfen — verfügbare Updates melden",
            updateSettings.Mode == StatusServerAutomationMode.CheckOnly);
        AppendOption(sb, StatusServerUpdateSettingsCodec.FormatMode(StatusServerAutomationMode.CheckAndInstall),
            "Prüfen und installieren — täglich zur angegebenen Uhrzeit",
            updateSettings.Mode == StatusServerAutomationMode.CheckAndInstall);
        sb.Append("</select></label>");
        sb.Append("<label>Installationsuhrzeit (bei „Prüfen und installieren“)")
            .Append("<input type=\"time\" name=\"installTime\" value=\"")
            .Append(StatusServerUpdateSettingsCodec.FormatInstallTime(
                updateSettings.ScheduledInstallTime ?? ServerSettingsService.DefaultUpdateInstallTime))
            .Append("\"></label>");
        sb.Append("<button type=\"submit\">Update-Einstellungen speichern</button>");
        sb.Append("</form>");

        sb.Append("<h3>Aktionen</h3>");
        sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/settings/update/check\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<button type=\"submit\">Jetzt nach Update suchen</button></form>");
        sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/settings/update/install\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"confirmDowntime\" value=\"true\"> ")
            .Append("Downtime bestätigen — der Server wird während der Installation neu gestartet</label>");
        sb.Append("<button type=\"submit\" class=\"danger\">Update jetzt installieren</button></form>");

        sb.Append("</section>");
    }

    private static void AppendCountChip(StringBuilder sb, long count, string label)
        => sb.Append("<div class=\"count-chip\"><div class=\"count-num\">").Append(count)
            .Append("</div><div class=\"count-label\">").Append(label).Append("</div></div>");

    private static void AppendKeyValue(StringBuilder sb, string label, string valueHtml)
        => sb.Append("<div class=\"kv\"><span class=\"kv-label\">").Append(label)
            .Append("</span><span class=\"kv-value\">").Append(valueHtml).Append("</span></div>");

    private static void AppendRoleOption(StringBuilder sb, string value, string name, string desc, bool isDefault)
    {
        sb.Append("<label class=\"opt-card\"><span class=\"opt-head\"><input type=\"radio\" name=\"role\" value=\"")
            .Append(value).Append('"').Append(isDefault ? " checked" : string.Empty)
            .Append("><span class=\"opt-name\">").Append(name).Append("</span></span>")
            .Append("<span class=\"opt-desc\">").Append(desc).Append("</span></label>");
    }

    private static void AppendTokenCreateForm(
        StringBuilder sb,
        PageUserContext user,
        string? formLabel,
        ScmWorkOrderConsumerKind? formConsumerKind)
    {
        sb.Append("<h2>Token anlegen</h2>");
        sb.Append("<p class=\"muted\">Erstellt ein neues Secret-Token für eine App-Instanz ")
            .Append("oder ein Überwachungsskript.</p>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/tokens\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Bezeichnung<input type=\"text\" name=\"label\" required maxlength=\"")
            .Append(RelayTokenService.MaxLabelLength).Append("\" value=\"")
            .Append(PageShell.E(formLabel ?? string.Empty)).Append("\"></label>");
        // Ausdrückliche, sichtbare Wahl der Consumer-Art: keine Vorauswahl, kein
        // stiller Classic-Rückfall — die leere Platzhalteroption ist kein zulässiger
        // Wert und wird serverseitig als Validierungsfehler zurückgewiesen.
        sb.Append("<label>Consumer-Art<select name=\"consumerKind\" required>");
        AppendOption(sb, string.Empty, "— bitte ausdrücklich wählen —", formConsumerKind is null);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.Classic), "Klassische Überwachung",
            formConsumerKind == ScmWorkOrderConsumerKind.Classic);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.SmartOrchestration), "Smarte Orchestrierung",
            formConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestration);
        AppendOption(sb, nameof(ScmWorkOrderConsumerKind.SmartOrchestrationV2), "Eigenständige Orchestrierung (V2)",
            formConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestrationV2);
        sb.Append("</select></label>");
        sb.Append("<p class=\"note\">Die Consumer-Art bestimmt, welche Aufträge die Instanz mit diesem Token erhält, ")
            .Append("und muss ausdrücklich gewählt werden — es gibt keinen stillen Standard. ")
            .Append("<strong>Klassische Überwachung</strong> ist die richtige Wahl für die bestehende Softwareschmiede-App ")
            .Append("und in jedem Zweifelsfall: Die Instanz erhält die gewohnten Überwachungsmeldungen der Remote-Übersicht. ")
            .Append("<strong>Smarte Orchestrierung</strong> wählen Sie nur, wenn die Instanz gezielt im smarten ")
            .Append("Verarbeitungsmodus betrieben wird — sie erhält dann stattdessen die Aufträge der smarten Orchestrierung. ")
            .Append("<strong>Eigenständige Orchestrierung (V2)</strong> ist die neu aufgebaute eigenständige Orchestrierung ")
            .Append("der Neuorientierung — ein vollständig getrennter Auftragsstrom, den ausschließlich Instanzen ")
            .Append("der neuen Orchestrierung abholen.</p>");
        sb.Append("<button type=\"submit\">Token anlegen</button>");
        sb.Append("</form>");
    }

    private static void AppendOption(StringBuilder sb, string value, string label, bool selected)
        => sb.Append("<option value=\"").Append(value).Append('"')
            .Append(selected ? " selected" : string.Empty).Append('>')
            .Append(label).Append("</option>");

    private static string UpdateStateText(AutoUpdateState state)
        => state switch
        {
            AutoUpdateState.Idle => "Bereit",
            AutoUpdateState.Checking => "Prüfung läuft",
            AutoUpdateState.UpdateAvailable => "Update verfügbar",
            AutoUpdateState.Downloading => "Download läuft",
            AutoUpdateState.ReadyToInstall => "Bereit zur Installation",
            AutoUpdateState.Installing => "Installation läuft",
            AutoUpdateState.Success => "Update installiert",
            AutoUpdateState.Failed => "Fehlgeschlagen",
            AutoUpdateState.Disabled => "Deaktiviert",
            _ => state.ToString(),
        };

    private static string UpdateStatePillClass(AutoUpdateState state)
        => state switch
        {
            AutoUpdateState.UpdateAvailable or AutoUpdateState.ReadyToInstall or AutoUpdateState.Success => "done",
            AutoUpdateState.Checking or AutoUpdateState.Downloading or AutoUpdateState.Installing => "wait",
            AutoUpdateState.Failed => "err",
            _ => "pause",
        };

    private static void RenderUserRow(StringBuilder sb, PageUserContext user, UserAdminListItem item)
    {
        sb.Append("<tr><td><strong>").Append(PageShell.E(item.UserName)).Append("</strong>");
        if (item.IsLastActiveAdmin)
            sb.Append(" <span class=\"pill pause\">letzter Admin</span>");
        sb.Append("</td><td>");
        PageShell.AppendRoleChip(sb, item.Role == StatusRoles.Administration);
        sb.Append("</td><td>");
        AppendUserStatusPill(sb, item);
        sb.Append("</td><td>");

        AppendRoleAction(sb, user, item);
        AppendActivationAction(sb, user, item);
        AppendUnlockAction(sb, user, item);
        AppendDeleteAction(sb, user, item);

        sb.Append("</td></tr>");
    }

    private static void AppendUserStatusPill(StringBuilder sb, UserAdminListItem item)
    {
        if (item.IsDeactivated)
            sb.Append("<span class=\"pill err\">deaktiviert</span>");
        else if (item.IsLockedOut && item.LockoutEnd is { } end)
            sb.Append("<span class=\"pill wait\">gesperrt bis ").Append(end.ToString("dd.MM.yyyy HH:mm")).Append(" UTC</span>");
        else
            sb.Append("<span class=\"pill done\">aktiv</span>");
    }

    /// <summary>Stufen-Änderungs-Control: jeweils die andere Stufe als POST-Aktion.</summary>
    private static void AppendRoleAction(StringBuilder sb, PageUserContext user, UserAdminListItem item)
    {
        if (item.Role == StatusRoles.Administration)
        {
            var disabled = item.IsLastActiveAdmin ? " disabled" : string.Empty;
            var title = item.IsLastActiveAdmin
                ? " title=\"Der letzte aktive Administrator kann nicht herabgestuft werden.\""
                : string.Empty;
            sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
                .Append(PageShell.E(item.Id)).Append("/role\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<input type=\"hidden\" name=\"role\" value=\"").Append(StatusRoles.Ueberwacher).Append("\">");
            sb.Append("<button type=\"submit\"").Append(disabled).Append(title).Append(">Zu Überwacher herabstufen</button></form>");
        }
        else if (item.Role == StatusRoles.Ueberwacher)
        {
            sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
                .Append(PageShell.E(item.Id)).Append("/role\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<input type=\"hidden\" name=\"role\" value=\"").Append(StatusRoles.Administration).Append("\">");
            sb.Append("<button type=\"submit\">Zu Administration befördern</button></form>");
        }
    }

    /// <summary>Aktivieren- bzw. Deaktivieren-Aktion je nach Kontostatus.</summary>
    private static void AppendActivationAction(StringBuilder sb, PageUserContext user, UserAdminListItem item)
    {
        if (item.IsDeactivated)
        {
            sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
                .Append(PageShell.E(item.Id)).Append("/activate\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<button type=\"submit\">Aktivieren</button></form>");
        }
        else
        {
            var disabled = item.IsLastActiveAdmin ? " disabled" : string.Empty;
            var title = item.IsLastActiveAdmin
                ? " title=\"Der letzte aktive Administrator kann nicht deaktiviert werden.\""
                : string.Empty;
            sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
                .Append(PageShell.E(item.Id)).Append("/deactivate\">");
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
            sb.Append("<button type=\"submit\"").Append(disabled).Append(title).Append(">Deaktivieren</button></form>");
        }
    }

    /// <summary>Sperrung zurücksetzen (nur aktiv, wenn gesperrt).</summary>
    private static void AppendUnlockAction(StringBuilder sb, PageUserContext user, UserAdminListItem item)
    {
        sb.Append("<form class=\"inline\" method=\"post\" action=\"").Append(PageShell.BasePath).Append("/admin/users/")
            .Append(PageShell.E(item.Id)).Append("/unlock\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<button type=\"submit\"").Append(item.IsLockedOut ? string.Empty : " disabled")
            .Append(">Sperrung zurücksetzen</button></form>");
    }

    /// <summary>Löschen-Aktion — als Link auf die JS-freie Bestätigungsseite
    /// (GET → Bestätigungs-POST); der letzte aktive Admin erhält einen deaktivierten Button.</summary>
    private static void AppendDeleteAction(StringBuilder sb, PageUserContext user, UserAdminListItem item)
    {
        if (item.IsLastActiveAdmin)
        {
            sb.Append("<form class=\"inline\"><button type=\"button\" disabled")
                .Append(" title=\"Der letzte aktive Administrator kann nicht gelöscht werden.\"")
                .Append(">Löschen</button></form>");
            return;
        }

        sb.Append("<a class=\"action-link danger\" href=\"").Append(PageShell.BasePath).Append("/admin/users/")
            .Append(PageShell.E(item.Id)).Append("/delete\">Löschen</a>");
    }
}
