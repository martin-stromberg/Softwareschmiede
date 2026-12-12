using FluentAssertions;
using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Grenzmatrix des <see cref="RepositoryStatisticsCalculator"/>:
/// Trendschwellen bei <c>backlogBefore</c> 0/1/20/40 mit Delta exakt auf und innerhalb
/// der Schwelle, exakte 7-/30-Tage-Historiegrenzen, Sommer-/Winterzeit-Monatsgrenzen
/// mit echter <see cref="TimeZoneInfo"/>-Logik und das leere Repository mit dem ersten
/// erfolgreichen Scan als Historienstart.</summary>
public sealed class RepositoryStatisticsCalculatorBoundaryTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static RepositoryIssueCalculationInput Issue(
        long number,
        string state,
        DateTimeOffset created,
        DateTimeOffset? closed = null)
    {
        return new RepositoryIssueCalculationInput
        {
            Number = number,
            State = state,
            CreatedUtc = created,
            ClosedUtc = closed,
        };
    }

    /// <summary>Baut eine kontrollierte Backlog-Szene: <paramref name="backlogBefore"/> bei
    /// Vergleichszeitpunkt (vor 30 Tagen) offene Issues, danach ein Netto-<paramref name="delta"/>.
    /// Positive Deltas entstehen durch neue offene Issues, negative durch kürzlich geschlossene.</summary>
    private static RepositoryIssueCalculationInput[] BuildBacklogScenario(int backlogBefore, int delta)
    {
        var issues = new List<RepositoryIssueCalculationInput>();
        var number = 1L;
        var closedAfterComparison = Math.Max(0, -delta);
        for (var index = 0; index < backlogBefore; index++)
        {
            // Erstellt vor dem 30-Tage-Vergleichszeitpunkt; ein Teil wird nach dem
            // Vergleichszeitpunkt geschlossen (negatives Delta), der Rest bleibt offen.
            var close = index < closedAfterComparison ? Now.AddDays(-2) : (DateTimeOffset?)null;
            issues.Add(Issue(number++, close is null ? "open" : "closed", Now.AddDays(-40), close));
        }

        for (var index = 0; index < Math.Max(0, delta); index++)
        {
            // Nach dem Vergleichszeitpunkt erstellt und noch offen (positives Delta).
            issues.Add(Issue(number++, "open", Now.AddDays(-5)));
        }

        return issues.ToArray();
    }

    /// <summary>Trendmatrix: backlogBefore 0/1/20/40 mit Delta exakt ±Schwelle und innerhalb der Schwelle.</summary>
    /// <param name="backlogBefore">Der Backlog am Vergleichszeitpunkt.</param>
    /// <param name="delta">Das Netto-Delta bis jetzt.</param>
    /// <param name="expected">Der erwartete Trendzustand.</param>
    [Theory]
    // backlogBefore 0 → Schwelle max(1, ceil(0)) = 1; negatives Delta ist mit konsistenten
    // Daten bei Vergleichsbacklog 0 nicht darstellbar (delta >= -backlogBefore).
    [InlineData(0, 1, RepositoryStatisticsTrendState.Growing)]   // exakt +Schwelle
    [InlineData(0, 2, RepositoryStatisticsTrendState.Growing)]   // oberhalb der Schwelle
    [InlineData(0, 0, RepositoryStatisticsTrendState.Stable)]    // innerhalb der Schwelle
    // backlogBefore 1 → Schwelle max(1, ceil(0.05)) = 1.
    [InlineData(1, 1, RepositoryStatisticsTrendState.Growing)]   // exakt +Schwelle
    [InlineData(1, -1, RepositoryStatisticsTrendState.Shrinking)] // exakt −Schwelle
    [InlineData(1, 0, RepositoryStatisticsTrendState.Stable)]    // innerhalb der Schwelle
    // backlogBefore 20 → Schwelle max(1, ceil(1.0)) = 1.
    [InlineData(20, 1, RepositoryStatisticsTrendState.Growing)]   // exakt +Schwelle
    [InlineData(20, -1, RepositoryStatisticsTrendState.Shrinking)] // exakt −Schwelle
    [InlineData(20, 0, RepositoryStatisticsTrendState.Stable)]    // innerhalb der Schwelle
    // backlogBefore 40 → Schwelle ceil(2.0) = 2: erst |delta| >= 2 kippt der Zustand.
    [InlineData(40, 2, RepositoryStatisticsTrendState.Growing)]   // exakt +Schwelle
    [InlineData(40, -2, RepositoryStatisticsTrendState.Shrinking)] // exakt −Schwelle
    [InlineData(40, 1, RepositoryStatisticsTrendState.Stable)]    // innerhalb der Schwelle
    [InlineData(40, -1, RepositoryStatisticsTrendState.Stable)]   // innerhalb der Schwelle
    public void Trend_GrenzmatrixDeltaAufUndInnerhalbDerSchwelle(
        int backlogBefore,
        int delta,
        RepositoryStatisticsTrendState expected)
    {
        var issues = BuildBacklogScenario(backlogBefore, delta);

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-60), Now, Berlin);

        var expectedThreshold = Math.Max(1, (int)Math.Ceiling(backlogBefore * 0.05));
        result.TrendThreshold.Should().Be(expectedThreshold);
        result.TrendDelta.Should().Be(delta);
        result.TrendUsesShortHistory.Should().BeFalse("60 Tage Historie nutzen den rollierenden 30-Tage-Vergleich");
        result.TrendState.Should().Be(expected,
            "backlogBefore {0}, delta {1}, Schwelle {2}", backlogBefore, delta, expectedThreshold);
    }

    /// <summary>Historiegrenzen: exakt 6/7/29/30 Tage Historie bestimmen Trendfähigkeit und Vergleichspunkt.</summary>
    /// <param name="historyDays">Die exakte Historientiefe in Tagen.</param>
    /// <param name="expectComputable">Gibt an, ob ein Trend berechnet wird.</param>
    /// <param name="expectShortHistory">Gibt an, ob die kurze Historie den frühesten Stützpunkt nutzt.</param>
    [Theory]
    [InlineData(6, false, false)]
    [InlineData(7, true, true)]
    [InlineData(29, true, true)]
    [InlineData(30, true, false)]
    [InlineData(31, true, false)]
    public void Historie_ExakteGrenzenBei7Und30Tagen(int historyDays, bool expectComputable, bool expectShortHistory)
    {
        // Ein offenes Issue, damit der Trend etwas zu zählen hat; die Historie wird
        // allein über den Repository-Erstellungszeitpunkt exakt gesteuert.
        var issues = new[] { Issue(1, "open", Now.AddDays(-1)) };
        var created = Now.AddDays(-historyDays);

        var result = RepositoryStatisticsCalculator.Calculate(issues, created, Now, Berlin);

        result.HistoryDays.Should().Be(historyDays, "die Historientiefe wird exakt in Tagen gefloort");
        if (!expectComputable)
        {
            result.TrendState.Should().Be(RepositoryStatisticsTrendState.InsufficientHistory);
            result.TrendDelta.Should().BeNull();
        }
        else
        {
            result.TrendState.Should().NotBe(RepositoryStatisticsTrendState.InsufficientHistory);
            result.TrendUsesShortHistory.Should().Be(expectShortHistory);
        }
    }

    /// <summary>Monatsgrenzen über Sommer-/Winterzeit: jede lokale Monatsgrenze erhält den zu
    /// dieser lokalen Zeit gültigen UTC-Offset — nicht den festen aktuellen Offset.</summary>
    [Fact]
    public void Monatsgrenzen_SommerUndWinterzeitHabenDenJeweilsGueltigenOffset()
    {
        // Stichtag im Winter (November 2026, CET = UTC+1). Das Zwölfmonatsfenster reicht
        // bis Dezember 2025 zurück und enthält damit Sommer- wie Wintermonate.
        var winterNow = new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(), null, winterNow, Berlin);

        result.MonthlyPoints.Should().HaveCount(12);

        var june = result.MonthlyPoints.Single(p => p.MonthKey == "2026-06");
        // 1. Juni 2026 00:00 MESZ (UTC+2) = 31. Mai 2026 22:00 UTC.
        june.MonthStartUtc.Should().Be(new DateTimeOffset(2026, 5, 31, 22, 0, 0, TimeSpan.Zero),
            "der Juni-Monatsanfang liegt in der Sommerzeit (UTC+2)");

        var november = result.MonthlyPoints.Single(p => p.MonthKey == "2026-11");
        // 1. November 2026 00:00 CET (UTC+1) = 31. Oktober 2026 23:00 UTC.
        november.MonthStartUtc.Should().Be(new DateTimeOffset(2026, 10, 31, 23, 0, 0, TimeSpan.Zero),
            "der November-Monatsanfang liegt in der Winterzeit (UTC+1)");

        // Oktober 2026 beginnt noch in der Sommerzeit (Umstellung erst am 25. Oktober),
        // endet aber in der Winterzeit: Anfang UTC+2, Ende an der Novembergrenze UTC+1.
        var october = result.MonthlyPoints.Single(p => p.MonthKey == "2026-10");
        october.MonthStartUtc.Should().Be(new DateTimeOffset(2026, 9, 30, 22, 0, 0, TimeSpan.Zero),
            "der Oktober beginnt noch in der Sommerzeit");
        october.MonthEndUtc.Should().Be(november.MonthStartUtc.AddTicks(-1),
            "das Oktoberende schließt nahtlos an den Novemberanfang in Winterzeit an");

        // Alle Monatsgrenzen schließen lückenlos aneinander.
        for (var index = 1; index < result.MonthlyPoints.Count; index++)
        {
            result.MonthlyPoints[index].MonthStartUtc.Should().Be(
                result.MonthlyPoints[index - 1].MonthEndUtc.AddTicks(1),
                "die Monatsfenster müssen lückenlos aneinander anschließen");
        }
    }

    /// <summary>Monatsgrenzen über die Frühjahrsumstellung: März beginnt in Winter- und endet in Sommerzeit.</summary>
    [Fact]
    public void Monatsgrenzen_FruehjahrsumstellungMaerzBeginntInWinterzeit()
    {
        // Stichtag April 2026: März 2026 (Umstellung am 29. März 2026) ist im Fenster.
        var springNow = new DateTimeOffset(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(), null, springNow, Berlin);

        var march = result.MonthlyPoints.Single(p => p.MonthKey == "2026-03");
        // 1. März 2026 00:00 CET (UTC+1) = 28. Februar 2026 23:00 UTC.
        march.MonthStartUtc.Should().Be(new DateTimeOffset(2026, 2, 28, 23, 0, 0, TimeSpan.Zero),
            "der März beginnt noch in der Winterzeit");
        var april = result.MonthlyPoints.Single(p => p.MonthKey == "2026-04");
        // 1. April 2026 00:00 MESZ (UTC+2) = 31. März 2026 22:00 UTC.
        april.MonthStartUtc.Should().Be(new DateTimeOffset(2026, 3, 31, 22, 0, 0, TimeSpan.Zero),
            "der April beginnt bereits in der Sommerzeit");
    }

    /// <summary>Ein Issue kurz vor der lokalen Monatsgrenze in UTC zählt zum Vormonat,
    /// kurz danach zum Folgemonat — über die Sommerzeitumstellung hinweg.</summary>
    [Fact]
    public void Monatsgrenzen_IssueZuordnungUeberDieZeitzonengrenzeHinweg()
    {
        // 31. Oktober 2026 23:30 UTC = 1. November 2026 00:30 CET (Winterzeit): zählt in den November.
        var winterNow = new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
        var issues = new[]
        {
            Issue(1, "open", new DateTimeOffset(2026, 10, 31, 23, 30, 0, TimeSpan.Zero)),
            // 30. September 2026 21:30 UTC = 30. September 2026 23:30 MESZ: zählt in den September.
            Issue(2, "open", new DateTimeOffset(2026, 9, 30, 21, 30, 0, TimeSpan.Zero)),
            // 30. September 2026 22:30 UTC = 1. Oktober 2026 00:30 MESZ: zählt in den Oktober.
            Issue(3, "open", new DateTimeOffset(2026, 9, 30, 22, 30, 0, TimeSpan.Zero)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, winterNow, Berlin);

        result.MonthlyPoints.Single(p => p.MonthKey == "2026-11").NewIssuesCount.Should().Be(1);
        result.MonthlyPoints.Single(p => p.MonthKey == "2026-09").NewIssuesCount.Should().Be(1);
        result.MonthlyPoints.Single(p => p.MonthKey == "2026-10").NewIssuesCount.Should().Be(1);
    }

    /// <summary>Leeres Repository ohne Erstellungszeitpunkt: der erste erfolgreiche Scan
    /// ist der Historienstart und ermöglicht ab sieben Tagen eine Trendberechnung.</summary>
    [Fact]
    public void LeeresRepository_ErsterScanAlsHistorienstart()
    {
        var firstScan = Now.AddDays(-10);

        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(),
            repositoryCreatedUtc: null,
            nowUtc: Now,
            localTimeZone: Berlin,
            firstScanUtc: firstScan);

        result.HistoryDays.Should().Be(10, "die Historie beginnt am ersten erfolgreichen Scan");
        result.TrendUsesShortHistory.Should().BeTrue();
        result.TrendDelta.Should().Be(0, "ein leeres Repository hat durchgehend Backlog 0");
        result.TrendThreshold.Should().Be(1);
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.Stable);
    }

    /// <summary>Leeres Repository mit erstem Scan vor weniger als sieben Tagen bleibt ohne Trend.</summary>
    [Fact]
    public void LeeresRepository_ErsterScanUnterSiebenTagenIstInsufficientHistory()
    {
        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(),
            repositoryCreatedUtc: null,
            nowUtc: Now,
            localTimeZone: Berlin,
            firstScanUtc: Now.AddDays(-3));

        result.HistoryDays.Should().Be(3);
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.InsufficientHistory);
    }

    /// <summary>Der Erstellungstimestamp des Repositories gewinnt vor dem ersten Scanzeitpunkt;
    /// ohne ihn gewinnt das früheste Issue-created_at vor dem ersten Scan.</summary>
    [Fact]
    public void Historienstart_VorrangErstellungVorFruehestemIssueVorErstemScan()
    {
        // Erstellungszeitpunkt vorhanden: firstScanUtc wird nicht verwendet.
        var withCreated = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(),
            repositoryCreatedUtc: Now.AddDays(-20),
            nowUtc: Now,
            localTimeZone: Berlin,
            firstScanUtc: Now.AddDays(-5));
        withCreated.HistoryDays.Should().Be(20, "der Repository-Erstellungszeitpunkt hat Vorrang");

        // Ohne Erstellungszeitpunkt, aber mit Issues: frühestes Issue-created_at gewinnt.
        var withIssue = RepositoryStatisticsCalculator.Calculate(
            new[] { Issue(1, "open", Now.AddDays(-15)) },
            repositoryCreatedUtc: null,
            nowUtc: Now,
            localTimeZone: Berlin,
            firstScanUtc: Now.AddDays(-5));
        withIssue.HistoryDays.Should().Be(15, "das früheste Issue-created_at hat Vorrang vor dem ersten Scan");
    }

    /// <summary>M1-Regression: Kumulierte Bearbeitungszeiten jenseits des long-Wertebereichs
    /// dürfen keine OverflowException auslösen und ergeben weiterhin den korrekten Durchschnitt.
    /// Vier maximale Issue-Lebensdauern (jeweils fast der gesamte DateTime-Spanne) summieren
    /// sich auf rund 1,26 × 10^19 Ticks — deutlich oberhalb von <c>long.MaxValue</c>.</summary>
    [Fact]
    public void Calculate_GrosseKumulierteDauernUeberlaufenNicht()
    {
        var epoch = new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(9999, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var hugeDuration = end - epoch;
        var issues = new List<RepositoryIssueCalculationInput>();
        for (var number = 1L; number <= 4; number++)
        {
            issues.Add(Issue(number, "closed", epoch, end));
        }

        // Kontrollrechnung: die reine long-Summe dieser Stichprobe würde überlaufen.
        decimal rawSum = (decimal)hugeDuration.Ticks * issues.Count;
        rawSum.Should().BeGreaterThan(long.MaxValue, "die Szene liegt nachweislich jenseits des long-Wertebereichs");

        var result = RepositoryStatisticsCalculator.Calculate(
            issues,
            repositoryCreatedUtc: null,
            nowUtc: Now,
            localTimeZone: Berlin);

        result.AverageResolutionTicks.Should().Be(hugeDuration.Ticks,
            "vier gleiche Dauern ergeben exakt ihren eigenen Wert als Durchschnitt");
        result.MedianResolutionTicks.Should().Be(hugeDuration.Ticks);
    }

    /// <summary>M1-Regression: Der Durchschnitt großer, unterschiedlicher Dauern bleibt
    /// trotz decimal-Akkumulation exakt die gekürzte Ganzzahl-Division wie zuvor.</summary>
    [Fact]
    public void Calculate_GrosseDauernBleibenDeterministischGekuerzt()
    {
        // Drei Dauern nahe der Spanngrenze mit einer nicht glatt teilbaren Summe:
        // erwarteter Durchschnitt ist floor((a + b + c) / 3) in exakter dezimaler Rechnung.
        var epoch = new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var endA = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var endB = new DateTimeOffset(9990, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var endC = new DateTimeOffset(9980, 6, 15, 12, 30, 30, TimeSpan.Zero);
        var durationA = endA - epoch;
        var durationB = endB - epoch;
        var durationC = endC - epoch;
        var expected = (long)((decimal)(durationA.Ticks + 0m + durationB.Ticks + durationC.Ticks) / 3m);

        var result = RepositoryStatisticsCalculator.Calculate(
            new[]
            {
                Issue(1, "closed", epoch, endA),
                Issue(2, "closed", epoch, endB),
                Issue(3, "closed", epoch, endC),
            },
            repositoryCreatedUtc: null,
            nowUtc: Now,
            localTimeZone: Berlin);

        result.AverageResolutionTicks.Should().Be(expected);
        result.MedianResolutionTicks.Should().Be(durationB.Ticks,
            "der Median der sortierten Stichprobe ist der mittlere Wert");
    }
}
