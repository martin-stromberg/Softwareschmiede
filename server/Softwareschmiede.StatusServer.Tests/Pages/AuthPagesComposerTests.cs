using FluentAssertions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Pages;

namespace Softwareschmiede.StatusServer.Tests.Pages;

/// <summary>Tests für <see cref="AuthPagesComposer"/> (Login-, Registrierungs-,
/// Profil- und Access-Denied-Seiten).</summary>
public sealed class AuthPagesComposerTests
{
    private static PageUserContext User(bool isAdmin = true, ThemePreference theme = ThemePreference.Auto)
        => new("tester", isAdmin, "token-value", "__RequestVerificationToken", theme);

    /// <summary>Die Registrierungsseite enthält das Formular mit allen Feldern
    /// inkl. Antiforgery-Hidden-Feld.</summary>
    [Fact]
    public void RenderRegister_ContainsFormAndToken()
    {
        var html = AuthPagesComposer.RenderRegister("__RequestVerificationToken", "tok-1");

        html.Should().Contain("action=\"/register\"");
        html.Should().Contain("name=\"username\"");
        html.Should().Contain("name=\"password\"");
        html.Should().Contain("name=\"confirmPassword\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"tok-1\"");
    }

    /// <summary>Das Benutzername-Feld der Registrierung kommuniziert den erlaubten
    /// Zeichensatz (Hinweistext + pattern/title) — keine Umlaute/Leerzeichen.</summary>
    [Fact]
    public void RenderRegister_ShowsUserNameRules()
    {
        var html = AuthPagesComposer.RenderRegister("__RequestVerificationToken", "tok-1");

        html.Should().Contain("Erlaubte Zeichen");
        html.Should().Contain("-._@+");
        html.Should().Contain("pattern=\"[a-zA-Z0-9._@+-]+\"");
    }

    /// <summary>Eine Fehlermeldung auf der Registrierungsseite wird HTML-escaped gerendert.</summary>
    [Fact]
    public void RenderRegister_Error_IsEncoded()
    {
        var html = AuthPagesComposer.RenderRegister("f", "t", "Fehler <b>x</b>");

        html.Should().Contain("Fehler &lt;b&gt;x&lt;/b&gt;");
        html.Should().NotContain("Fehler <b>x</b>");
    }

    /// <summary>Die Login-Seite enthält Benutzername/Passwort und das Antiforgery-Feld.</summary>
    [Fact]
    public void RenderLogin_ContainsFormAndToken()
    {
        var html = AuthPagesComposer.RenderLogin("__RequestVerificationToken", "tok-2");

        html.Should().Contain("action=\"/login\"");
        html.Should().Contain("name=\"username\"");
        html.Should().Contain("name=\"password\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"tok-2\"");
        html.Should().NotContain("confirmPassword");
    }

    /// <summary>Eine Fehlermeldung auf der Login-Seite wird angezeigt.</summary>
    [Fact]
    public void RenderLogin_Error_IsShown()
    {
        var html = AuthPagesComposer.RenderLogin("f", "t", "Benutzername oder Passwort ist falsch.");

        html.Should().Contain("Benutzername oder Passwort ist falsch.");
    }

    /// <summary>Die Login-Seite ist eine zentrierte Karte mit Produkt-Signet
    /// (Brand-Block) und ohne Registrierungs-Link — die Registrierung ist
    /// nach der Ersteinrichtung dauerhaft geschlossen.</summary>
    [Fact]
    public void RenderLogin_CenteredCardWithSignet_NoRegisterLink()
    {
        var html = AuthPagesComposer.RenderLogin("__RequestVerificationToken", "tok-2");

        html.Should().Contain("class=\"auth-wrap\"");
        html.Should().Contain("class=\"brand\"");
        html.Should().Contain("class=\"signet-mark\"");
        html.Should().Contain("brand-title\">Softwareschmiede Status</div>");
        html.Should().Contain("class=\"auth-card\"");
        html.Should().NotContain("/register");
    }

    /// <summary>Die Registrierungsseite ist eine Ersteinrichtungs-Karte mit
    /// Hinweis-Block zum einmaligen Initialvorgang.</summary>
    [Fact]
    public void RenderRegister_SetupCardWithHintBlock()
    {
        var html = AuthPagesComposer.RenderRegister("__RequestVerificationToken", "tok-1");

        html.Should().Contain("class=\"auth-card\"");
        html.Should().Contain("<h1>Ersteinrichtung</h1>");
        html.Should().Contain("class=\"note\"");
        html.Should().Contain("Einmaliger Initialvorgang");
        html.Should().Contain("<html lang=\"de\" data-theme=\"auto\">");
    }

    /// <summary>Die Profilseite zeigt Benutzername/Stufe und das Passwort-Formular.</summary>
    [Fact]
    public void RenderProfile_ContainsUserAndPasswordForm()
    {
        var html = AuthPagesComposer.RenderProfile(User());

        html.Should().Contain("tester");
        html.Should().Contain("action=\"/profile/theme\"");
        html.Should().Contain("action=\"/profile/password\"");
        html.Should().Contain("name=\"currentPassword\"");
        html.Should().Contain("name=\"newPassword\"");
        html.Should().Contain("name=\"confirmPassword\"");
        html.Should().Contain("action=\"/logout\"");
    }

    /// <summary>Die Farbschema-Sektion enthält die Theme-Auswahl als drei
    /// radio-basierte Optionskarten (JS-frei), der aktuelle Wert ist
    /// vorselektiert, das POST-Formular trägt das Antiforgery-Feld und den
    /// unveränderten Feldnamen <c>theme</c>.</summary>
    [Fact]
    public void RenderProfile_ShowsThemeOptionCardsWithCurrentValue()
    {
        var html = AuthPagesComposer.RenderProfile(User(theme: ThemePreference.Dark));

        html.Should().Contain("action=\"/profile/theme\"");
        html.Should().Contain("class=\"opt-grid\"");
        html.Should().Contain("<input type=\"radio\" name=\"theme\" value=\"auto\">");
        html.Should().Contain("<input type=\"radio\" name=\"theme\" value=\"light\">");
        html.Should().Contain("<input type=\"radio\" name=\"theme\" value=\"dark\" checked>");
        html.Should().NotContain("<select name=\"theme\">");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"token-value\"");
    }

    /// <summary>Jede Theme-Optionskarte ist eine <c>label.opt-card</c> mit
    /// Optionsnamen und Kurzbeschreibung — anklickbar ohne JavaScript.</summary>
    [Fact]
    public void RenderProfile_ThemeOptionCards_HaveLabelsAndDescriptions()
    {
        var html = AuthPagesComposer.RenderProfile(User(theme: ThemePreference.Light));

        html.Should().Contain("class=\"opt-card\"");
        html.Should().Contain("class=\"opt-name\">Automatisch</span>");
        html.Should().Contain("class=\"opt-name\">Hell</span>");
        html.Should().Contain("class=\"opt-name\">Dunkel</span>");
        html.Should().Contain("class=\"opt-desc\"");
        html.Should().Contain("value=\"light\" checked>");
    }

    /// <summary>Die Profilseite gliedert sich in die drei Karten
    /// Kontoinformation, Farbschema und Passwort ändern — ohne Felder ohne
    /// Datenquelle (kein Erstellt-/Anmeldedatum, kein 2FA).</summary>
    [Fact]
    public void RenderProfile_HasAccountThemeAndPasswordCards()
    {
        var html = AuthPagesComposer.RenderProfile(User());

        html.Should().Contain("<h2>Kontoinformation</h2>");
        html.Should().Contain("<h2>Farbschema</h2>");
        html.Should().Contain("<h2>Passwort ändern</h2>");
        html.Should().Contain("class=\"kv-grid\"");
        html.Should().NotContain("Erstellt");
        html.Should().NotContain("Letzte Anmeldung");
        html.Should().NotContain("2FA");
    }

    /// <summary>Ein Benutzer mit Dark-Einstellung erhält <c>data-theme="dark"</c>
    /// am <c>&lt;html&gt;</c>-Tag der Profilseite.</summary>
    [Fact]
    public void RenderProfile_DarkTheme_SetsDataThemeAttribute()
    {
        var html = AuthPagesComposer.RenderProfile(User(theme: ThemePreference.Dark));

        html.Should().Contain("<html lang=\"de\" data-theme=\"dark\">");
    }

    /// <summary>Anonyme Seiten (hier: Login) rendern immer mit
    /// <c>data-theme="auto"</c> — das System-Schema des Betrachters entscheidet.</summary>
    [Fact]
    public void RenderLogin_Anonymous_RendersAutoTheme()
    {
        var html = AuthPagesComposer.RenderLogin("__RequestVerificationToken", "tok-2");

        html.Should().Contain("<html lang=\"de\" data-theme=\"auto\">");
    }

    /// <summary>Die anonyme Login-Seite trägt zwar die Shell-Kopfzeile mit
    /// Signet, aber ohne Navigation, Benutzer-Block und Abmelden-Formular.</summary>
    [Fact]
    public void RenderLogin_Anonymous_ShellHasSignetOnly()
    {
        var html = AuthPagesComposer.RenderLogin("__RequestVerificationToken", "tok-2");

        html.Should().Contain("<header class=\"shell\">");
        html.Should().Contain("signet-name\">Softwareschmiede Status</span>");
        html.Should().NotContain("<nav class=\"shell-nav\"");
        html.Should().NotContain("class=\"shell-user\"");
        html.Should().NotContain("action=\"/logout\"");
    }

    /// <summary>Die Profilseite zeigt die Stufe als Rollen-Badge mit deutschem
    /// Anzeigenamen, nicht den internen Rollen-Schlüssel.</summary>
    [Fact]
    public void RenderProfile_Watcher_ShowsDisplayName()
    {
        var html = AuthPagesComposer.RenderProfile(User(isAdmin: false));

        // Das Ü wird HTML-encodiert ausgegeben.
        html.Should().Contain("class=\"role-chip watcher\">&#220;berwacher</span>");
        html.Should().NotContain(">Ueberwacher<");
    }

    /// <summary>Die Access-Denied-Seite nennt den Grund als zentrierte
    /// 403-Fehlerkarte und verlinkt zur Status-Übersicht.</summary>
    [Fact]
    public void RenderAccessDenied_ContainsReasonAndLink()
    {
        var html = AuthPagesComposer.RenderAccessDenied(User(isAdmin: false));

        html.Should().Contain("Zugriff verweigert");
        html.Should().Contain("class=\"error-card\"");
        html.Should().Contain("err-num\">403</span>");
        html.Should().Contain("href=\"/\"");
    }

    /// <summary>Bei angemeldetem Benutzer enthält die Access-Denied-Seite die
    /// Sicherheitsdiagnose-Karte mit Benutzername, aktueller Berechtigung und
    /// erforderlicher Rolle.</summary>
    [Fact]
    public void RenderAccessDenied_WithUser_ShowsDiagnosticsCard()
    {
        var html = AuthPagesComposer.RenderAccessDenied(User(isAdmin: false));

        html.Should().Contain("Sicherheitsdiagnose");
        html.Should().Contain("Angemeldeter Benutzer:");
        html.Should().Contain("diag-value\">tester</span>");
        html.Should().Contain("Aktuelle Berechtigung:");
        html.Should().Contain("class=\"role-chip watcher\">&#220;berwacher</span>");
        html.Should().Contain("Erforderliche Rolle:");
        html.Should().Contain("diag-pill\">Administration</span>");
    }

    /// <summary>Die anonyme Access-Denied-Variante zeigt keine
    /// benutzerbezogenen Felder, keine Navigation und bleibt bei
    /// <c>data-theme="auto"</c>.</summary>
    [Fact]
    public void RenderAccessDenied_Anonymous_OmitsDiagnostics()
    {
        var html = AuthPagesComposer.RenderAccessDenied();

        html.Should().Contain("Zugriff verweigert");
        // '>...<'-Begrenzung: der CSS-Kommentar „Sicherheitsdiagnose-Block"
        // enthält das Wort ebenfalls — geprüft wird das Fehlen des Markups.
        html.Should().NotContain(">Sicherheitsdiagnose<");
        html.Should().NotContain("Angemeldeter Benutzer");
        html.Should().Contain("<html lang=\"de\" data-theme=\"auto\">");
        html.Should().NotContain("<nav class=\"shell-nav\"");
    }

    /// <summary>Die Access-Denied-Seite eines Überwachers zeigt die Shell mit
    /// Watcher-Rollen-Badge, aber ohne Administration-Gruppe oder Admin-Links.</summary>
    [Fact]
    public void RenderAccessDenied_Watcher_ShowsShellWithoutAdminLinks()
    {
        var html = AuthPagesComposer.RenderAccessDenied(User(isAdmin: false));

        html.Should().Contain("<header class=\"shell\">");
        html.Should().Contain("class=\"role-chip watcher\"");
        html.Should().NotContain("/admin/users");
        html.Should().NotContain("class=\"nav-group\"");
    }

    /// <summary>Die Fehlerseite für abgelaufene Formulare ist eine zentrierte
    /// Erklärungskarte mit Ursachen-Hinweis und Aktions-Links
    /// (Status-Übersicht, Anmeldung) — anonym ohne Navigation.</summary>
    [Fact]
    public void RenderFormExpired_ContainsReasonAndLink()
    {
        var html = AuthPagesComposer.RenderFormExpired();

        html.Should().Contain("class=\"error-card\"");
        html.Should().Contain("abgelaufen");
        html.Should().Contain("Häufige Ursache");
        html.Should().Contain("neu");
        html.Should().Contain("class=\"actions\"");
        html.Should().Contain("href=\"/\"");
        html.Should().Contain("href=\"/login\"");
        html.Should().Contain("<html lang=\"de\" data-theme=\"auto\">");
        html.Should().NotContain("<nav class=\"shell-nav\"");
    }
}
