using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Auth;

/// <summary>HTTP-Flow-Tests für die Admin-Token-Verwaltung (Erstellen, Listen, Widerrufen).</summary>
public sealed class AdminTokenTests
{
    /// <summary>Ein neues Token wird genau einmal im Klartext angezeigt; die DB
    /// speichert nur den Hash; das Token ist gültig; nach dem Widerruf (über die
    /// Bestätigungsseite) zeigt die Liste „widerrufen" und der Validator lehnt es ab.</summary>
    [Fact]
    public async Task AdminTokens_CreateShowsOnce_RevokeBlocks()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var admin = AuthTestClient.Create(factory);
        var seeder = new StatusServerDbSeeder(factory);
        var ct = TestContext.Current.CancellationToken;

        (await admin.RegisterFirstUserAsync("admin", "Geheim-123", ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        var list = await admin.RefreshAntiforgeryAsync("/admin/tokens", ct);
        list.Should().Contain("Noch keine Tokens vorhanden");

        // Ungültiges Label → Fehlermeldung in der Fehler-Box (nicht als Erfolg).
        var invalidLabelText = new string('x', RelayTokenService.MaxLabelLength + 1);
        var invalidLabel = await admin.PostFormAsync("/admin/tokens",
            [
                new KeyValuePair<string, string>("label", invalidLabelText),
                new KeyValuePair<string, string>("consumerKind", "SmartOrchestration"),
            ],
            cancellationToken: ct);
        var invalidHtml = await invalidLabel.Content.ReadAsStringAsync(ct);
        invalidHtml.Should().Contain("msg err");
        invalidHtml.Should().Contain("Label muss");
        invalidHtml.Should().Contain("value=\"SmartOrchestration\" selected");
        invalidHtml.Should().Contain("value=\"" + invalidLabelText + "\"");

        // Fehlende Consumer-Art → Validierungsfehler mit Kontext-Rendering, kein Token,
        // kein stiller Classic-Rückfall (Projektregel #586).
        var missingKind = await admin.PostFormAsync("/admin/tokens",
            [new KeyValuePair<string, string>("label", "Ohne-Art")], cancellationToken: ct);
        var missingKindHtml = await missingKind.Content.ReadAsStringAsync(ct);
        missingKindHtml.Should().Contain("msg err");
        missingKindHtml.Should().Contain("ausdrücklich");
        missingKindHtml.Should().Contain("value=\"Ohne-Art\"");
        (await seeder.CountRelayTokensAsync()).Should().Be(0);

        // Ungültige Consumer-Art → ebenfalls Validierungsfehler ohne Anlage.
        var invalidKind = await admin.PostFormAsync("/admin/tokens",
            [
                new KeyValuePair<string, string>("label", "Falsche-Art"),
                new KeyValuePair<string, string>("consumerKind", "Quatsch"),
            ], cancellationToken: ct);
        var invalidKindHtml = await invalidKind.Content.ReadAsStringAsync(ct);
        invalidKindHtml.Should().Contain("msg err");
        invalidKindHtml.Should().Contain("unbekannt");
        (await seeder.CountRelayTokensAsync()).Should().Be(0);

        // Erfolg → Redirect auf die Liste mit einmaligem ?created=-Schlüssel.
        var created = await admin.PostFormAsync("/admin/tokens",
            [
                new KeyValuePair<string, string>("label", "Instanz-A"),
                new KeyValuePair<string, string>("consumerKind", "Classic"),
            ], cancellationToken: ct);
        created.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var createdLocation = created.Headers.Location!.OriginalString;
        createdLocation.Should().StartWith("/admin/tokens?created=");
        var html = await admin.Http.GetStringAsync(createdLocation, ct);
        html.Should().Contain("nur jetzt");
        var plaintext = Regex.Match(html, "<code>(?<tok>[A-Za-z0-9_-]{40,50})</code>").Groups["tok"].Value;
        plaintext.Should().HaveLength(43);

        // DB enthält nur den Hash, niemals den Klartext.
        var entity = await seeder.GetRelayTokenAsync("Instanz-A");
        entity.Should().NotBeNull();
        entity!.TokenHash.Should().Be(RelayTokenService.HashToken(plaintext));
        entity.TokenHash.Should().NotBe(plaintext);
        entity.RevokedUtc.Should().BeNull();
        entity.ConsumerKind.Should().Be(ScmWorkOrderConsumerKind.Classic);
        (await seeder.IsRelayTokenValidAsync(plaintext)).Should().BeTrue();

        // Ein smartes Token wird über dasselbe Formular mit expliziter Consumer-Art
        // angelegt und in der Liste verständlich ausgewiesen.
        var smartCreated = await admin.PostFormAsync("/admin/tokens",
            [
                new KeyValuePair<string, string>("label", "Smart-Instanz"),
                new KeyValuePair<string, string>("consumerKind", "SmartOrchestration"),
            ], cancellationToken: ct);
        smartCreated.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await seeder.GetRelayTokenAsync("Smart-Instanz"))!.ConsumerKind.Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);
        var smartList = await admin.RefreshAntiforgeryAsync("/admin/tokens", ct);
        smartList.Should().Contain("Smarte Orchestrierung");

        // Refresh des ?created=-Links (F5): kein Klartext mehr, kein zweites Token —
        // nur der Hinweis, dass die Einmal-Anzeige verbraucht ist.
        var refreshed = await admin.Http.GetStringAsync(createdLocation, ct);
        refreshed.Should().NotContain(plaintext);
        refreshed.Should().Contain("nicht mehr abrufbar");
        (await seeder.CountRelayTokensAsync()).Should().Be(2);

        // Zweiter Aufruf der Liste: Klartext nicht mehr enthalten.
        var relisted = await admin.RefreshAntiforgeryAsync("/admin/tokens", ct);
        relisted.Should().NotContain(plaintext);

        // Widerruf läuft über die Bestätigungsseite (GET) + Bestätigungs-POST.
        var confirmHtml = await admin.Http.GetStringAsync($"/admin/tokens/{entity.Id}/revoke", ct);
        confirmHtml.Should().Contain("unwiderruflich");
        confirmHtml.Should().Contain("name=\"confirmRevoke\"");
        confirmHtml.Should().Contain($"action=\"/admin/tokens/{entity.Id}/revoke\"");
        admin.ExtractAntiforgery(confirmHtml, "Widerruf-Bestätigungsseite");

        // POST ohne Pflicht-Checkbox → die Bestätigungsseite wird direkt mit der
        // Fehlermeldung erneut gerendert (kein Redirect); das Token bleibt gültig.
        var unconfirmed = await admin.PostFormAsync($"/admin/tokens/{entity.Id}/revoke", cancellationToken: ct);
        var unconfirmedHtml = await unconfirmed.Content.ReadAsStringAsync(ct);
        unconfirmedHtml.Should().Contain("msg err");
        unconfirmedHtml.Should().Contain("markieren Sie dazu");
        unconfirmedHtml.Should().Contain("Instanz-A");
        (await seeder.IsRelayTokenValidAsync(plaintext)).Should().BeTrue();

        // POST mit Checkbox → Redirect; der Widerruf greift.
        var revoked = await admin.PostFormAsync($"/admin/tokens/{entity.Id}/revoke",
            [new KeyValuePair<string, string>("confirmRevoke", "true")], cancellationToken: ct);
        revoked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await seeder.GetRelayTokenAsync("Instanz-A"))!.RevokedUtc.Should().NotBeNull();
        (await seeder.IsRelayTokenValidAsync(plaintext)).Should().BeFalse();

        // Widerruf eines unbekannten Tokens (mit Checkbox) → Redirect mit
        // err-Schlüssel (PRG); die Zielseite zeigt die feste Fehlermeldung.
        var unknown = await admin.PostFormAsync("/admin/tokens/99999/revoke",
            [new KeyValuePair<string, string>("confirmRevoke", "true")], cancellationToken: ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.Redirect);
        unknown.Headers.Location!.OriginalString.Should().Be("/admin/tokens?err=token-not-found");
        var unknownPage = await admin.FollowRedirectAsync(unknown, ct);
        unknownPage.Should().Contain("msg err");
        unknownPage.Should().Contain("nicht gefunden");

        // Nachträgliche Consumer-Art-Änderung: Das Smart-Token wird über die
        // Bestätigungsseite (GET) + Pflichtbestätigung auf Classic umgehängt.
        var smart = await seeder.GetRelayTokenAsync("Smart-Instanz");
        smart.Should().NotBeNull();
        var kindConfirmHtml = await admin.Http.GetStringAsync($"/admin/tokens/{smart!.Id}/consumer-kind", ct);
        kindConfirmHtml.Should().Contain("Consumer-Art ändern");
        kindConfirmHtml.Should().Contain("Smarte Orchestrierung");
        kindConfirmHtml.Should().Contain("name=\"confirmChange\"");
        admin.ExtractAntiforgery(kindConfirmHtml, "Consumer-Art-Bestätigungsseite");

        // POST ohne Pflicht-Checkbox → Fehler-Rendering, keine Änderung.
        var unconfirmedKind = await admin.PostFormAsync($"/admin/tokens/{smart.Id}/consumer-kind",
            [new KeyValuePair<string, string>("consumerKind", "Classic")], cancellationToken: ct);
        var unconfirmedKindHtml = await unconfirmedKind.Content.ReadAsStringAsync(ct);
        unconfirmedKindHtml.Should().Contain("msg err");
        unconfirmedKindHtml.Should().Contain("markieren Sie dazu");
        (await seeder.GetRelayTokenAsync("Smart-Instanz"))!.ConsumerKind
            .Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);

        // POST ohne ausdrückliche Neuwahl → Validierungsfehler, keine Änderung.
        var missingNewKind = await admin.PostFormAsync($"/admin/tokens/{smart.Id}/consumer-kind",
            [new KeyValuePair<string, string>("confirmChange", "true")], cancellationToken: ct);
        var missingNewKindHtml = await missingNewKind.Content.ReadAsStringAsync(ct);
        missingNewKindHtml.Should().Contain("msg err");
        missingNewKindHtml.Should().Contain("ausdrücklich");
        (await seeder.GetRelayTokenAsync("Smart-Instanz"))!.ConsumerKind
            .Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);

        // POST mit Bestätigung und gültiger Art → Redirect, die Umhängung greift sofort.
        var changedKind = await admin.PostFormAsync($"/admin/tokens/{smart.Id}/consumer-kind",
            [
                new KeyValuePair<string, string>("consumerKind", "Classic"),
                new KeyValuePair<string, string>("confirmChange", "true"),
            ], cancellationToken: ct);
        changedKind.StatusCode.Should().Be(HttpStatusCode.Redirect);
        changedKind.Headers.Location!.OriginalString.Should().Be("/admin/tokens?msg=token-consumer-kind-changed");
        (await seeder.GetRelayTokenAsync("Smart-Instanz"))!.ConsumerKind
            .Should().Be(ScmWorkOrderConsumerKind.Classic);

        // U4: Das Umhängen auf die bereits eingestellte Art ist ein No-Op — die Meldung
        // benennt das ehrlich statt eine erfolgreiche Umhängung vorzutäuschen.
        var unchangedKind = await admin.PostFormAsync($"/admin/tokens/{smart.Id}/consumer-kind",
            [
                new KeyValuePair<string, string>("consumerKind", "Classic"),
                new KeyValuePair<string, string>("confirmChange", "true"),
            ], cancellationToken: ct);
        unchangedKind.StatusCode.Should().Be(HttpStatusCode.Redirect);
        unchangedKind.Headers.Location!.OriginalString.Should().Be("/admin/tokens?msg=token-consumer-kind-unchanged");
        var unchangedPage = await admin.FollowRedirectAsync(unchangedKind, ct);
        unchangedPage.Should().Contain("bereits aktiv");
        (await seeder.GetRelayTokenAsync("Smart-Instanz"))!.ConsumerKind
            .Should().Be(ScmWorkOrderConsumerKind.Classic);

        // Widerrufene Tokens können nicht mehr umgehängt werden — die Anfrage landet
        // als Fehler-Rendering der Token-Liste.
        var revokedKind = await admin.PostFormAsync($"/admin/tokens/{entity.Id}/consumer-kind",
            [
                new KeyValuePair<string, string>("consumerKind", "SmartOrchestration"),
                new KeyValuePair<string, string>("confirmChange", "true"),
            ], cancellationToken: ct);
        revokedKind.StatusCode.Should().Be(HttpStatusCode.Redirect);
        revokedKind.Headers.Location!.OriginalString.Should().Be("/admin/tokens?err=token-not-found");
    }
}
