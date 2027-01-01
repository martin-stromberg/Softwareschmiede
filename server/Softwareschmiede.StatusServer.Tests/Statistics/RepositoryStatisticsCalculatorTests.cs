using System.Globalization;
using FluentAssertions;
using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Unit-Tests des reinen <see cref="RepositoryStatisticsCalculator"/> mit fester Zeitquelle.</summary>
public sealed class RepositoryStatisticsCalculatorTests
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

    /// <summary>Calculate ZaehltOffeneUndGeschlosseneIssues.</summary>
    [Fact]
    public void Calculate_ZaehltOffeneUndGeschlosseneIssues()
    {
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-2)),
            Issue(2, "closed", Now.AddDays(-5), Now.AddDays(-1)),
            Issue(3, "closed", Now.AddDays(-4), Now.AddDays(-2)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.OpenIssuesCount.Should().Be(1);
        result.ClosedIssuesCount.Should().Be(2);
    }

    /// <summary>Calculate BerechnetAverageUndMedianUngeraderStichprobe.</summary>
    [Fact]
    public void Calculate_BerechnetAverageUndMedianUngeraderStichprobe()
    {
        var issues = new[]
        {
            Issue(1, "closed", Now.AddDays(-10), Now.AddDays(-9)),   // 1 Tag
            Issue(2, "closed", Now.AddDays(-10), Now.AddDays(-7)),   // 3 Tage
            Issue(3, "closed", Now.AddDays(-10), Now.AddDays(-5)),   // 5 Tage
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.AverageResolutionTicks.Should().Be(TimeSpan.FromDays(3).Ticks);
        result.MedianResolutionTicks.Should().Be(TimeSpan.FromDays(3).Ticks);
    }

    /// <summary>Calculate MedianGeraderStichprobeIstMittelwertDerBeidenMittleren.</summary>
    [Fact]
    public void Calculate_MedianGeraderStichprobeIstMittelwertDerBeidenMittleren()
    {
        var issues = new[]
        {
            Issue(1, "closed", Now.AddDays(-10), Now.AddDays(-9)),   // 1 Tag
            Issue(2, "closed", Now.AddDays(-10), Now.AddDays(-8)),   // 2 Tage
            Issue(3, "closed", Now.AddDays(-10), Now.AddDays(-6)),   // 4 Tage
            Issue(4, "closed", Now.AddDays(-10), Now.AddDays(-5)),   // 5 Tage
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.MedianResolutionTicks.Should().Be(TimeSpan.FromDays(3).Ticks);
        result.AverageResolutionTicks.Should().Be(TimeSpan.FromDays(3).Ticks);
    }

    /// <summary>Calculate IgnoriertNegativeUndFehlendeBearbeitungszeiten.</summary>
    [Fact]
    public void Calculate_IgnoriertNegativeUndFehlendeBearbeitungszeiten()
    {
        var issues = new[]
        {
            // closed_at vor created_at: ungültig, wird ignoriert.
            Issue(1, "closed", Now.AddDays(-5), Now.AddDays(-8)),
            // offen ohne closed_at: keine Bearbeitungszeit.
            Issue(2, "open", Now.AddDays(-3)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.AverageResolutionTicks.Should().BeNull();
        result.MedianResolutionTicks.Should().BeNull();
    }

    /// <summary>Calculate BacklogBeruecksichtigtIssuesVorDemZwoelfmonatsfenster.</summary>
    [Fact]
    public void Calculate_BacklogBeruecksichtigtIssuesVorDemZwoelfmonatsfenster()
    {
        var issues = new[]
        {
            // Weit vor dem Zwölfmonatsfenster erstellt und noch offen.
            Issue(1, "open", Now.AddYears(-3)),
            Issue(2, "open", Now.AddDays(-2)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        // Der aktuelle Monats-End-Backlog muss beide offenen Issues enthalten.
        var currentMonth = result.MonthlyPoints[^1];
        currentMonth.IsCurrentMonth.Should().BeTrue();
        currentMonth.BacklogEnd.Should().Be(2);
    }

    /// <summary>Calculate BacklogFormelIstErstelltMinusGeschlossen.</summary>
    [Fact]
    public void Calculate_BacklogFormelIstErstelltMinusGeschlossen()
    {
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-10)),
            Issue(2, "closed", Now.AddDays(-10), Now.AddDays(-5)),
            Issue(3, "closed", Now.AddDays(-10), Now.AddDays(-1)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        // Heute: 3 erstellt − 2 geschlossen = 1.
        result.BacklogPoints[^1].BacklogEnd.Should().Be(1);
        // Vor 4 Tagen (End-of-day): 3 erstellt − 1 geschlossen (vor 5 Tagen) = 2.
        var fourDaysAgo = result.BacklogPoints.First(p => p.DateKey == TimeZoneInfo.ConvertTime(Now.AddDays(-4), Berlin).ToString("yyyy-MM-dd"));
        fourDaysAgo.BacklogEnd.Should().Be(2);
    }

    /// <summary>Calculate WiederooffnungenWerdenNichtEreignisgenauRekonstruiert.</summary>
    [Fact]
    public void Calculate_WiederooffnungenWerdenNichtEreignisgenauRekonstruiert()
    {
        // Näherung: ein wieder geöffnetes Issue zählt allein über den aktuellen Zustand.
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-10), null),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.OpenIssuesCount.Should().Be(1);
        result.ClosedIssuesCount.Should().Be(0);
    }

    /// <summary>Calculate TrendInsufficientHistoryUnterSiebenTagen.</summary>
    [Fact]
    public void Calculate_TrendInsufficientHistoryUnterSiebenTagen()
    {
        var issues = new[] { Issue(1, "open", Now.AddDays(-3)) };

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-3), Now, Berlin);

        result.TrendState.Should().Be(RepositoryStatisticsTrendState.InsufficientHistory);
        result.TrendDelta.Should().BeNull();
        result.TrendThreshold.Should().BeNull();
    }

    /// <summary>Calculate TrendKurzeHistorieNutztFruehestenStuetzpunkt.</summary>
    [Fact]
    public void Calculate_TrendKurzeHistorieNutztFruehestenStuetzpunkt()
    {
        // 10 Tage Historie: Vergleich gegen den frühesten Punkt (Backlog 0 bei Repository-Erstellung).
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-8)),
            Issue(2, "open", Now.AddDays(-5)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-10), Now, Berlin);

        result.HistoryDays.Should().Be(10);
        result.TrendUsesShortHistory.Should().BeTrue();
        result.TrendDelta.Should().Be(2);
        result.TrendThreshold.Should().Be(1, "Vergleichsbacklog 0 ergibt die Mindestschwelle 1");
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.Growing);
    }

    /// <summary>Calculate TrendSchwelleBeiBacklogEinsIstEins.</summary>
    [Fact]
    public void Calculate_TrendSchwelleBeiBacklogEinsIstEins()
    {
        // Vergleichsbacklog 1 → Schwelle max(1, ceil(0.05)) = 1.
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-35)),
            Issue(2, "open", Now.AddDays(-2)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-40), Now, Berlin);

        result.TrendUsesShortHistory.Should().BeFalse();
        // Backlog vor 30 Tagen: 1; heute: 2; delta = 1.
        result.TrendDelta.Should().Be(1);
        result.TrendThreshold.Should().Be(1);
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.Growing, "delta erreicht exakt die Schwelle");
    }

    /// <summary>Calculate TrendSchwelleBeiBacklogZwanzigIstEins.</summary>
    [Fact]
    public void Calculate_TrendSchwelleBeiBacklogZwanzigIstEins()
    {
        // 20 offene Issues seit mehr als 30 Tagen, kein weiteres Wachstum.
        var issues = Enumerable.Range(1, 20)
            .Select(n => Issue(n, "open", Now.AddDays(-40)))
            .ToArray();

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-60), Now, Berlin);

        result.TrendDelta.Should().Be(0);
        result.TrendThreshold.Should().Be(1, "ceil(20 × 0.05) = 1");
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.Stable);
    }

    /// <summary>Calculate TrendShrinkingBeiNegativemDeltaAufSchwelle.</summary>
    [Fact]
    public void Calculate_TrendShrinkingBeiNegativemDeltaAufSchwelle()
    {
        var issues = new[]
        {
            Issue(1, "closed", Now.AddDays(-40), Now.AddDays(-2)),
            Issue(2, "closed", Now.AddDays(-40), Now.AddDays(-2)),
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-60), Now, Berlin);

        // Vor 30 Tagen: Backlog 2; heute: 0; delta = −2 ≤ −Schwelle(1).
        result.TrendDelta.Should().Be(-2);
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.Shrinking);
    }

    /// <summary>Calculate AltersklassenAnDenGrenzen.</summary>
    [Fact]
    public void Calculate_AltersklassenAnDenGrenzen()
    {
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-7)),    // 7 Tage → 0–7
            Issue(2, "open", Now.AddDays(-8)),    // 8 Tage → 8–30
            Issue(3, "open", Now.AddDays(-30)),   // 30 Tage → 8–30
            Issue(4, "open", Now.AddDays(-31)),   // 31 Tage → 31–90
            Issue(5, "open", Now.AddDays(-90)),   // 90 Tage → 31–90
            Issue(6, "open", Now.AddDays(-91)),   // 91 Tage → >90
            Issue(7, "closed", Now.AddDays(-100), Now.AddDays(-50)), // geschlossen zählt nicht
        };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        result.Age0To7Count.Should().Be(1);
        result.Age8To30Count.Should().Be(2);
        result.Age31To90Count.Should().Be(2);
        result.AgeOver90Count.Should().Be(1);
    }

    /// <summary>Calculate ErzeugtZwoelfMonatszeilenInReihenfolge.</summary>
    [Fact]
    public void Calculate_ErzeugtZwoelfMonatszeilenInReihenfolge()
    {
        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(), null, Now, Berlin);

        result.MonthlyPoints.Should().HaveCount(12);
        result.MonthlyPoints[^1].IsCurrentMonth.Should().BeTrue();
        result.MonthlyPoints.Take(11).Should().OnlyContain(p => !p.IsCurrentMonth);

        var localNow = TimeZoneInfo.ConvertTime(Now, Berlin);
        result.MonthlyPoints[^1].MonthKey.Should().Be(localNow.ToString("yyyy-MM"));
        // Chronologisch aufsteigend.
        result.MonthlyPoints.Select(p => p.MonthKey).Should().BeInAscendingOrder();
    }

    /// <summary>Calculate MonatsgrenzenFolgenDerLokalenZeitzone.</summary>
    [Fact]
    public void Calculate_MonatsgrenzenFolgenDerLokalenZeitzone()
    {
        // Issue am 1. Juni 00:30 MESZ = 31. Mai 22:30 UTC: zählt im Juni (lokal).
        var createdUtc = new DateTimeOffset(2026, 5, 31, 22, 30, 0, TimeSpan.Zero);
        var issues = new[] { Issue(1, "open", createdUtc) };

        var result = RepositoryStatisticsCalculator.Calculate(issues, null, Now, Berlin);

        var june = result.MonthlyPoints[^1];
        june.MonthKey.Should().Be("2026-06");
        june.NewIssuesCount.Should().Be(1, "der lokale Erstellungsmonat ist Juni");
    }

    /// <summary>Calculate IstDeterministisch.</summary>
    [Fact]
    public void Calculate_IstDeterministisch()
    {
        var issues = new[]
        {
            Issue(1, "open", Now.AddDays(-3)),
            Issue(2, "closed", Now.AddDays(-20), Now.AddDays(-4)),
            Issue(3, "open", Now.AddDays(-100)),
        };

        var first = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-200), Now, Berlin);
        var second = RepositoryStatisticsCalculator.Calculate(issues, Now.AddDays(-200), Now, Berlin);

        first.Should().BeEquivalentTo(second);
    }

    /// <summary>Calculate LeeresRepositoryErzeugtLeerzustandMitInsufficientHistory.</summary>
    [Fact]
    public void Calculate_LeeresRepositoryErzeugtLeerzustandMitInsufficientHistory()
    {
        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(), null, Now, Berlin);

        result.OpenIssuesCount.Should().Be(0);
        result.ClosedIssuesCount.Should().Be(0);
        result.AverageResolutionTicks.Should().BeNull();
        result.TrendState.Should().Be(RepositoryStatisticsTrendState.InsufficientHistory);
        result.MonthlyPoints.Should().HaveCount(12);
        result.BacklogPoints.Should().NotBeEmpty();
        result.BacklogPoints.Should().OnlyContain(p => p.BacklogEnd == 0);
    }

    /// <summary>N2-Regression: Persistierte Monats-/Datumschlüssel werden kulturunabhängig
    /// formatiert — auch unter einer Kultur mit nicht-gregorianischem Kalender und
    /// nicht-lateinischen Ziffern (ar-SA) entstehen gregorianische Schlüssel mit lateinischen
    /// Ziffern. <see cref="CultureInfo.CurrentCulture"/> ist in .NET threadlokal; die
    /// Berechnung läuft synchron auf demselben Thread und die Kultur wird anschließend
    /// wiederhergestellt, sodass parallele Tests unberührt bleiben.</summary>
    [Fact]
    public void Calculate_SchluesselSindUnterNichtGregorianischerKulturInvariantFormatiert()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var nonGregorian = new CultureInfo("ar-SA");
        try
        {
            CultureInfo.CurrentCulture = nonGregorian;

            // Kontrollprobe: Unter dieser Kultur würde eine kulturabhängige Formatierung
            // nachweislich abweichende Schlüssel erzeugen — der Test ist damit wirksam.
            var control = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
            control.ToString("yyyy-MM", nonGregorian).Should().NotBe("2026-06",
                "die Testkultur muss nicht-gregorianische/abweichende Schlüssel erzeugen, sonst ist der Test wertlos");

            var result = RepositoryStatisticsCalculator.Calculate(
                Array.Empty<RepositoryIssueCalculationInput>(), null, Now, Berlin);

            result.MonthlyPoints.Should().HaveCount(12);
            result.MonthlyPoints[^1].MonthKey.Should().Be("2026-06");
            result.MonthlyPoints.Should().OnlyContain(p => System.Text.RegularExpressions.Regex.IsMatch(p.MonthKey, "^[0-9]{4}-[0-9]{2}$"),
                "alle Monatsschlüssel verwenden lateinische Ziffern im gregorianischen Format");
            result.BacklogPoints.Should().OnlyContain(p => System.Text.RegularExpressions.Regex.IsMatch(p.DateKey, "^[0-9]{4}-[0-9]{2}-[0-9]{2}$"),
                "alle Datumsschlüssel verwenden lateinische Ziffern im gregorianischen Format");

            var localNow = TimeZoneInfo.ConvertTime(Now, Berlin);
            result.BacklogPoints[^1].DateKey.Should().Be(
                localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>Calculate BacklogStuetzstellenBeginnenAmZwoelfmonatsfenster.</summary>
    [Fact]
    public void Calculate_BacklogStuetzstellenBeginnenAmZwoelfmonatsfenster()
    {
        var result = RepositoryStatisticsCalculator.Calculate(
            Array.Empty<RepositoryIssueCalculationInput>(), null, Now, Berlin);

        var localNow = TimeZoneInfo.ConvertTime(Now, Berlin);
        var expectedStart = new DateTimeOffset(localNow.Year, localNow.Month, 1, 0, 0, 0, localNow.Offset).AddMonths(-11);
        result.BacklogPoints[0].DateKey.Should().Be(expectedStart.ToString("yyyy-MM-dd"));
        result.BacklogPoints[^1].DateKey.Should().Be(localNow.ToString("yyyy-MM-dd"));
    }
}
