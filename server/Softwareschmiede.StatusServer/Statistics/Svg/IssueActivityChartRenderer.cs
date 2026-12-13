using System.Globalization;
using System.Text;
using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Statistics.Svg;

/// <summary>Kombinierte Balken-/Liniengrafik der zwölf Monatszeilen mit gemeinsamer
/// Anzahl-Y-Achse: blaue Balken neue Issues, grüne Balken geschlossene Issues,
/// rote Linie/Punkte Backlog. Der laufende Monat erhält eine abweichende Kontur
/// und einen Hinweistext; eine Textlegende macht Farbe nie zum alleinigen Merkmal.</summary>
public static class IssueActivityChartRenderer
{
    private const int Width = 720;
    private const int Height = 300;

    /// <summary>Rendert das inline SVG der Aufgabenentwicklung.</summary>
    /// <param name="monthlyPoints">Die zwölf Monatszeilen in Reihenfolge.</param>
    /// <param name="titleId">Die eindeutige Titel-Id für <c>aria-labelledby</c>.</param>
    /// <returns>Das SVG-Markup.</returns>
    public static string Render(IReadOnlyList<RepositoryStatisticsMonthlyCalculationPoint> monthlyPoints, string titleId)
    {
        ArgumentNullException.ThrowIfNull(monthlyPoints);

        var chart = new SvgChartBuilder(Width, Height);
        var concreteSummary = monthlyPoints.Count == 0
            ? "Keine Monatsdaten vorhanden."
            : "Monatswerte: " + string.Join("; ", monthlyPoints.Select(p =>
                p.MonthKey + ": neu " + p.NewIssuesCount.ToString(CultureInfo.InvariantCulture)
                + ", geschlossen " + p.ClosedIssuesCount.ToString(CultureInfo.InvariantCulture)
                + ", Backlog " + p.BacklogEnd.ToString(CultureInfo.InvariantCulture)));
        chart.Begin(titleId, "Aufgabenentwicklung der letzten zwölf Monate",
            "Balken: neue und geschlossene Issues je Monat; Linie: offener Backlog am Monatsende. " + concreteSummary);

        if (monthlyPoints.Count == 0)
        {
            chart.Text(Width / 2.0, Height / 2.0, "Keine Monatsdaten vorhanden.", "chart-empty");
            return chart.End();
        }

        var maxValue = monthlyPoints.Max(p => Math.Max(Math.Max(p.NewIssuesCount, p.ClosedIssuesCount), Math.Max(0, p.BacklogEnd)));
        var minValue = monthlyPoints.Min(p => Math.Min(0, p.BacklogEnd));
        chart.YAxis(maxValue, minValue: minValue);

        var slotWidth = chart.PlotWidth / (double)monthlyPoints.Count;
        var barWidth = Math.Max(3, slotWidth * 0.28);
        double? previousX = null;
        double? previousY = null;
        for (var index = 0; index < monthlyPoints.Count; index++)
        {
            var point = monthlyPoints[index];
            var centerX = chart.XForIndex(index, monthlyPoints.Count);

            // Balken und Backlog-Linie teilen dieselbe Y-Achse. Bei negativen Backlog-Werten
            // liegt die Basis der nichtnegativen Balken daher auf der sichtbaren Nulllinie,
            // nicht am unteren Diagrammrand.
            var zeroY = chart.YForValue(0, maxValue, minValue);
            var newHeight = zeroY - chart.YForValue(point.NewIssuesCount, maxValue, minValue);
            var closedHeight = zeroY - chart.YForValue(point.ClosedIssuesCount, maxValue, minValue);
            var baseY = zeroY;

            chart.Bar(centerX - barWidth - 1.5, baseY - newHeight, barWidth, newHeight, "chart-bar-new");
            chart.Bar(centerX + 1.5, baseY - closedHeight, barWidth, closedHeight, "chart-bar-closed");

            // Monatsschlüssel als Achsenlabel (yyyy-mm → mm/yy kompakt).
            var label = point.MonthKey.Length == 7
                ? point.MonthKey.Substring(5, 2) + "/" + point.MonthKey.Substring(2, 2)
                : point.MonthKey;
            chart.Text(centerX, Height - 24, label, "chart-tick");

            if (point.IsCurrentMonth)
            {
                // Abweichende Kontur und Text markieren den laufenden, unvollständigen Monat.
                chart.Bar(centerX - slotWidth / 2 + 2, chart.Top + 2, slotWidth - 4, chart.PlotHeight - 4, "chart-current-month");
                // Der zentrierte Text würde im rechtesten Monatsslot über den SVG-Rand hinaus
                // abgeschnitten; dort wird er rechtsbündig an der inneren rechten Kante verankert.
                if (index == monthlyPoints.Count - 1)
                {
                    chart.Text(chart.Right - 2, Height - 10, "laufender Monat (unvollständig)", "chart-current-label", anchor: "end");
                }
                else
                {
                    chart.Text(centerX, Height - 10, "laufender Monat (unvollständig)", "chart-current-label");
                }
            }

            var backlogY = chart.YForValue(point.BacklogEnd, maxValue, minValue);
            if (previousX is { } px && previousY is { } py)
            {
                chart.Line(px, py, centerX, backlogY, "chart-line-backlog");
            }

            chart.Circle(centerX, backlogY, 3, "chart-point-backlog");
            chart.Text(centerX, backlogY - 7, point.BacklogEnd.ToString(CultureInfo.InvariantCulture), "chart-value");
            previousX = centerX;
            previousY = backlogY;
        }

        return chart.End();
    }

    /// <summary>Rendert die zugehörige Textlegende unter dem Diagramm. Neben den Farbkästchen
    /// nennt die Legende ausdrücklich die feste Links-/Rechts-Position der beiden Balkenserien
    /// und die unterschiedliche Kontur, damit die Zuordnung farbunabhängig möglich ist.</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    public static void AppendLegend(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.Append("<ul class=\"chart-legend\">");
        sb.Append("<li><span class=\"legend-swatch swatch-new\"></span>Neue Issues (je Monat der <strong>linke</strong> Balken, ohne Kontur)</li>");
        sb.Append("<li><span class=\"legend-swatch swatch-closed swatch-outlined\"></span>Geschlossene Issues (je Monat der <strong>rechte</strong> Balken, mit zusätzlicher Kontur)</li>");
        sb.Append("<li><span class=\"legend-swatch swatch-backlog\"></span>Offener Backlog (Linie mit Monatsendwerten)</li>");
        sb.Append("</ul>");
    }
}
