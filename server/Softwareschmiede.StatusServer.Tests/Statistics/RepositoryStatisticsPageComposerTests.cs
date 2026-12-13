using FluentAssertions;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Statistics.Calculation;
using Softwareschmiede.StatusServer.Statistics.Svg;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Unit-Tests der SVG-Renderer (Zugänglichkeit, leere Daten, Textlegenden)
/// und des Seitenkomponisten (Fortschritt, Fehler, HTML-Escaping).</summary>
public sealed class RepositoryStatisticsPageComposerTests
{
    private static RepositoryStatisticsSnapshotViewModel Snapshot(
        IReadOnlyList<RepositoryStatisticsMonthlyCalculationPoint>? monthly = null) =>
        new(
            ComputedUtc: new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero),
            DataThroughUtc: new DateTimeOffset(2026, 1, 15, 9, 59, 0, TimeSpan.Zero),
            IsStale: false,
            OpenIssuesCount: 5,
            ClosedIssuesCount: 42,
            AverageResolutionTime: TimeSpan.FromDays(2),
            MedianResolutionTime: TimeSpan.FromDays(1),
            Age0To7Count: 2,
            Age8To30Count: 1,
            Age31To90Count: 1,
            AgeOver90Count: 1,
            TrendState: RepositoryStatisticsTrendState.Shrinking,
            TrendDelta: -3,
            TrendThreshold: 5,
            TrendUsesShortHistory: false,
            HistoryDays: 30,
            MonthlyPoints: monthly ?? [],
            BacklogPoints: []);

    private static RepositoryStatisticsPageViewModel Model(
        string fullName = "octo/demo",
        string? syncStatus = "Succeeded",
        string? lastError = null,
        RepositoryStatisticsSnapshotViewModel? snapshot = null) =>
        new(
            RepositoryId: 42,
            FullName: fullName,
            HtmlUrl: "https://github.com/octo/demo",
            SourceLabels: ["Konfiguration"],
            LastSeenUtc: null,
            SyncStatus: syncStatus,
            Stage: null,
            ScanActive: false,
            ScanStartedUtc: null,
            ProcessedPages: 0,
            ProcessedIssueCount: 0,
            SkippedPullRequestCount: 0,
            DeletionCandidateCount: 0,
            DeletionVerifiedCount: 0,
            NextRetryUtc: null,
            LastError: lastError,
            LastErrorUtc: null,
            LastSuccessUtc: null,
            Snapshot: snapshot,
            StatusMessage: null,
            StatusMessageKey: null);

    private static RepositoryStatisticsPageComposer CreateComposer() =>
        new(TimeProvider.System);

    /// <summary>AktivitaetsSvg EnthaeltRollenUndAriaLabel.</summary>
    [Fact]
    public void AktivitaetsSvg_EnthaeltRollenAriaUndTextlegende()
    {
        var monthly = Enumerable.Range(1, 12).Select(m => new RepositoryStatisticsMonthlyCalculationPoint
        {
            MonthKey = $"2025-{m:00}",
            NewIssuesCount = m,
            ClosedIssuesCount = 12 - m,
            BacklogEnd = m * 2,
            IsCurrentMonth = m == 12,
        }).ToList();

        var svg = IssueActivityChartRenderer.Render(monthly, "activity-title");

        svg.Should().Contain("role=\"img\"");
        svg.Should().Contain("aria-labelledby=\"activity-title\"");
        svg.Should().Contain("<title");
        svg.Should().Contain("laufender Monat");
        svg.Should().NotContain("<script", "SVGs dürfen keine Skripte enthalten");
    }

    /// <summary>AktivitaetsSvg LeereDatenRendernHinweistext.</summary>
    [Fact]
    public void AktivitaetsSvg_LeereDatenRendernHinweistext()
    {
        var svg = IssueActivityChartRenderer.Render([], "t");
        svg.Should().Contain("Keine Monatsdaten");
    }

    /// <summary>AltersSvg VierDiskreteBalkenMitLabels.</summary>
    [Fact]
    public void AltersSvg_VierDiskreteBalkenMitLabelsUndLeerfall()
    {
        var svg = AgeDistributionChartRenderer.Render(3, 2, 1, 4, "age-title");
        svg.Should().Contain("role=\"img\"");
        svg.Should().Contain("0–7 Tage");
        svg.Should().Contain("8–30 Tage");
        svg.Should().Contain("31–90 Tage");
        (svg.Contains("über 90 Tage") || svg.Contains("&#252;ber 90 Tage")).Should().BeTrue("die Altersklasse muss als Textlabel sichtbar sein");

        var empty = AgeDistributionChartRenderer.Render(0, 0, 0, 0, "age-empty");
        empty.Should().Contain("Keine offenen Issues");
    }

    /// <summary>Seite FortschrittszustandZeigtFortschrittsdaten.</summary>
    [Fact]
    public void Seite_FortschrittZeigtSchrittUndZaehler()
    {
        var model = Model(syncStatus: "Running") with
        {
            ScanActive = true,
            Stage = "ListIssues",
            ProcessedPages = 3,
            ProcessedIssueCount = 250,
            SkippedPullRequestCount = 12,
        };
        var html = CreateComposer().Render(model, null);

        html.Should().Contain("ListIssues");
        html.Should().Contain("250");
        html.Should().Contain("12");
    }

    /// <summary>Seite FehlerzustandZeigtFehlermeldung.</summary>
    [Fact]
    public void Seite_FehlerzustandZeigtFehlerUndRetryHinweis()
    {
        var model = Model(lastError: "AuthenticationFailed") with
        {
            NextRetryUtc = new DateTimeOffset(2026, 1, 15, 13, 0, 0, TimeSpan.Zero),
        };
        var html = CreateComposer().Render(model, null);

        html.Should().Contain("AuthenticationFailed");
    }

    /// <summary>Seite EscapedHtmlImRepositorynamen.</summary>
    [Fact]
    public void Seite_EscapedHtmlSteuerzeichenImNamen()
    {
        var model = Model(fullName: "octo/<script>alert(1)</script>");
        var html = CreateComposer().Render(model, null);

        html.Should().NotContain("<script>alert(1)</script>");
        html.Should().Contain("&lt;script&gt;");
    }

    /// <summary>Seite LeerstandZeigtVerstaendlichenLeertext.</summary>
    [Fact]
    public void Seite_LeerstandZeigtHinweisOhneStatistikdaten()
    {
        var html = CreateComposer().Render(Model(), null);
        html.Should().Contain("Keine Statistikdaten", "der Leerzustand erklärt verständlich, dass noch keine Daten vorliegen");
    }

    /// <summary>NotFound RendertVerstaendlicheMeldung.</summary>
    [Fact]
    public void NotFound_RendertVerstaendlicheMeldungMitId()
    {
        var html = CreateComposer().RenderNotFound(987654321, null);
        html.Should().Contain("Repository unbekannt");
        html.Should().Contain("987654321");
    }

    /// <summary>U1: Bei ausstehendem automatischem Wiederanlauf ohne Snapshot erklärt der
    /// Leerzustand das Warten auf die automatische Fortsetzung statt auf die gesperrte
    /// Schaltfläche zu verweisen.</summary>
    [Fact]
    public void Seite_LeerstandMitAusstehendemRetryErklaertWartenStattKlickanweisung()
    {
        var model = Model(syncStatus: "WaitingForRetry", lastError: "rate-limit: gedrosselt") with
        {
            NextRetryUtc = DateTimeOffset.UtcNow.AddMinutes(10),
        };
        var html = CreateComposer().Render(model, null);

        html.Should().Contain("Bitte warten Sie den automatischen erneuten Versuch ab",
            "der Leerzustand erklärt die automatische Fortsetzung");
        html.Should().Contain("Sie müssen nichts weiter veranlassen");
        html.Should().NotContain("Starten Sie die Aktualisierung über die Schaltfläche",
            "die Schaltfläche ist in diesem Zustand gesperrt und darf nicht empfohlen werden");
    }

    /// <summary>U1: Bei fehlgeschlagenem Lauf ohne ausstehenden Retry darf der Leerzustand
    /// auf die tatsächlich verfügbare Schaltfläche verweisen.</summary>
    [Fact]
    public void Seite_LeerstandNachFehlerOhneRetryVerweistAufVerfuegbareSchaltflaeche()
    {
        var model = Model(lastError: "authentication: ungültig");
        var html = CreateComposer().Render(model, null);

        html.Should().Contain("die bisherigen Aktualisierungen fehlgeschlagen sind");
        html.Should().Contain("Jetzt aktualisieren",
            "ohne ausstehenden Retry ist die Schaltfläche verfügbar und darf genannt werden");
    }

    /// <summary>U1: Der Standard-Leerzustand ohne Fehlerhistorie behält die ursprüngliche
    /// Startanweisung, weil die Schaltfläche dann tatsächlich verfügbar ist.</summary>
    [Fact]
    public void Seite_LeerstandOhneFehlerNenntStartanweisung()
    {
        var html = CreateComposer().Render(Model(), null);
        html.Should().Contain("Starten Sie die Aktualisierung über die Schaltfläche");
    }

    /// <summary>U1: Ohne erfolgreichen Snapshot darf der Fehlertext nicht behaupten,
    /// gespeicherte Daten blieben erhalten; mit vorhandenem Datenstand ist der Hinweis zulässig.</summary>
    [Fact]
    public void Seite_FehlertextOhneSnapshotVersprichtKeineDatenerhaltung()
    {
        var ohneSnapshot = CreateComposer().Render(Model(lastError: "rate-limit: gedrosselt"), null);
        ohneSnapshot.Should().NotContain("bleiben dabei erhalten",
            "ohne jeden erfolgreichen Datenstand wäre die Zusicherung falsch");

        var mitSnapshot = CreateComposer().Render(Model(lastError: "rate-limit: gedrosselt", snapshot: Snapshot()), null);
        mitSnapshot.Should().Contain("bleiben dabei erhalten",
            "mit vorhandenem Datenstand ist der Erhaltungshinweis zulässig");
    }

    /// <summary>U2: Die Kennzahlen nennen ihren Geltungsbereich und das Glossar erklärt
    /// Median und die Trendschwelle in einfacher Sprache.</summary>
    [Fact]
    public void Seite_KennzahlenNennenGeltungsbereichUndGlossarErklaertMedianUndSchwelle()
    {
        var html = CreateComposer().Render(Model(snapshot: Snapshot()), null);

        html.Should().Contain("insgesamt über alle synchronisierten Issues",
            "der Geltungsbereich der Kennzahlen ist sichtbar");
        html.Should().Contain("<dt>Median</dt>", "das Glossar erklärt den Median");
        html.Should().Contain("Hälfte der geschlossenen Issues");
        html.Should().Contain("<dt>Schwelle (Trend)</dt>", "das Glossar erklärt die Trendschwelle");
    }

    /// <summary>U3/U5: Das Aktivitätsdiagramm liegt in einem horizontal scrollenden Container
    /// mit Mindestbreite, und die Disclosure-Zeilen erhalten Touch-geeignetes Padding.</summary>
    [Fact]
    public void Seite_DiagrammHatScrollcontainerUndTouchZieleSindGepolstert()
    {
        var monthly = Enumerable.Range(1, 12).Select(m => new RepositoryStatisticsMonthlyCalculationPoint
        {
            MonthKey = $"2025-{m:00}",
            NewIssuesCount = m,
            ClosedIssuesCount = 1,
            BacklogEnd = m,
            IsCurrentMonth = m == 12,
        }).ToList();
        var html = CreateComposer().Render(Model(snapshot: Snapshot(monthly)), null);

        html.Should().Contain("<div class=\"chart-scroll\">",
            "das Diagramm scrollt horizontal statt unlesbar verkleinert zu werden");
        html.Should().Contain(".chart-scroll .chart{min-width:640px}",
            "die Mindestbreite hält die Beschriftungen auf Tablet-Breiten lesbar");
        html.Should().Contain("padding:7px 4px;min-height:24px",
            "die Tabellen-Disclosure erreichen eine komfortable Touch-Größe");
    }

    /// <summary>U4: Neue und geschlossene Issues sind farbunabhängig über die ausdrückliche
    /// Links-/Rechts-Position in der Legende und eine unterschiedliche Balkenkontur zugeordnet.</summary>
    [Fact]
    public void AktivitaetsSvg_LegendeNenntLinksRechtsPositionUndKonturunterschied()
    {
        var sb = new System.Text.StringBuilder();
        IssueActivityChartRenderer.AppendLegend(sb);
        var legend = sb.ToString();

        legend.Should().Contain("linke", "die Legende nennt die feste Position der neuen Issues");
        legend.Should().Contain("rechte", "die Legende nennt die feste Position der geschlossenen Issues");

        var html = CreateComposer().Render(Model(snapshot: Snapshot()), null);
        html.Should().Contain(".chart-bar-closed{fill:var(--chart-green);stroke:",
            "die geschlossenen Balken tragen eine farbunabhängige Zusatzkontur");
    }
    /// <summary>U6: Im terminal fehlgeschlagenen Zustand (Failed) mit Sperrfrist darf die
    /// Fehlererklärung nicht auf einen nicht existierenden automatischen Wiederanlauf verweisen;
    /// sie muss den manuellen erneuten Versuch über die Schaltfläche nennen.</summary>
    [Fact]
    public void Seite_TerminalerRateLimitFehlerEmpfiehltManuellenVersuchStattAutomatik()
    {
        var model = Model(syncStatus: "Failed", lastError: "rate-limit: gedrosselt") with
        {
            NextRetryUtc = DateTimeOffset.UtcNow.AddMinutes(20),
        };
        var html = CreateComposer().Render(model, null);

        html.Should().NotContain("Bitte warten Sie den automatischen Wiederanlauf ab",
            "ein terminal fehlgeschlagener Lauf wird nicht automatisch wiederholt");
        html.Should().Contain("nicht automatisch",
            "die Fehlererklärung benennt die fehlende Automatik eindeutig");
        html.Should().Contain("Jetzt aktualisieren",
            "die ausführbare Handlung ist der manuelle erneute Versuch über die Schaltfläche");
    }

    /// <summary>U6: Im Zustand WaitingForRetry ist der Verweis auf den automatischen
    /// Wiederanlauf zutreffend und bleibt erhalten.</summary>
    [Fact]
    public void Seite_WartenderRetryVerweistZutreffendAufAutomatischenWiederanlauf()
    {
        var model = Model(syncStatus: "WaitingForRetry", lastError: "rate-limit: gedrosselt") with
        {
            NextRetryUtc = DateTimeOffset.UtcNow.AddMinutes(10),
        };
        var html = CreateComposer().Render(model, null);

        html.Should().Contain("Bitte warten Sie den automatischen Wiederanlauf ab",
            "bei WaitingForRetry gibt es den automatischen Wiederanlauf tatsächlich");
    }

    /// <summary>U6: Bei GitHub-Serverfehlern ist die Anweisung zustandsscharf — im terminalen
    /// Zustand keine falsche Automatik, bei ausstehendem Retry keine falsche Manualempfehlung.</summary>
    [Fact]
    public void Seite_ServerfehlerAnweisungIstZustandsscharf()
    {
        var terminal = CreateComposer().Render(Model(syncStatus: "Failed", lastError: "server: 500"), null);
        terminal.Should().NotContain("Bitte warten Sie den automatischen Wiederanlauf ab",
            "terminal fehlgeschlagene Serverfehler werden nicht automatisch wiederholt");
        terminal.Should().Contain("nicht automatisch wiederholt");

        var wartend = CreateComposer().Render(Model(syncStatus: "WaitingForRetry", lastError: "server: 500") with
        {
            NextRetryUtc = DateTimeOffset.UtcNow.AddMinutes(5),
        }, null);
        wartend.Should().Contain("Bitte warten Sie den automatischen Wiederanlauf ab");
        wartend.Should().NotContain("nicht automatisch wiederholt. Sobald die Schaltfläche");
    }

    /// <summary>U7: Netzwerk- und Authentifizierungsfehler verlangen von der Endanwenderin
    /// keine Server- oder Tokenprüfung, sondern nennen die ausführbare Handlung
    /// (betreibende Person mit den technischen Details informieren) an erster Stelle.</summary>
    [Fact]
    public void Seite_NetzwerkUndAuthFehlerAdressierenBetreibendeRolleStattEndanwenderin()
    {
        var netzwerk = CreateComposer().Render(Model(lastError: "network: verbindung fehlgeschlagen"), null);
        netzwerk.Should().NotContain("prüfen Sie Netzwerk, DNS und Firewall",
            "die Serverprüfung ist keine Aufgabe der nicht-technischen Endanwenderin");
        netzwerk.Should().Contain("informieren Sie bitte die Person, die den Statusserver betreibt");
        netzwerk.Should().Contain("technischen Details weiter",
            "die weiterzugebende Information wird konkret benannt");
        (netzwerk.Contains("Hinweis für die betreibende Person") || netzwerk.Contains("Hinweis f&#252;r die betreibende Person"))
            .Should().BeTrue("technische Prüfschritte sind ausdrücklich an die Betreiberrolle adressiert");

        var auth = CreateComposer().Render(Model(lastError: "authentication: ungültig"), null);
        auth.Should().NotContain("Bitte prüfen Sie das hinterlegte Token",
            "die Tokenprüfung erfordert Betreiberzugang und ist keine Endanwenderaufgabe");
        auth.Should().Contain("informieren Sie die Person, die den Statusserver betreibt");
        (auth.Contains("Hinweis für die betreibende Person") || auth.Contains("Hinweis f&#252;r die betreibende Person"))
            .Should().BeTrue("technische Prüfschritte sind ausdrücklich an die Betreiberrolle adressiert");
    }

    /// <summary>U8: Inline- und Statistiklinks sind unabhängig von der Farbe durch eine
    /// dezente Unterstreichung als interaktiv erkennbar (insbesondere im Dark Theme).</summary>
    [Fact]
    public void Seite_LinksTragenFarbunabhaengigeUnterstreichung()
    {
        var html = CreateComposer().Render(Model(snapshot: Snapshot()), null);
        html.Should().Contain("a.ext-link, a.stat-link { text-decoration: underline",
            "Statistik- und Kontextlinks erhalten eine dauerhafte nichtfarbliche Interaktionsmarkierung");

        var notFound = CreateComposer().RenderNotFound(42, null);
        notFound.Should().Contain("p a:not(.action-link):not(.btn)",
            "Inline-Links im Fließtext (z. B. der Rücklink der 404-Seite) werden ebenfalls unterstrichen");
    }

    /// <summary>U9: Das Glossar beschreibt die Trendschwelle inklusive des Grenzwerts
    /// (delta >= Schwelle), nicht als „mehr als“.</summary>
    [Fact]
    public void Seite_GlossarBeschreibtTrendschwelleInklusiveGrenze()
    {
        var html = CreateComposer().Render(Model(snapshot: Snapshot()), null);
        html.Should().Contain("um mindestens diese Anzahl von Issues",
            "ein exakt erreichtes Schwellenissue gilt bereits als wachsend/schrumpfend");
        html.Should().NotContain("um mehr als diese Anzahl");
    }

    /// <summary>U10: Ein bereits begonnener, budgetbedingt erneut eingereihter Lauf wartet
    /// auf seine Fortsetzung, nicht auf seinen Start; nur ein wirklich noch nicht begonnener
    /// Lauf heißt „wartet auf Start“.</summary>
    [Fact]
    public void Seite_BegonnenerWartenderLaufHeisstWartetAufFortsetzung()
    {
        var begonnen = Model(syncStatus: "Queued") with
        {
            ScanActive = true,
            ScanStartedUtc = DateTimeOffset.UtcNow.AddMinutes(-30),
            ProcessedIssueCount = 400,
        };
        var htmlBegonnen = CreateComposer().Render(begonnen, null);
        htmlBegonnen.Should().Contain("wartet auf Fortsetzung",
            "der Lauf hat sichtbar bereits Daten verarbeitet und wartet nur budgetbedingt");
        htmlBegonnen.Should().NotContain("wartet auf Start");

        var frisch = Model(syncStatus: "Queued") with
        {
            ScanActive = true,
        };
        var htmlFrisch = CreateComposer().Render(frisch, null);
        htmlFrisch.Should().Contain("wartet auf Start",
            "ein noch nicht begonnener Lauf behält die bisherige Bezeichnung");
    }

}
