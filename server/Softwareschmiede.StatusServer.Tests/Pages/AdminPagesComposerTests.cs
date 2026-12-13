using FluentAssertions;
using msTools.Updater;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Tests.Pages;

/// <summary>Tests für <see cref="AdminPagesComposer"/> (Benutzer-, Token- und Einstellungslisten).</summary>
public sealed class AdminPagesComposerTests
{
    private static PageUserContext Admin(ThemePreference theme = ThemePreference.Auto)
        => new("admin", IsAdmin: true, "token-value", "__RequestVerificationToken", theme);

    /// <summary>Die Benutzerliste zeigt Namen, Stufe, Status-Pill und Aktionsformulare;
    /// der letzte aktive Admin erhält deaktivierte Buttons.</summary>
    [Fact]
    public void RenderUserList_ShowsRowsActionsAndLastAdminHint()
    {
        var users = new List<UserAdminListItem>
        {
            new("id-1", "admin", StatusRoles.Administration, false, null, false, IsLastActiveAdmin: true),
            new("id-2", "watcher", StatusRoles.Ueberwacher, false, null, false, IsLastActiveAdmin: false),
            new("id-3", "locked", StatusRoles.Ueberwacher, false,
                new DateTimeOffset(2026, 1, 1, 13, 0, 0, TimeSpan.Zero), IsLockedOut: true, IsLastActiveAdmin: false),
            new("id-4", "ghost", StatusRoles.Ueberwacher, true, null, false, IsLastActiveAdmin: false),
        };

        var html = AdminPagesComposer.RenderUserList(Admin(), users);

        html.Should().Contain("admin");
        html.Should().Contain("watcher");
        html.Should().Contain("letzter Admin");
        html.Should().Contain("gesperrt bis 01.01.2026 13:00 UTC");
        html.Should().Contain("deaktiviert");
        html.Should().Contain("aktiv");
        html.Should().Contain("action=\"/admin/users\"");
        html.Should().Contain("action=\"/admin/users/id-2/role\"");
        html.Should().Contain("action=\"/admin/users/id-2/deactivate\"");
        html.Should().Contain("action=\"/admin/users/id-3/unlock\"");
        // Löschen führt über die GET-Bestätigungsseite (Link, kein Direkt-POST).
        html.Should().Contain("href=\"/admin/users/id-2/delete\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"token-value\"");
        // Kennzahlen-Zeile und Rollen-Badges im neuen Design.
        html.Should().Contain("class=\"count-chip\"");
        html.Should().Contain("registriert");
        html.Should().Contain("class=\"role-chip admin\"");
        html.Should().Contain("class=\"role-chip watcher\"");
        // Das Anlegefeld kommuniziert den erlaubten Benutzername-Zeichensatz.
        html.Should().Contain("Erlaubte Zeichen");
        html.Should().Contain("pattern=\"[a-zA-Z0-9._@+-]+\"");
        // Stufe-Auswahl läuft über Optionskarten (Radio, kein Select mehr).
        html.Should().Contain("class=\"opt-card\"");
        html.Should().Contain("name=\"role\" value=\"Ueberwacher\" checked");
        html.Should().Contain("name=\"role\" value=\"Administration\"");
        html.Should().NotContain("<select name=\"role\"");
        // Stufe zeigt den deutschen Anzeigenamen, nicht den internen Schlüssel
        // (das Ü wird im Rollen-Chip HTML-encodiert ausgegeben).
        html.Should().Contain(">&#220;berwacher<");
        html.Should().NotContain(">Ueberwacher<");
        // Geschützte Buttons des letzten Admins sind disabled.
        html.Should().MatchRegex("disabled[^>]*>Zu Überwacher herabstufen");
        html.Should().MatchRegex("disabled[^>]*>Löschen");
    }

    /// <summary>Admin-Seiten übernehmen die Theme-Einstellung des Benutzerkontexts
    /// ins <c>data-theme</c>-Attribut des <c>&lt;html&gt;</c>-Tags.</summary>
    [Fact]
    public void RenderUserList_AdminTheme_SetsDataTheme()
    {
        var html = AdminPagesComposer.RenderUserList(Admin(ThemePreference.Dark), []);

        html.Should().Contain("<html lang=\"de\" data-theme=\"dark\">");
    }

    /// <summary>Die Token-Liste zeigt gültige und widerrufene Einträge; ein frisch
    /// erzeugter Klartext wird einmalig im Hinweisblock angezeigt.</summary>
    [Fact]
    public void RenderTokenList_ShowsRowsAndOneTimePlaintext()
    {
        var tokens = new List<RelayToken>
        {
            new() { Id = 1, Label = "Instanz-A", TokenHash = "hash-a", CreatedUtc = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero) },
            new() { Id = 2, Label = "Instanz-B", TokenHash = "hash-b", ConsumerKind = ScmWorkOrderConsumerKind.SmartOrchestration, CreatedUtc = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero), RevokedUtc = new DateTimeOffset(2026, 1, 3, 10, 0, 0, TimeSpan.Zero) },
        };

        var html = AdminPagesComposer.RenderTokenList(Admin(), tokens, createdToken: "klartext-xyz");

        html.Should().Contain("nur jetzt");
        html.Should().Contain("klartext-xyz");
        html.Should().Contain("Instanz-A");
        html.Should().Contain("Klassische Überwachung");
        html.Should().Contain("Smarte Orchestrierung");
        html.Should().Contain("name=\"consumerKind\"");
        html.Should().Contain("value=\"Classic\"");
        html.Should().Contain("value=\"SmartOrchestration\"");
        html.Should().Contain("gültig");
        html.Should().Contain("widerrufen 03.01.2026 10:00 UTC");
        // Widerruf führt über die GET-Bestätigungsseite (Link, kein Direkt-POST).
        html.Should().Contain("href=\"/admin/tokens/1/revoke\"");
        html.Should().NotContain("action=\"/admin/tokens/1/revoke\"");
        html.Should().Contain("action=\"/admin/tokens\"");
    }

    /// <summary>Fehlermeldungen der Token-Seite werden in der Fehler-Box (msg err)
    /// gerendert — nicht als grüne Erfolgsmeldung.</summary>
    [Fact]
    public void RenderTokenList_ErrorMessage_UsesErrorBox()
    {
        var html = AdminPagesComposer.RenderTokenList(Admin(), [], "Das Token wurde nicht gefunden.", isError: true);

        html.Should().Contain("class=\"msg err\"");
        html.Should().Contain("Das Token wurde nicht gefunden.");
    }

    /// <summary>Ohne Tokens wird der geführte Leerzustand gerendert: Erklärkarte
    /// mit /relay-Hinweis und Tipps neben dem Anlege-Formular.</summary>
    [Fact]
    public void RenderTokenList_Empty_ShowsGuidedEmptyState()
    {
        var html = AdminPagesComposer.RenderTokenList(Admin(), []);

        html.Should().Contain("Noch keine Tokens vorhanden");
        html.Should().Contain("class=\"duo\"");
        html.Should().Contain("/relay");
        html.Should().Contain("HTTP 401");
        html.Should().Contain("class=\"tips\"");
        html.Should().Contain("action=\"/admin/tokens\"");
    }

    /// <summary>Die Einstellungsseite zeigt den aktuellen Wert mit den Bereichsgrenzen
    /// sowie die Sitzungs-Status-Pill im Kartenkopf.</summary>
    [Fact]
    public void RenderSettings_ShowsCurrentValueAndRange()
    {
        var html = AdminPagesComposer.RenderSettings(Admin(), 120, DefaultUpdateSettings(), DefaultUpdateStatus());

        html.Should().Contain("action=\"/admin/settings/session-duration\"");
        html.Should().Contain("value=\"120\"");
        html.Should().Contain("5");
        html.Should().Contain("43200");
        html.Should().Contain("Aktiv · 120 Min");
    }

    /// <summary>Die Update-Sektion zeigt Status, Kanal-/Modus-Auswahl,
    /// Installationsuhrzeit und die manuellen Update-Aktionen.</summary>
    [Fact]
    public void RenderSettings_ShowsUpdateSection()
    {
        var settings = new StatusServerUpdateSettings(
            StatusServerUpdateChannel.ReleaseCandidate,
            StatusServerAutomationMode.CheckAndInstall,
            new TimeOnly(3, 30));
        var status = new StatusServerUpdateStatus(
            "1.2.3", "9.9.9", AutoUpdateState.ReadyToInstall,
            new DateTimeOffset(2026, 2, 1, 4, 0, 0, TimeSpan.Zero),
            null, IsLocked: false, IsLockStale: false, "updates/update.log");

        var html = AdminPagesComposer.RenderSettings(Admin(), 120, settings, status);

        html.Should().Contain("<h2>Updates</h2>");
        html.Should().Contain("Installierte Version");
        html.Should().Contain("1.2.3");
        html.Should().Contain("9.9.9");
        html.Should().Contain("Bereit zur Installation");
        // Der Zeitpunkt wird als LocalDateTime gerendert — erwartet in lokaler Zeitzone.
        html.Should().Contain(status.LastCheckedAt!.Value.LocalDateTime.ToString("dd.MM.yyyy HH:mm"));
        html.Should().Contain("action=\"/admin/settings/update\"");
        html.Should().Contain("<option value=\"prerelease\" selected>");
        html.Should().Contain("<option value=\"install\" selected>");
        html.Should().Contain("value=\"03:30\"");
        html.Should().Contain("action=\"/admin/settings/update/check\"");
        html.Should().Contain("action=\"/admin/settings/update/install\"");
        html.Should().Contain("Downtime bestätigen");
        // Das Skript-Protokoll wird als Pfad in der Statustabelle angezeigt.
        html.Should().Contain("Update-Protokoll");
        html.Should().Contain("updates/update.log");
        // Ohne verwaisten Lock gibt es kein Reset-Formular.
        html.Should().NotContain("/admin/settings/update/lock-reset");
    }

    /// <summary>Ein verwaister Lock blendet die Warnkarte mit Reset-Formular ein;
    /// ein Fehler wird in der Fehler-Box der Update-Karte angezeigt.</summary>
    [Fact]
    public void RenderSettings_StaleLockAndError_ShowsWarnCardResetFormAndErrorBox()
    {
        var status = new StatusServerUpdateStatus(
            "1.2.3", null, AutoUpdateState.Failed, null,
            "Quelle nicht erreichbar", IsLocked: true, IsLockStale: true, null);

        var html = AdminPagesComposer.RenderSettings(Admin(), 120, DefaultUpdateSettings(), status);

        html.Should().Contain("action=\"/admin/settings/update/lock-reset\"");
        html.Should().Contain("Update-Sperre zurücksetzen");
        html.Should().Contain("class=\"warn-card\"");
        html.Should().Contain("verwaist");
        html.Should().Contain("class=\"msg err\"");
        html.Should().Contain("Quelle nicht erreichbar");
        html.Should().Contain("Fehlgeschlagen");
    }

    /// <summary>Die Ergebnisseite nach dem Installationsanlauf erklärt den Neustart
    /// und verweist auf das Update-Protokoll — der Pfad kommt als Parameter
    /// (konfigurierbares <c>Update:WorkingDirectory</c>), nicht als Literal.
    /// Die Seite ist statisch: kein Redirect/meta refresh, kein Versions-Sprung.</summary>
    [Fact]
    public void RenderUpdateInstallStarted_ExplainsRestart()
    {
        var html = AdminPagesComposer.RenderUpdateInstallStarted(Admin(), "custom-workdir/update.log");

        html.Should().Contain("class=\"status-card\"");
        html.Should().Contain("done-icon");
        html.Should().Contain("Update wird installiert");
        html.Should().Contain("startet neu");
        html.Should().Contain("custom-workdir/update.log");
        html.Should().NotContain("updates/update.log");
        html.Should().Contain("href=\"/admin/settings\"");
        html.Should().NotContain("<meta http-equiv=\"refresh\"");
    }

    private static StatusServerUpdateSettings DefaultUpdateSettings()
        => new(StatusServerUpdateChannel.Stable, StatusServerAutomationMode.Off,
            ServerSettingsService.DefaultUpdateInstallTime);

    private static StatusServerUpdateStatus DefaultUpdateStatus()
        => new("1.2.3", null, AutoUpdateState.Idle, null, null,
            IsLocked: false, IsLockStale: false, null);

    /// <summary>Meldungen werden escaped; Admin-Navigation ist für Admins sichtbar.</summary>
    [Fact]
    public void RenderUserList_MessageEncoded_AndAdminNavVisible()
    {
        var html = AdminPagesComposer.RenderUserList(Admin(), [], "Fehler <i>x</i>", isError: true);

        html.Should().Contain("Fehler &lt;i&gt;x&lt;/i&gt;");
        html.Should().Contain("href=\"/admin/users\"");
        html.Should().Contain("href=\"/admin/tokens\"");
        html.Should().Contain("href=\"/admin/settings\"");
    }

    /// <summary>Admin-Seiten tragen die Administration-Kontextzeile
    /// (Breadcrumb) im Seitenkopf.</summary>
    [Fact]
    public void RenderUserList_ShowsAdministrationCrumb()
    {
        var html = AdminPagesComposer.RenderUserList(Admin(), []);

        html.Should().Contain("class=\"crumb\">Administration</div>");
        html.Should().Contain("<div class=\"page-head\">");
    }

    /// <summary>Die Lösch-Bestätigungsseite zeigt die Danger-Card mit Ziel-Profil,
    /// Konsequenz, POST-Formular (mit Antiforgery-Token), Abbrechen-Rückweg und
    /// der Deaktivieren-Alternative.</summary>
    [Fact]
    public void RenderUserDeleteConfirm_ShowsTargetConsequenceAndForm()
    {
        var target = new UserAdminListItem("id-9", "watcher", StatusRoles.Ueberwacher,
            false, null, false, IsLastActiveAdmin: false);

        var html = AdminPagesComposer.RenderUserDeleteConfirm(Admin(), target);

        html.Should().Contain("class=\"danger-card\"");
        html.Should().Contain("watcher");
        html.Should().Contain("class=\"role-chip watcher\"");
        html.Should().Contain("unwiderruflich");
        html.Should().Contain("action=\"/admin/users/id-9/delete\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"token-value\"");
        html.Should().Contain("Abbrechen");
        // Alternative „stattdessen deaktivieren" (nur für aktive, nicht letzte Admins).
        html.Should().Contain("Stattdessen deaktivieren");
        html.Should().Contain("action=\"/admin/users/id-9/deactivate\"");
    }

    /// <summary>Für den letzten aktiven Admin wird die Deaktivieren-Alternative
    /// nicht angeboten und der Server-seitige Schutz erklärt.</summary>
    [Fact]
    public void RenderUserDeleteConfirm_LastAdmin_HidesDeactivateAlternative()
    {
        var target = new UserAdminListItem("id-1", "admin", StatusRoles.Administration,
            false, null, false, IsLastActiveAdmin: true);

        var html = AdminPagesComposer.RenderUserDeleteConfirm(Admin(), target);

        html.Should().Contain("letzte aktive");
        html.Should().NotContain("Stattdessen deaktivieren");
    }

    /// <summary>Ein bereits deaktiviertes Konto bietet die Alternative ebenfalls
    /// nicht mehr an.</summary>
    [Fact]
    public void RenderUserDeleteConfirm_Deactivated_HidesDeactivateAlternative()
    {
        var target = new UserAdminListItem("id-5", "ghost", StatusRoles.Ueberwacher,
            true, null, false, IsLastActiveAdmin: false);

        var html = AdminPagesComposer.RenderUserDeleteConfirm(Admin(), target);

        html.Should().NotContain("Stattdessen deaktivieren");
    }

    /// <summary>Die Widerruf-Bestätigungsseite zeigt die Danger-Card mit
    /// Token-Metadaten, Konsequenz (HTTP 401), Pflicht-Checkbox
    /// <c>confirmRevoke</c>, POST-Formular und Abbrechen-Rückweg.</summary>
    [Fact]
    public void RenderTokenRevokeConfirm_ShowsLabelConsequenceAndForm()
    {
        var token = new RelayToken { Id = 7, Label = "Instanz-X", TokenHash = "h" };

        var html = AdminPagesComposer.RenderTokenRevokeConfirm(Admin(), token);

        html.Should().Contain("class=\"danger-card\"");
        html.Should().Contain("Instanz-X");
        html.Should().Contain("unwiderruflich");
        html.Should().Contain("HTTP 401");
        html.Should().Contain("name=\"confirmRevoke\" value=\"true\" required");
        html.Should().Contain("action=\"/admin/tokens/7/revoke\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"token-value\"");
        html.Should().Contain("Abbrechen");
    }

    /// <summary>Eine Fehlermeldung (z. B. fehlende Checkbox-Bestätigung) wird in
    /// der Fehler-Box der Widerruf-Karte gerendert.</summary>
    [Fact]
    public void RenderTokenRevokeConfirm_ErrorMessage_UsesErrorBox()
    {
        var token = new RelayToken { Id = 7, Label = "Instanz-X", TokenHash = "h" };

        var html = AdminPagesComposer.RenderTokenRevokeConfirm(Admin(), token,
            "Bestätigung fehlt", isError: true);

        html.Should().Contain("class=\"msg err\"");
        html.Should().Contain("Best&#228;tigung fehlt");
    }
}
