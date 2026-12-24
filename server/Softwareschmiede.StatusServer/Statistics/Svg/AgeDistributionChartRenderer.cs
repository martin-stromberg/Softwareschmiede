using System.Globalization;
using System.Text;

namespace Softwareschmiede.StatusServer.Statistics.Svg;

/// <summary>Altersstruktur offener Issues als vier diskrete Balken mit Zahlenlabels
/// und Legende (0–7, 8–30, 31–90, über 90 Tage).</summary>
public static class AgeDistributionChartRenderer
{
    private const int Width = 480;
    private const int Height = 240;

    private static readonly (string Label, string CssClass)[] Buckets =
    [
        ("0–7 Tage", "chart-age-0"),
        ("8–30 Tage", "chart-age-1"),
        ("31–90 Tage", "chart-age-2"),
        ("über 90 Tage", "chart-age-3"),
    ];

    /// <summary>Rendert das inline SVG der Altersverteilung.</summary>
    /// <param name="age0To7">Offene Issues bis 7 Tage.</param>
    /// <param name="age8To30">Offene Issues von 8 bis 30 Tage.</param>
    /// <param name="age31To90">Offene Issues von 31 bis 90 Tage.</param>
    /// <param name="ageOver90">Offene Issues über 90 Tage.</param>
    /// <param name="titleId">Die eindeutige Titel-Id für <c>aria-labelledby</c>.</param>
    /// <returns>Das SVG-Markup.</returns>
    public static string Render(int age0To7, int age8To30, int age31To90, int ageOver90, string titleId)
    {
        var values = new[] { age0To7, age8To30, age31To90, ageOver90 };
        var chart = new SvgChartBuilder(Width, Height);
        chart.Begin(titleId, "Altersstruktur offener Issues",
            "Anzahl offener Issues je Altersklasse: 0–7 Tage " + age0To7.ToString(CultureInfo.InvariantCulture)
            + ", 8–30 Tage " + age8To30.ToString(CultureInfo.InvariantCulture)
            + ", 31–90 Tage " + age31To90.ToString(CultureInfo.InvariantCulture)
            + ", über 90 Tage " + ageOver90.ToString(CultureInfo.InvariantCulture) + ".");

        var maxValue = values.Max();
        if (maxValue <= 0)
        {
            chart.Text(Width / 2.0, Height / 2.0, "Keine offenen Issues vorhanden.", "chart-empty");
            return chart.End();
        }

        chart.YAxis(maxValue);
        var slotWidth = chart.PlotWidth / 4.0;
        var barWidth = slotWidth * 0.55;
        var baseY = chart.Top + chart.PlotHeight;
        for (var index = 0; index < 4; index++)
        {
            var centerX = chart.XForIndex(index, 4);
            var height = values[index] / (double)maxValue * chart.PlotHeight;
            chart.Bar(centerX - barWidth / 2, baseY - height, barWidth, height, Buckets[index].CssClass);
            chart.Text(centerX, baseY - height - 6, values[index].ToString(CultureInfo.InvariantCulture), "chart-value");
            chart.Text(centerX, Height - 22, Buckets[index].Label, "chart-tick");
        }

        return chart.End();
    }

    /// <summary>Rendert die zugehörige Textlegende unter dem Diagramm. Die Farbkästchen
    /// nutzen eigene <c>swatch-age-*</c>-Klassen mit <c>background</c>, weil die SVG-Eigenschaft
    /// <c>fill</c> der Balkenklassen auf HTML-Elemente nicht wirkt.</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    public static void AppendLegend(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.Append("<ul class=\"chart-legend\">");
        foreach (var (label, cssClass) in Buckets)
        {
            sb.Append("<li><span class=\"legend-swatch ")
                .Append(cssClass.Replace("chart-", "swatch-", StringComparison.Ordinal))
                .Append("\"></span>").Append(label).Append("</li>");
        }

        sb.Append("</ul>");
    }
}
