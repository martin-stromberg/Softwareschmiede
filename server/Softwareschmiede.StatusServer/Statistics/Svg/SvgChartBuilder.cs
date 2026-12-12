using System.Globalization;
using System.Text;

namespace Softwareschmiede.StatusServer.Statistics.Svg;

/// <summary>Interner Helfer für inline SVG-Diagramme: Skalen, Achsen, escaped Text
/// und Farbklassen. Farben nutzen CSS Custom Properties und sind in Light/Dark lesbar;
/// Farbe ist nie das alleinige Merkmal — Textlegenden, Werte und Formen werden zusätzlich
/// gerendert.</summary>
internal sealed class SvgChartBuilder
{
    private readonly StringBuilder _sb = new();
    private readonly int _width;
    private readonly int _height;
    private readonly int _padLeft;
    private readonly int _padBottom;
    private readonly int _padTop;
    private readonly int _padRight;

    public SvgChartBuilder(int width, int height, int padLeft = 44, int padBottom = 40, int padTop = 18, int padRight = 12)
    {
        _width = width;
        _height = height;
        _padLeft = padLeft;
        _padBottom = padBottom;
        _padTop = padTop;
        _padRight = padRight;
    }

    public int PlotWidth => _width - _padLeft - _padRight;

    public int PlotHeight => _height - _padTop - _padBottom;

    public static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string E(string? value) => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

    public SvgChartBuilder Begin(string titleId, string title, string description)
    {
        var descriptionId = titleId + "-desc";
        _sb.Append("<svg viewBox=\"0 0 ").Append(_width).Append(' ').Append(_height)
            .Append("\" role=\"img\" aria-labelledby=\"").Append(E(titleId))
            .Append("\" aria-describedby=\"").Append(E(descriptionId))
            .Append("\" class=\"chart\" xmlns=\"http://www.w3.org/2000/svg\">");
        _sb.Append("<title id=\"").Append(E(titleId)).Append("\">").Append(E(title)).Append("</title>");
        _sb.Append("<desc id=\"").Append(E(descriptionId)).Append("\">").Append(E(description)).Append("</desc>");
        return this;
    }

    public SvgChartBuilder YAxis(int maxValue, int ticks = 4, int minValue = 0)
    {
        // Negative Backlog-Werte werden als Datenqualitätssignal auf derselben linearen
        // Achse abgebildet statt an der Nulllinie abgeschnitten. Der positive Maximalwert
        // darf dabei auch 0 sein; die Achse braucht lediglich eine nichtleere Spanne.
        var axisMin = Math.Min(0, minValue);
        var axisMax = Math.Max(axisMin + 1, maxValue);
        var span = axisMax - axisMin;
        // Issue-Zahlen sind diskret: Die Tick-Werte werden ganzzahlig gewählt, damit jede
        // Beschriftung numerisch exakt zu ihrer Gitlinie passt. Der Schritt ist mindestens 1;
        // bei kleinen Bereichen entstehen so weniger, dafür korrekt beschriftete Linien statt
        // gerundeter Zwischenwerte an falschen Positionen. Der obere Achsenwert wird immer
        // als eigene Linie mit Beschriftung ergänzt, auch wenn der Schritt nicht aufgeht.
        var step = Math.Max(1, (int)Math.Ceiling(span / (double)ticks));
        var tickValues = new List<int>();
        for (var value = axisMin; value < axisMax; value += step)
        {
            tickValues.Add(value);
        }

        tickValues.Add(axisMax);
        foreach (var value in tickValues)
        {
            var y = _padTop + PlotHeight - ((value - axisMin) / (double)span * PlotHeight);
            _sb.Append("<line x1=\"").Append(_padLeft).Append("\" y1=\"").Append(F(y))
                .Append("\" x2=\"").Append(_width - _padRight).Append("\" y2=\"").Append(F(y))
                .Append("\" class=\"chart-grid\"/>");
            _sb.Append("<text x=\"").Append(_padLeft - 5).Append("\" y=\"").Append(F(y + 3.5))
                .Append("\" class=\"chart-tick\" text-anchor=\"end\">")
                .Append(value.ToString(CultureInfo.InvariantCulture))
                .Append("</text>");
        }

        return this;
    }

    public SvgChartBuilder Bar(double x, double y, double width, double height, string cssClass, string? strokeClass = null)
    {
        _sb.Append("<rect x=\"").Append(F(x)).Append("\" y=\"").Append(F(y))
            .Append("\" width=\"").Append(F(Math.Max(0.5, width))).Append("\" height=\"").Append(F(Math.Max(0, height)))
            .Append("\" class=\"").Append(cssClass).Append('"');
        if (strokeClass is not null)
        {
            _sb.Append(" stroke=\"").Append(strokeClass).Append("\"");
        }

        _sb.Append("/>");
        return this;
    }

    public SvgChartBuilder Line(double x1, double y1, double x2, double y2, string cssClass)
    {
        _sb.Append("<line x1=\"").Append(F(x1)).Append("\" y1=\"").Append(F(y1))
            .Append("\" x2=\"").Append(F(x2)).Append("\" y2=\"").Append(F(y2))
            .Append("\" class=\"").Append(cssClass).Append("\"/>");
        return this;
    }

    public SvgChartBuilder Circle(double cx, double cy, double radius, string cssClass)
    {
        _sb.Append("<circle cx=\"").Append(F(cx)).Append("\" cy=\"").Append(F(cy))
            .Append("\" r=\"").Append(F(radius)).Append("\" class=\"").Append(cssClass).Append("\"/>");
        return this;
    }

    public SvgChartBuilder Text(double x, double y, string text, string cssClass = "chart-label", string anchor = "middle")
    {
        _sb.Append("<text x=\"").Append(F(x)).Append("\" y=\"").Append(F(y))
            .Append("\" class=\"").Append(cssClass).Append("\" text-anchor=\"").Append(anchor).Append("\">")
            .Append(E(text)).Append("</text>");
        return this;
    }

    public string End()
    {
        _sb.Append("</svg>");
        return _sb.ToString();
    }

    public double XForIndex(int index, int count)
    {
        if (count <= 0)
        {
            return _padLeft;
        }

        return _padLeft + (index + 0.5) * PlotWidth / count;
    }

    public double YForValue(double value, double maxValue, double minValue = 0)
    {
        var axisMin = Math.Min(0, minValue);
        var axisMax = Math.Max(axisMin + 1, maxValue);
        var span = axisMax - axisMin;
        return _padTop + PlotHeight - Math.Clamp((value - axisMin) / span, 0, 1) * PlotHeight;
    }

    public int Left => _padLeft;

    /// <summary>Die rechte Kante der Zeichenfläche (rechter Innenrand).</summary>
    public int Right => _width - _padRight;

    public int Top => _padTop;

    public int Width => _width;

    public int Height => _height;
}
