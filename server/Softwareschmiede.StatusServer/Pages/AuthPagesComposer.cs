using System.Text;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Pages;

/// <summary>Rendert die Formularseiten Registrierung, Login, Profil und
/// Zugriffsverweigerung im „Precision Operations"-Design (JS-frei, HTML-encodiert):
/// anonyme Seiten als zentrierte Karte mit Produkt-Signet, angemeldete Seiten
/// als Karten-Layout auf dem gemeinsamen Shell-Gerüst.</summary>
public static class AuthPagesComposer
{
    /// <summary>Rendert das Erst-Registrierungsformular (Setup-Modus ohne vorhandene Benutzer)
    /// als zentrierte Ersteinrichtungs-Karte mit Hinweis-Block.</summary>
    /// <param name="antiforgeryFieldName">Der Feldname des Antiforgery-Hidden-Felds.</param>
    /// <param name="antiforgeryToken">Das Antiforgery-Request-Token.</param>
    /// <param name="error">Optionale Fehlermeldung über dem Formular.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderRegister(string antiforgeryFieldName, string antiforgeryToken, string? error = null)
    {
        var sb = new StringBuilder(5_000);
        PageShell.BeginPage(sb, "Ersteinrichtung – Softwareschmiede-Status");
        sb.Append("<div class=\"auth-wrap\">");
        sb.Append("<div class=\"brand\"><span class=\"chip-tag\">Initial Setup &amp; System Configuration</span>");
        sb.Append("<p class=\"brand-note\">Initialer Konfigurationsschritt zur Bereitstellung ")
            .Append("des primären Administrator-Zugangs für die Überwachungsinstanz.</p></div>");
        sb.Append("<section class=\"auth-card\">");
        sb.Append("<h1>Ersteinrichtung</h1>");
        sb.Append("<p class=\"card-sub\">Es existiert noch kein Benutzerkonto. Lege jetzt das ")
            .Append("Administratorkonto an — die Registrierung schließt sich danach dauerhaft.</p>");
        PageShell.AppendMessage(sb, error, isError: true);
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/register\">");
        PageShell.AppendHiddenToken(sb, antiforgeryFieldName, antiforgeryToken);
        sb.Append("<label>Benutzername<input type=\"text\" name=\"username\" required autocomplete=\"username\" pattern=\"")
            .Append(UserNamePolicy.AllowedCharactersPattern).Append("\" title=\"")
            .Append(PageShell.E(UserNamePolicy.FieldHint)).Append("\"></label>");
        sb.Append("<p class=\"muted\">").Append(PageShell.E(UserNamePolicy.FieldHint)).Append("</p>");
        sb.Append("<label>Passwort (mindestens ").Append(PasswordPolicy.MinLength)
            .Append(" Zeichen)<input type=\"password\" name=\"password\" required minlength=\"")
            .Append(PasswordPolicy.MinLength).Append("\" autocomplete=\"new-password\"></label>");
        sb.Append("<label>Passwort wiederholen<input type=\"password\" name=\"confirmPassword\" required autocomplete=\"new-password\"></label>");
        sb.Append("<div class=\"note\"><strong>Einmaliger Initialvorgang:</strong> Diese Seite ist nur ")
            .Append("erreichbar, solange noch kein Benutzerkonto existiert. Sobald das Konto angelegt ")
            .Append("ist, wird der Registrierungs-Endpunkt dauerhaft geschlossen.</div>");
        sb.Append("<button type=\"submit\">Administratorkonto anlegen</button>");
        sb.Append("</form></section></div>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert das Anmeldeformular als zentrierte Karte mit Produkt-Signet.</summary>
    /// <param name="antiforgeryFieldName">Der Feldname des Antiforgery-Hidden-Felds.</param>
    /// <param name="antiforgeryToken">Das Antiforgery-Request-Token.</param>
    /// <param name="error">Optionale Fehlermeldung über dem Formular.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderLogin(string antiforgeryFieldName, string antiforgeryToken, string? error = null)
    {
        var sb = new StringBuilder(5_000);
        PageShell.BeginPage(sb, "Anmeldung – Softwareschmiede-Status");
        sb.Append("<div class=\"auth-wrap\">");
        sb.Append("<div class=\"brand\">");
        PageShell.AppendSignetMark(sb);
        sb.Append("<div class=\"brand-title\">Softwareschmiede Status</div>");
        sb.Append("<div class=\"brand-sub\">Operations Control &amp; Monitoring</div></div>");
        sb.Append("<section class=\"auth-card\">");
        sb.Append("<h1>Anmelden</h1>");
        sb.Append("<p class=\"card-sub\">Melde dich an, um die Status-Übersicht zu sehen.</p>");
        PageShell.AppendMessage(sb, error, isError: true);
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/login\">");
        PageShell.AppendHiddenToken(sb, antiforgeryFieldName, antiforgeryToken);
        sb.Append("<label>Benutzername<input type=\"text\" name=\"username\" required autocomplete=\"username\"></label>");
        sb.Append("<label>Passwort<input type=\"password\" name=\"password\" required autocomplete=\"current-password\"></label>");
        sb.Append("<button type=\"submit\">Anmelden</button>");
        sb.Append("</form></section></div>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert das Profil des angemeldeten Benutzers als Karten-Layout:
    /// Kontoinformation, Farbschema-Auswahl als Optionskarten (radio-basiert,
    /// JS-frei) und Passwort-ändern-Karte.</summary>
    /// <param name="user">Der Benutzerkontext (Name, Stufe, Antiforgery-Token).</param>
    /// <param name="message">Optionale Status-/Fehlermeldung.</param>
    /// <param name="isError">Ob <paramref name="message"/> ein Fehler ist.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderProfile(PageUserContext user, string? message = null, bool isError = false)
    {
        var sb = new StringBuilder(6_000);
        PageShell.BeginPage(sb, "Profil – Softwareschmiede-Status", user.Theme, user);
        PageShell.AppendPageHead(sb, "Profil", "Konto");
        PageShell.AppendMessage(sb, message, isError);

        // Karte 1: Kontoinformation — nur Felder mit Datenquelle (Name, Stufe).
        sb.Append("<section><h2>Kontoinformation</h2>");
        sb.Append("<p class=\"muted\">Übersicht über die Stammdaten deines Zugangs.</p>");
        sb.Append("<div class=\"kv-grid\">");
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Benutzername</span>")
            .Append("<span class=\"kv-value\">").Append(PageShell.E(user.UserName)).Append("</span></div>");
        sb.Append("<div class=\"kv\"><span class=\"kv-label\">Rolle</span>")
            .Append("<span class=\"kv-value\">");
        PageShell.AppendRoleChip(sb, user.IsAdmin);
        sb.Append("</span></div></div></section>");

        // Karte 2: Farbschema — Optionskarten auf Basis nativer Radios (JS-frei),
        // Persistenz weiter über POST /profile/theme mit Feld „theme".
        sb.Append("<section><h2>Farbschema</h2>");
        sb.Append("<p class=\"muted\">Erscheinungsbild der Benutzeroberfläche.</p>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/profile/theme\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<div class=\"opt-grid\">");
        AppendThemeOption(sb, "auto", "Automatisch",
            "Folgt der Systemeinstellung deines Betriebssystems.", user.Theme == ThemePreference.Auto);
        AppendThemeOption(sb, "light", "Hell",
            "Helle Benutzeroberfläche für gut beleuchtete Umgebungen.", user.Theme == ThemePreference.Light);
        AppendThemeOption(sb, "dark", "Dunkel",
            "Kontrastreiche dunkle Ansicht für blendfreies Arbeiten.", user.Theme == ThemePreference.Dark);
        sb.Append("</div>");
        sb.Append("<button type=\"submit\">Schema speichern</button>");
        sb.Append("</form></section>");

        // Karte 3: Passwort ändern.
        sb.Append("<section><h2>Passwort ändern</h2>");
        sb.Append("<p class=\"muted\">Aktualisiere dein persönliches Passwort für erhöhte Sicherheit.</p>");
        sb.Append("<form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/profile/password\">");
        PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<label>Aktuelles Passwort<input type=\"password\" name=\"currentPassword\" required autocomplete=\"current-password\"></label>");
        sb.Append("<label>Neues Passwort (mindestens ").Append(PasswordPolicy.MinLength)
            .Append(" Zeichen)<input type=\"password\" name=\"newPassword\" required minlength=\"")
            .Append(PasswordPolicy.MinLength).Append("\" autocomplete=\"new-password\"></label>");
        sb.Append("<label>Neues Passwort wiederholen<input type=\"password\" name=\"confirmPassword\" required autocomplete=\"new-password\"></label>");
        sb.Append("<button type=\"submit\">Passwort ändern</button>");
        sb.Append("</form></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Fehlerseite für fehlgeschlagene Formular-Absendungen
    /// (Antiforgery-/CSRF-Validierung) als zentrierte Erklärungskarte mit
    /// Aktions-Links — mit Erklärung und Rückweg statt nacktem 400.</summary>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderFormExpired()
    {
        var sb = new StringBuilder(3_000);
        PageShell.BeginPage(sb, "Formular abgelaufen – Softwareschmiede-Status");
        sb.Append("<section class=\"error-card\">");
        sb.Append("<div class=\"error-icon\" aria-hidden=\"true\"><svg viewBox=\"0 0 24 24\" fill=\"none\" ")
            .Append("stroke=\"currentColor\" stroke-width=\"1.8\"><circle cx=\"12\" cy=\"12\" r=\"9\"/>")
            .Append("<path stroke-linecap=\"round\" d=\"M12 7v5l3 2\"/></svg></div>");
        sb.Append("<h1>Formular abgelaufen</h1>");
        sb.Append("<p>Das Formular ist abgelaufen oder ungültig — das passiert z. B., ")
            .Append("wenn die Seite lange geöffnet war oder aus einem veralteten Browser-Tab ")
            .Append("abgesendet wurde. Deine Eingaben wurden nicht übernommen.</p>");
        sb.Append("<div class=\"note\"><strong>Häufige Ursache:</strong> Die Seite war zu lange ")
            .Append("geöffnet. Lade die Seite neu und sende das Formular erneut ab.</div>");
        sb.Append("<div class=\"actions\">");
        sb.Append("<a class=\"btn\" href=\"").Append(PageShell.BasePath).Append("/\">Zur Status-Übersicht</a>");
        sb.Append("<a class=\"btn secondary\" href=\"").Append(PageShell.BasePath).Append("/login\">Zur Anmeldung</a>");
        sb.Append("</div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert die Zugriffsverweigerungs-Seite (403) als zentrierte
    /// Fehler-Karte; bei angemeldetem Benutzer zusätzlich mit
    /// Sicherheitsdiagnose-Karte (Benutzer, aktuelle und erforderliche Rolle).</summary>
    /// <param name="user">Optionaler Benutzerkontext für Navigation und Diagnose-Karte.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public static string RenderAccessDenied(PageUserContext? user = null)
    {
        var sb = new StringBuilder(3_000);
        PageShell.BeginPage(sb, "Zugriff verweigert – Softwareschmiede-Status",
            user?.Theme ?? ThemePreference.Auto, user);
        PageShell.AppendPageHead(sb, "Zugriff verweigert", "Sicherheit");
        sb.Append("<section class=\"error-card\">");
        sb.Append("<div class=\"error-icon\" aria-hidden=\"true\"><svg viewBox=\"0 0 24 24\" fill=\"none\" ")
            .Append("stroke=\"currentColor\" stroke-width=\"1.8\"><path stroke-linecap=\"round\" ")
            .Append("stroke-linejoin=\"round\" d=\"M12 15v2m-6 4h12a2 2 0 002-2v-6a2 2 0 00-2-2H6a2 2 ")
            .Append("0 00-2 2v6a2 2 0 002 2zm10-10V7a4 4 0 00-8 0v4h8z\"/></svg></div>");
        sb.Append("<h1><span class=\"err-num\">403</span> — Zugriff verweigert</h1>");
        sb.Append("<p>Deine Berechtigungsstufe reicht für diesen Bereich nicht aus. ")
            .Append("Die Status-Übersicht bleibt dir weiterhin zugänglich.</p>");
        if (user is not null)
        {
            sb.Append("<div class=\"diag\"><div class=\"diag-head\"><span>Sicherheitsdiagnose</span>")
                .Append("<span class=\"diag-ref\">SEC-POL-RBAC-04</span></div>");
            sb.Append("<div class=\"diag-row\"><span class=\"diag-label\">Angemeldeter Benutzer:</span>")
                .Append("<span class=\"diag-value\">").Append(PageShell.E(user.UserName)).Append("</span></div>");
            sb.Append("<div class=\"diag-row\"><span class=\"diag-label\">Aktuelle Berechtigung:</span>")
                .Append("<span class=\"diag-value\">");
            PageShell.AppendRoleChip(sb, user.IsAdmin);
            sb.Append("</span></div>");
            sb.Append("<div class=\"diag-row\"><span class=\"diag-label\">Erforderliche Rolle:</span>")
                .Append("<span class=\"diag-pill\">")
                .Append(PageShell.E(StatusRoles.DisplayName(StatusRoles.Administration)))
                .Append("</span></div></div>");
        }

        sb.Append("<div class=\"actions\">");
        sb.Append("<a class=\"btn\" href=\"").Append(PageShell.BasePath).Append("/\">Zur Status-Übersicht</a>");
        sb.Append("</div></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    private static void AppendThemeOption(StringBuilder sb, string value, string name, string description, bool selected)
    {
        sb.Append("<label class=\"opt-card\"><span class=\"opt-head\">")
            .Append("<input type=\"radio\" name=\"theme\" value=\"").Append(value).Append('"')
            .Append(selected ? " checked" : string.Empty).Append(">")
            .Append("<span class=\"opt-name\">").Append(name).Append("</span></span>")
            .Append("<span class=\"opt-desc\">").Append(description).Append("</span></label>");
    }
}
