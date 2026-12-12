using System.Globalization;

namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Reine, deterministische Berechnung der repositorybezogenen Issue-Statistik.
/// Der Calculator kennt weder EF noch HTTP; alle Zeitwerte werden explizit übergeben.
/// Wiederöffnungen können aus den aktuellen REST-Stammdaten nicht ereignisgenau
/// rekonstruiert werden; die Berechnung nutzt bewusst diesen dokumentierten Näherungsansatz.</summary>
public static class RepositoryStatisticsCalculator
{
    /// <summary>Berechnet Kennzahlen, Altersstruktur, Monatsaggregation, Backlog-Stützstellen
    /// und Trend aus den übergebenen echten Issue-Stammdaten (Pull Requests bereits ausgeschlossen).</summary>
    /// <param name="issues">Echte Issue-Stammdaten des Repositories.</param>
    /// <param name="repositoryCreatedUtc">Erstellungszeitpunkt des Repositories, sofern bekannt.</param>
    /// <param name="nowUtc">Aktueller Zeitpunkt (UTC), an dem die Berechnung ausgerichtet wird.</param>
    /// <param name="localTimeZone">Lokale Serverzeitzone für Monats- und Tagesgrenzen.</param>
    /// <param name="firstScanUtc">Zeitpunkt des ersten Scans als Historienstart für Repositories
    /// ohne bekannten Erstellungszeitpunkt und ohne Issues (leeres Repository), sofern bekannt.</param>
    /// <returns>Das vollständige Berechnungsergebnis.</returns>
    public static RepositoryStatisticsCalculationResult Calculate(
        IReadOnlyList<RepositoryIssueCalculationInput> issues,
        DateTimeOffset? repositoryCreatedUtc,
        DateTimeOffset nowUtc,
        TimeZoneInfo localTimeZone,
        DateTimeOffset? firstScanUtc = null)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(localTimeZone);

        var openCount = 0;
        var closedCount = 0;
        var resolutionTicks = new List<long>();

        foreach (var issue in issues)
        {
            if (string.Equals(issue.State, "open", StringComparison.OrdinalIgnoreCase))
            {
                openCount++;
            }
            else if (string.Equals(issue.State, "closed", StringComparison.OrdinalIgnoreCase))
            {
                closedCount++;
            }

            if (issue.ClosedUtc is { } closedUtc)
            {
                var duration = closedUtc - issue.CreatedUtc;
                if (duration >= TimeSpan.Zero)
                {
                    resolutionTicks.Add(duration.Ticks);
                }
            }
        }

        resolutionTicks.Sort();
        long? averageTicks = null;
        long? medianTicks = null;
        if (resolutionTicks.Count > 0)
        {
            // Überlaufsichere Mittelwertbildung: die long-Summe aller Bearbeitungszeiten
            // kann bei großen Historien (viele geschlossene Issues mit langen Laufzeiten)
            // den long-Wertebereich sprengen; decimal fasst 96 Bit und bleibt in diesem
            // Wertebereich exakt, sodass die Summe niemals eine OverflowException auslöst.
            // Die abschließende Umwandlung nach long kürzt wie die bisherige Ganzzahl-Division
            // in Richtung null — das Ergebnis bleibt deterministisch.
            decimal tickSum = 0m;
            foreach (var ticks in resolutionTicks)
            {
                tickSum += ticks;
            }

            averageTicks = (long)(tickSum / resolutionTicks.Count);
            medianTicks = resolutionTicks.Count % 2 == 1
                ? resolutionTicks[resolutionTicks.Count / 2]
                : MedianOfSortedPair(
                    resolutionTicks[(resolutionTicks.Count / 2) - 1],
                    resolutionTicks[resolutionTicks.Count / 2]);
        }

        // Altersklassen offener Issues in vollständig verstrichenen Tagen der lokalen
        // Serverzeit: beide Zeitwerte werden in die lokale Zeitzone konvertiert und die
        // Differenz der lokalen Uhrzeiten tageweise abgerundet.
        var age0To7 = 0;
        var age8To30 = 0;
        var age31To90 = 0;
        var ageOver90 = 0;
        var localNowClock = TimeZoneInfo.ConvertTime(nowUtc, localTimeZone).DateTime;
        foreach (var issue in issues)
        {
            if (!string.Equals(issue.State, "open", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var createdLocalClock = TimeZoneInfo.ConvertTime(issue.CreatedUtc, localTimeZone).DateTime;
            var ageDays = (int)Math.Max(0, Math.Floor((localNowClock - createdLocalClock).TotalDays));
            if (ageDays <= 7)
            {
                age0To7++;
            }
            else if (ageDays <= 30)
            {
                age8To30++;
            }
            else if (ageDays <= 90)
            {
                age31To90++;
            }
            else
            {
                ageOver90++;
            }
        }

        // Zwölfmonatsfenster in lokaler Serverzeit: aktueller Kalendermonat plus elf vorangegangene.
        // Jede Monatsgrenze wird über die Zeitzone aus der lokalen Kalenderzeit bestimmt,
        // damit Sommer-/Winterzeitwechsel den jeweils gültigen UTC-Offset erhalten —
        // nicht der feste aktuelle Offset über das ganze Jahr.
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, localTimeZone);
        var currentMonthStartClock = new DateTime(localNow.Year, localNow.Month, 1);

        DateTimeOffset LocalMonthStart(int monthsBeforeCurrent)
        {
            var clock = currentMonthStartClock.AddMonths(-monthsBeforeCurrent);
            return new DateTimeOffset(clock, localTimeZone.GetUtcOffset(clock));
        }

        var windowStartLocal = LocalMonthStart(11);

        var monthlyPoints = new List<RepositoryStatisticsMonthlyCalculationPoint>();
        for (var index = 0; index < 12; index++)
        {
            var monthStartLocal = LocalMonthStart(11 - index);
            var nextMonthStartLocal = LocalMonthStart(10 - index);
            var monthStartUtc = monthStartLocal.ToUniversalTime();
            var nextMonthStartUtc = nextMonthStartLocal.ToUniversalTime();
            var monthEndUtc = nextMonthStartUtc.AddTicks(-1);
            var isCurrentMonth = index == 11;
            var effectiveEndUtc = monthEndUtc < nowUtc ? monthEndUtc : nowUtc;

            var newCount = 0;
            var closedInMonth = 0;
            foreach (var issue in issues)
            {
                if (issue.CreatedUtc >= monthStartUtc && issue.CreatedUtc < nextMonthStartUtc)
                {
                    newCount++;
                }

                if (issue.ClosedUtc is { } closedUtc && closedUtc >= monthStartUtc && closedUtc < nextMonthStartUtc)
                {
                    closedInMonth++;
                }
            }

            monthlyPoints.Add(new RepositoryStatisticsMonthlyCalculationPoint
            {
                // Persistierte Schlüssel sind kulturunabhängig zu formatieren: Kalender und
                // Ziffern der aktuellen Kultur (z. B. ar-SA, fa-IR) würden sonst abweichende
                // Schlüssel für denselben Zeitpunkt erzeugen und Sortierung/Zuordnung brechen.
                MonthKey = monthStartLocal.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                MonthStartUtc = monthStartUtc,
                MonthEndUtc = monthEndUtc,
                NewIssuesCount = newCount,
                ClosedIssuesCount = closedInMonth,
                BacklogEnd = BacklogAt(issues, effectiveEndUtc),
                IsCurrentMonth = isCurrentMonth,
            });
        }

        // Tägliche End-of-Day-Stützstellen vom Beginn des Zwölfmonatsfensters bis heute.
        var backlogPoints = new List<RepositoryStatisticsBacklogCalculationPoint>();
        var windowStartDateLocal = windowStartLocal.Date;
        var todayLocal = localNow.Date;
        for (var date = windowStartDateLocal; date <= todayLocal; date = date.AddDays(1))
        {
            var dayEndLocal = new DateTimeOffset(date.AddDays(1), localTimeZone.GetUtcOffset(date.AddDays(1))).AddTicks(-1);
            var dayEndUtc = dayEndLocal.ToUniversalTime();
            var effectiveEndUtc = dayEndUtc < nowUtc ? dayEndUtc : nowUtc;
            backlogPoints.Add(new RepositoryStatisticsBacklogCalculationPoint
            {
                DateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                BacklogEnd = BacklogAt(issues, effectiveEndUtc),
            });
        }

        // Trendhistorie: bevorzugt Repository-Erstellungszeitpunkt, sonst frühestes
        // Issue-created_at; bei leerem Repository der erste erfolgreiche Scanzeitpunkt.
        DateTimeOffset? historyStartUtc = repositoryCreatedUtc;
        if (historyStartUtc is null && issues.Count > 0)
        {
            historyStartUtc = issues.Min(i => i.CreatedUtc);
        }

        if (historyStartUtc is null)
        {
            historyStartUtc = firstScanUtc;
        }

        var historyDays = historyStartUtc is { } start && start < nowUtc
            ? (int)Math.Floor((nowUtc - start).TotalDays)
            : 0;

        var trendState = RepositoryStatisticsTrendState.InsufficientHistory;
        int? trendDelta = null;
        int? trendThreshold = null;
        var usesShortHistory = false;

        if (historyDays >= 7)
        {
            DateTimeOffset comparisonUtc;
            if (historyDays >= 30)
            {
                // Rollierender 30-Tage-Vergleich in lokaler Zeit: der Vergleichszeitpunkt
                // ist derselbe lokale Uhrzeitwert vor 30 Tagen, mit dem zu jener lokalen
                // Zeit gültigen UTC-Offset zurückgerechnet.
                var comparisonClock = localNow.DateTime.AddDays(-30);
                comparisonUtc = new DateTimeOffset(comparisonClock, localTimeZone.GetUtcOffset(comparisonClock))
                    .ToUniversalTime();
            }
            else
            {
                comparisonUtc = historyStartUtc!.Value;
                usesShortHistory = true;
            }

            var backlogNow = BacklogAt(issues, nowUtc);
            var backlogComparison = BacklogAt(issues, comparisonUtc);
            var delta = backlogNow - backlogComparison;
            var threshold = Math.Max(1, (int)Math.Ceiling(backlogComparison * 0.05));

            trendDelta = delta;
            trendThreshold = threshold;
            trendState = delta >= threshold
                ? RepositoryStatisticsTrendState.Growing
                : delta <= -threshold
                    ? RepositoryStatisticsTrendState.Shrinking
                    : RepositoryStatisticsTrendState.Stable;
        }

        return new RepositoryStatisticsCalculationResult
        {
            OpenIssuesCount = openCount,
            ClosedIssuesCount = closedCount,
            AverageResolutionTicks = averageTicks,
            MedianResolutionTicks = medianTicks,
            Age0To7Count = age0To7,
            Age8To30Count = age8To30,
            Age31To90Count = age31To90,
            AgeOver90Count = ageOver90,
            TrendState = trendState,
            TrendDelta = trendDelta,
            TrendThreshold = trendThreshold,
            TrendUsesShortHistory = usesShortHistory,
            HistoryDays = historyDays,
            MonthlyPoints = monthlyPoints,
            BacklogPoints = backlogPoints,
        };
    }

    /// <summary>Überlaufsicherer ganzzahliger Mittelwert zweier sortierter Werte
    /// (<paramref name="low"/> &lt;= <paramref name="high"/>): entspricht exakt dem per
    /// Ganzzahl-Division gekürzten <c>(low + high) / 2</c>, ohne dass die Summe überlaufen kann.</summary>
    private static long MedianOfSortedPair(long low, long high)
    {
        return low + ((high - low) / 2);
    }

    /// <summary>Exakte Backlog-Formel: Anzahl(<c>created_at &lt;= t</c>) − Anzahl(<c>closed_at &lt;= t</c>).
    /// Negative Werte werden bewusst nicht kaschiert, weil sie unvollständige Daten anzeigen.</summary>
    private static int BacklogAt(IReadOnlyList<RepositoryIssueCalculationInput> issues, DateTimeOffset utc)
    {
        var created = 0;
        var closed = 0;
        foreach (var issue in issues)
        {
            if (issue.CreatedUtc <= utc)
            {
                created++;
            }

            if (issue.ClosedUtc is { } closedUtc && closedUtc <= utc)
            {
                closed++;
            }
        }

        return created - closed;
    }
}
