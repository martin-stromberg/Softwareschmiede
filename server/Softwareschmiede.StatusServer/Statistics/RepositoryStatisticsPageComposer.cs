using System.Text;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics.Calculation;
using Softwareschmiede.StatusServer.Statistics.Svg;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Zustandsloser öffentlicher Composer der Repository-Statistikseite:
/// vollständiges HTML per <see cref="StringBuilder"/> über <c>PageShell.BeginPage</c>/<c>EndPage</c>;
/// alle Texte sind HTML-encodiert, externe Links nur über die http/https-Whitelist.</summary>
public sealed class RepositoryStatisticsPageComposer
{
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Composer.</summary>
    /// <param name="timeProvider">Die Zeitquelle für lokale Zeitumrechnung.</param>
    public RepositoryStatisticsPageComposer(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Rendert die komplette Statistikseite eines Repositories.</summary>
    /// <param name="model">Das read-only ViewModel.</param>
    /// <param name="user">Der Benutzerkontext für Shell und Antiforgery.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public string Render(RepositoryStatisticsPageViewModel model, PageUserContext? user)
    {
        ArgumentNullException.ThrowIfNull(model);

        var sb = new StringBuilder(8192);
        var canonicalUrl = PageShell.BasePath + "/repositories/" + model.RepositoryId + "/statistics";
        PageShell.BeginPage(
            sb,
            "Issue-Statistik " + model.FullName,
            user?.Theme ?? ThemePreference.Auto,
            user,
            model.MetaRefreshSeconds,
            model.MetaRefreshSeconds is null ? null : canonicalUrl);
        sb.Append(StatisticsCss);

        PageShell.AppendPageHead(sb, "Issue-Statistik " + model.FullName, "Repository-Statistiken");
        PageShell.AppendSemanticMessage(sb, model.StatusMessage, model.StatusMessageSeverity);

        RenderRepositoryHeader(sb, model);
        RenderDataFreshnessRow(sb, model, user);

        if (model.ScanActive)
        {
            RenderProgressCard(sb, model);
        }

        var showRetryOrError = !string.IsNullOrEmpty(model.LastError)
            || model.NextRetryUtc is not null && !model.ScanActive;
        if (showRetryOrError)
        {
            RenderRetryOrErrorCard(sb, model);
        }

        if (model.Snapshot is { } snapshot)
        {
            RenderMetricCards(sb, snapshot);
            RenderActivityChart(sb, snapshot);
            RenderAgeChart(sb, snapshot);
        }
        else if (!model.ScanActive)
        {
            RenderEmptyState(sb, model);
        }

        PageShell.EndPage(sb);
        return sb.ToString();
    }

    /// <summary>Rendert eine verständliche HTML-404-Seite für unbekannte Repository-Ids.</summary>
    /// <param name="repositoryId">Die angefragte numerische Id.</param>
    /// <param name="user">Der Benutzerkontext.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public string RenderNotFound(long repositoryId, PageUserContext? user)
    {
        var sb = new StringBuilder(2048);
        PageShell.BeginPage(sb, "Repository unbekannt", user?.Theme ?? ThemePreference.Auto, user);
        PageShell.AppendPageHead(sb, "Repository unbekannt", "Repository-Statistiken");
        sb.Append("<section class=\"card stat-empty\"><p>Die numerische Repository-Id ")
            .Append(repositoryId)
            .Append(" ist dem Repository-Katalog nicht bekannt. Repositories erscheinen hier, ")
            .Append("sobald sie über Konfiguration, automatische Erkennung, eine App-Installation, ")
            .Append("einen Webhook, ein SCM-Ereignis oder einen App-Snapshot eindeutig erkannt wurden.</p>")
            .Append("<p><a href=\"").Append(PageShell.BasePath).Append("/\">Zurück zur Statusübersicht</a></p></section>");
        PageShell.EndPage(sb);
        return sb.ToString();
    }

    private void RenderRepositoryHeader(StringBuilder sb, RepositoryStatisticsPageViewModel model)
    {
        sb.Append("<section class=\"card stat-repo\"><div class=\"stat-repo-head\"><h2>").Append(PageShell.E(model.FullName)).Append("</h2>");
        if (IsSafeUrl(model.HtmlUrl))
        {
            sb.Append("<a class=\"ext-link\" href=\"").Append(PageShell.E(model.HtmlUrl)).Append("\" rel=\"noopener noreferrer\" target=\"_blank\">Auf GitHub öffnen</a>");
        }

        sb.Append("</div><div class=\"stat-repo-meta\"><span class=\"stat-id\">ID ").Append(model.RepositoryId).Append("</span>");
        foreach (var label in model.SourceLabels)
        {
            sb.Append("<span class=\"chip\">").Append(PageShell.E(label)).Append("</span>");
        }

        if (model.LastSeenUtc is { } lastSeen)
        {
            sb.Append("<span class=\"stat-seen\">Zuletzt erkannt: ").Append(FormatLocal(lastSeen)).Append("</span>");
        }

        sb.Append("</div></section>");
    }

    private void RenderDataFreshnessRow(StringBuilder sb, RepositoryStatisticsPageViewModel model, PageUserContext? user)
    {
        sb.Append("<section class=\"card stat-freshness\"><div class=\"stat-freshness-row\"><div>");
        if (model.Snapshot is { } snapshot)
        {
            sb.Append("<div>Letzte erfolgreiche Aktualisierung: <strong>").Append(FormatLocal(model.LastSuccessUtc ?? snapshot.ComputedUtc)).Append("</strong></div>");
            sb.Append("<div>Datenstand der Issues: <strong>").Append(FormatLocal(snapshot.DataThroughUtc)).Append("</strong></div>");
            sb.Append("<div class=\"stat-hint\">Pull Requests werden nicht als Issues mitgezählt")
                .Append(model.SkippedPullRequestCount > 0
                    ? "; beim letzten Lauf wurden " + model.SkippedPullRequestCount + " Pull-Request-Einträge bewusst nicht mitgezählt"
                    : string.Empty)
                .Append(".</div>");
            if (snapshot.IsStale)
            {
                sb.Append("<div class=\"msg warn\">Der Datenstand ist veraltet; eine neue Aktualisierung ist empfohlen.</div>");
            }
        }
        else
        {
            sb.Append("<div>Es liegt noch kein erfolgreicher Datenstand vor.</div>");
        }

        // Die Zeitzone steht unabhängig vom ersten erfolgreichen Snapshot immer am Datenstand,
        // weil bereits Fortschritts-, Fehler- und Wiederanlaufzeiten lokal angezeigt werden.
        sb.Append("<div class=\"stat-tz\">Alle Uhrzeiten in lokaler Serverzeit (").Append(PageShell.E(DescribeLocalTimeZone())).Append(").</div>");
        sb.Append("</div><div class=\"refresh-action\"><form method=\"post\" action=\"").Append(PageShell.BasePath).Append("/repositories/")
            .Append(model.RepositoryId).Append("/statistics/refresh\" class=\"refresh-form\">");
        if (user is not null)
        {
            PageShell.AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        }

        var now = _timeProvider.GetUtcNow();
        string? blockedReason = null;
        var buttonText = "Jetzt aktualisieren";
        if (model.ScanActive)
        {
            buttonText = "Aktualisierung läuft …";
            blockedReason = "Eine Aktualisierung läuft bereits oder ist zur Ausführung eingereiht. Die Schaltfläche ist deshalb vorübergehend deaktiviert.";
        }
        else if (model.NextRetryUtc is { } retry && retry > now)
        {
            buttonText = "Aktualisierung derzeit gesperrt";
            blockedReason = IsAutomaticRetry(model)
                ? "GitHub hat die Aktualisierung vorübergehend gedrosselt. Ein neuer Versuch ist frühestens um "
                    + FormatLocal(retry) + " möglich; die Seite übernimmt ihn dann automatisch."
                // Ein terminal fehlgeschlagener Lauf wird nicht automatisch wiederholt; die
                // Sperrfrist verhindert nur einen zu frühen manuellen neuen Versuch.
                : "GitHub hat die Aktualisierung vorübergehend gedrosselt. Ein neuer Versuch ist frühestens um "
                    + FormatLocal(retry) + " möglich. Die Aktualisierung wird nicht automatisch wiederholt: "
                    + "Laden Sie die Seite nach diesem Zeitpunkt neu oder rufen Sie sie erneut auf, um die Aktualisierung selbst wieder zu starten.";
        }

        sb.Append("<button type=\"submit\" class=\"btn refresh-button\"");
        if (blockedReason is not null)
        {
            sb.Append(" disabled aria-disabled=\"true\" aria-describedby=\"refresh-blocked\"");
        }

        sb.Append('>').Append(buttonText).Append("</button></form>");
        if (blockedReason is not null)
        {
            sb.Append("<div id=\"refresh-blocked\" class=\"refresh-blocked\">").Append(PageShell.E(blockedReason)).Append("</div>");
        }

        sb.Append("</div></div></section>");
    }

    private void RenderEmptyState(StringBuilder sb, RepositoryStatisticsPageViewModel model)
    {
        // Der Leerzustand richtet sich nach dem tatsächlichen Handlungsraum: Bei ausstehendem
        // automatischem Wiederanlauf ist die Schaltfläche gesperrt und die Seite erklärt das
        // Warten; nur wenn die Schaltfläche tatsächlich verfügbar ist, wird auf sie verwiesen.
        sb.Append("<section class=\"card stat-empty\"><h2>Keine Statistikdaten</h2><p>");
        if (IsAutomaticRetry(model) && model.NextRetryUtc is { } retry)
        {
            sb.Append("Für dieses Repository liegen noch keine berechneten Statistikdaten vor, weil die erste Aktualisierung noch nicht erfolgreich war. ")
                .Append("Bitte warten Sie den automatischen erneuten Versuch ab: ");
            if (retry > _timeProvider.GetUtcNow())
            {
                sb.Append("Die Aktualisierung wird frühestens um ").Append(FormatLocal(retry)).Append(" automatisch fortgesetzt");
            }
            else
            {
                sb.Append("Die Aktualisierung wird in Kürze automatisch fortgesetzt");
            }

            sb.Append("; Sie müssen nichts weiter veranlassen.");
        }
        else if (!IsAutomaticRetry(model) && model.NextRetryUtc is { } blockedRetry && blockedRetry > _timeProvider.GetUtcNow())
        {
            // Terminal fehlgeschlagener Lauf mit Sperrfrist: Es gibt keinen automatischen
            // Wiederanlauf — die Nutzerin muss nach Ablauf der Frist selbst erneut auslösen.
            sb.Append("Für dieses Repository liegen noch keine berechneten Statistikdaten vor, weil die bisherigen Aktualisierungen fehlgeschlagen sind. ")
                .Append("Ein erneuter Versuch ist frühestens um ").Append(FormatLocal(blockedRetry)).Append(" möglich. ")
                .Append("Die Aktualisierung wird nicht automatisch wiederholt: Laden Sie die Seite nach diesem Zeitpunkt neu oder rufen Sie sie erneut auf, ")
                .Append("um die Aktualisierung über die Schaltfläche „Jetzt aktualisieren“ zu starten.");
        }
        else if (!string.IsNullOrEmpty(model.LastError))
        {
            sb.Append("Für dieses Repository liegen noch keine berechneten Statistikdaten vor, weil die bisherigen Aktualisierungen fehlgeschlagen sind. ")
                .Append("Prüfen Sie den oben genannten Fehlergrund; danach können Sie die Aktualisierung über die Schaltfläche „Jetzt aktualisieren“ erneut starten.");
        }
        else
        {
            sb.Append("Für dieses Repository liegen noch keine berechneten Statistikdaten vor. ")
                .Append("Starten Sie die Aktualisierung über die Schaltfläche „Jetzt aktualisieren“.");
        }

        sb.Append("</p></section>");
    }

    private void RenderProgressCard(StringBuilder sb, RepositoryStatisticsPageViewModel model)
    {
        sb.Append("<section class=\"card stat-progress\"><h2>Aktualisierung läuft</h2><dl class=\"stat-progress-grid\">");
        AppendDefinition(sb, "Status", DescribeSyncStatus(model.SyncStatus, model.ScanStartedUtc is not null || model.ProcessedIssueCount > 0));
        AppendDefinition(sb, "Schritt", DescribeStage(model.Stage));
        if (model.ScanStartedUtc is { } started)
        {
            AppendDefinition(sb, "Gestartet", FormatLocal(started));
        }

        // Die Anzahl abgerufener API-Listenseiten ist für Endanwender ohne Aussagewert
        // (U13); die fachlich verständliche Fortschrittsgröße ist die Zahl verarbeiteter Issues.
        AppendDefinition(sb, "Verarbeitete Issues", model.ProcessedIssueCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppendDefinition(sb, "Pull Requests bewusst nicht mitgezählt", model.SkippedPullRequestCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (model.DeletionCandidateCount > 0)
        {
            AppendDefinition(sb, "Prüfung nicht mehr vorhandener Issues", model.DeletionVerifiedCount + " von " + model.DeletionCandidateCount + " geprüft");
        }

        sb.Append("</dl><p class=\"stat-hint\">Die Gesamtmenge der zu lesenden Issues kann vorab nicht zuverlässig ermittelt werden; ")
            .Append("die gezeigten Zähler wachsen daher ohne Prozentangabe mit jeder verarbeiteten Seite. ")
            .Append("Die Seite aktualisiert sich automatisch mit dem aktuellen Fortschritt.</p></section>");
    }

    private void RenderRetryOrErrorCard(StringBuilder sb, RepositoryStatisticsPageViewModel model)
    {
        // Nur WaitingForRetry ist ein echter automatischer Wiederanlauf. Ein terminal
        // fehlgeschlagener Lauf (Failed) mit zukünftigem NextRetryUtc hat lediglich eine
        // Sperrfrist für den manuellen erneuten Versuch — ohne automatische Fortsetzung.
        var retryPending = IsAutomaticRetry(model) && model.NextRetryUtc is not null && !model.ScanActive;
        var retryRunning = model.ScanActive && !string.IsNullOrEmpty(model.LastError);
        var manualBlocked = !retryPending && !model.ScanActive
            && model.NextRetryUtc is { } blocked && blocked > _timeProvider.GetUtcNow();
        var cssClass = retryPending ? "stat-retry" : retryRunning ? "stat-info" : "stat-error";
        var title = retryRunning
            ? "Letzter Versuch fehlgeschlagen – Wiederholung läuft jetzt"
            : retryPending
                ? "Aktualisierung pausiert vorübergehend"
                : "Letzte Aktualisierung fehlgeschlagen";
        sb.Append("<section class=\"card ").Append(cssClass).Append("\"><h2>").Append(title).Append("</h2>");
        if (retryPending && model.NextRetryUtc is { } retry)
        {
            sb.Append("<p>Die Aktualisierung wird frühestens um <strong>").Append(FormatLocal(retry)).Append("</strong> automatisch fortgesetzt; ein früherer erneuter Versuch ist nicht möglich.</p>");
        }
        else if (retryRunning)
        {
            sb.Append("<p>Der letzte Versuch ist fehlgeschlagen. Die Wiederholung läuft bereits; Sie müssen nichts weiter veranlassen.</p>");
        }
        else if (manualBlocked && model.NextRetryUtc is { } blockedRetry)
        {
            sb.Append("<p>Die Aktualisierung ist endgültig fehlgeschlagen und wird <strong>nicht automatisch</strong> wiederholt. ")
                .Append("Ein erneuter Versuch ist frühestens um <strong>").Append(FormatLocal(blockedRetry)).Append("</strong> möglich. ")
                .Append("Laden Sie die Seite nach diesem Zeitpunkt neu oder rufen Sie sie erneut auf; die Schaltfläche „Jetzt aktualisieren“ steht dann wieder zur Verfügung.</p>");
        }
        else if (!model.ScanActive && model.NextRetryUtc is { } expiredRetry && expiredRetry <= _timeProvider.GetUtcNow())
        {
            sb.Append("<p>Die Aktualisierung ist endgültig fehlgeschlagen und wird nicht automatisch wiederholt. ")
                .Append("Die Sperrfrist ist abgelaufen; Sie können die Aktualisierung jetzt über die Schaltfläche „Jetzt aktualisieren“ erneut starten.</p>");
        }

        if (!string.IsNullOrEmpty(model.LastError))
        {
            sb.Append("<p>").Append(PageShell.E(DescribeError(model.LastError, model.Snapshot is not null, IsAutomaticRetry(model) || model.ScanActive))).Append("</p>");
            sb.Append("<details class=\"stat-technical-details\"><summary>Technische Details für die Diagnose</summary><p>");
            if (model.LastErrorUtc is { } errorUtc)
            {
                sb.Append("Gemeldet um ").Append(FormatLocal(errorUtc)).Append(". ");
            }

            sb.Append("Technischer Fehlertext: <code>").Append(PageShell.E(model.LastError)).Append("</code></p></details>");
        }

        if (model.Snapshot is { } snapshot)
        {
            sb.Append("<p class=\"msg warn\">Die zuletzt erfolgreich berechneten Daten bleiben verfügbar; angezeigter Stand vom ")
                .Append(FormatLocal(snapshot.ComputedUtc)).Append(".</p>");
        }

        sb.Append("</section>");
    }

    private static void RenderMetricCards(StringBuilder sb, RepositoryStatisticsSnapshotViewModel snapshot)
    {
        sb.Append("<section class=\"stat-metrics\">");
        AppendMetric(sb, "Offene Issues", snapshot.OpenIssuesCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppendMetric(sb, "Geschlossene Issues", snapshot.ClosedIssuesCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Verständliche Leerzustände statt unerklärtem Strich: ohne geschlossene Issues
        // bzw. ohne berechenbare Zeitwerte wird der Grund direkt an der Kennzahl genannt.
        var noClosedReason = snapshot.ClosedIssuesCount == 0
            ? "noch keine geschlossenen Issues"
            : "keine berechenbaren Zeitwerte";
        AppendMetric(
            sb,
            "Ø Bearbeitungszeit",
            FormatDuration(snapshot.AverageResolutionTime),
            snapshot.AverageResolutionTime is null ? noClosedReason : null);
        AppendMetric(
            sb,
            "Median Bearbeitungszeit",
            FormatDuration(snapshot.MedianResolutionTime),
            snapshot.MedianResolutionTime is null ? noClosedReason : null);

        AppendMetric(
            sb,
            "Backlog-Trend",
            DescribeTrend(snapshot),
            DescribeTrendSubtext(snapshot),
            DescribeTrendCssClass(snapshot));
        sb.Append("</section>");
        // Geltungsbereich sichtbar machen: Die Kennzahlen gelten über die gesamte
        // Synchronisationshistorie, während das Aktivitätsdiagramm nur zwölf Monate zeigt.
        sb.Append("<p class=\"stat-hint stat-scope-note\">Die Kennzahlen gelten insgesamt über alle synchronisierten Issues ")
            .Append("seit Beginn der Synchronisation — nicht nur für das zwölfmonatige Diagrammfenster.</p>");
        sb.Append("<section class=\"card stat-glossary\"><h2>Begriffe kurz erklärt</h2><dl>")
            .Append("<dt>Backlog</dt><dd>Die Anzahl der Issues, die zum betrachteten Zeitpunkt noch offen und nicht abgeschlossen sind.</dd>")
            .Append("<dt>Bearbeitungszeit</dt><dd>Die reine Kalenderdauer von der Erstellung bis zum Schließen eines Issues. Sie ist keine aktive Arbeitszeit und enthält auch Warte- und Wochenendzeiten.</dd>")
            .Append("<dt>Median</dt><dd>Der mittlere Wert aller Bearbeitungszeiten: Die eine Hälfte der geschlossenen Issues war schneller fertig, die andere Hälfte langsamer. Anders als der Durchschnitt (Ø) wird der Median von einzelnen ungewöhnlich langen oder kurzen Ausreißern kaum verzerrt.</dd>")
            .Append("<dt>Schwelle (Trend)</dt><dd>Der Backlog gilt erst dann als wachsend oder schrumpfend, wenn er sich im Vergleich um mindestens diese Anzahl von Issues verändert hat; kleinere Schwankungen gelten als stabil. Die Schwelle beträgt 5&nbsp;% des Backlogs am Vergleichszeitpunkt, mindestens jedoch 1&nbsp;Issue.</dd>")
            .Append("<dt>30-Tage-Vergleich</dt><dd>Der aktuelle Backlog wird mit dem Backlog vor 30 Tagen in lokaler Serverzeit verglichen. Bei kürzerer Historie wird der früheste verfügbare Vergleichspunkt verwendet und gekennzeichnet.</dd>")
            .Append("</dl></section>");

        if (snapshot.OpenIssuesCount == 0 && snapshot.ClosedIssuesCount == 0)
        {
            sb.Append("<section class=\"card stat-empty\"><p>Dieses Repository enthält aktuell keine Issues. ")
                .Append("Sobald Issues angelegt und synchronisiert werden, erscheinen hier Kennzahlen und Diagramme.</p></section>");
        }
    }

    private static void RenderActivityChart(StringBuilder sb, RepositoryStatisticsSnapshotViewModel snapshot)
    {
        sb.Append("<section class=\"card stat-chart\"><h2>Aufgabenentwicklung</h2>");
        if (snapshot.MonthlyPoints.Count == 0)
        {
            sb.Append("<p>Es liegen noch keine Monatsdaten vor.</p></section>");
            return;
        }

        // Horizontal scrollender Container: Auf schmalen Tablet-Breiten behält das SVG seine
        // Mindestbreite und damit lesbare Beschriftungen, statt unter die Lesbarkeitsgrenze
        // verkleinert zu werden; die Tabelle bleibt zusätzliche Alternative.
        sb.Append("<div class=\"chart-scroll\">");
        sb.Append(IssueActivityChartRenderer.Render(snapshot.MonthlyPoints, "activity-chart-title"));
        sb.Append("</div>");
        IssueActivityChartRenderer.AppendLegend(sb);
        sb.Append("<details class=\"chart-data\"><summary>Monatswerte als Tabelle anzeigen</summary><table><thead><tr><th>Monat</th><th>Neue Issues</th><th>Geschlossene Issues</th><th>Backlog am Monatsende</th></tr></thead><tbody>");
        foreach (var point in snapshot.MonthlyPoints)
        {
            sb.Append("<tr><th scope=\"row\">").Append(PageShell.E(FormatMonth(point.MonthKey))).Append(point.IsCurrentMonth ? " (laufend)" : string.Empty)
                .Append("</th><td>").Append(point.NewIssuesCount)
                .Append("</td><td>").Append(point.ClosedIssuesCount)
                .Append("</td><td>").Append(point.BacklogEnd)
                .Append("</td></tr>");
        }

        sb.Append("</tbody></table></details>");
        sb.Append("<p class=\"stat-hint\">Wiedereröffnungen können in den Monatswerten nicht exakt abgebildet werden; die Werte sind daher eine Näherung.</p>");
        if (snapshot.MonthlyPoints.Any(p => p.BacklogEnd < 0))
        {
            sb.Append("<p class=\"stat-hint\">Hinweis: Negative Backlog-Werte zeigen unvollständige oder inkonsistente Daten an ")
                .Append("(z. B. noch nicht vollständig synchronisierte historische Issues).</p>");
        }

        sb.Append("</section>");
    }

    private static void RenderAgeChart(StringBuilder sb, RepositoryStatisticsSnapshotViewModel snapshot)
    {
        sb.Append("<section class=\"card stat-chart\"><h2>Altersstruktur offener Issues</h2>");
        sb.Append(AgeDistributionChartRenderer.Render(
            snapshot.Age0To7Count, snapshot.Age8To30Count, snapshot.Age31To90Count, snapshot.AgeOver90Count, "age-chart-title"));
        AgeDistributionChartRenderer.AppendLegend(sb);
        sb.Append("<details class=\"chart-data\"><summary>Alterswerte als Tabelle anzeigen</summary><table><thead><tr><th>Alter offener Issues</th><th>Anzahl</th></tr></thead><tbody>")
            .Append("<tr><th scope=\"row\">0–7 Tage</th><td>").Append(snapshot.Age0To7Count).Append("</td></tr>")
            .Append("<tr><th scope=\"row\">8–30 Tage</th><td>").Append(snapshot.Age8To30Count).Append("</td></tr>")
            .Append("<tr><th scope=\"row\">31–90 Tage</th><td>").Append(snapshot.Age31To90Count).Append("</td></tr>")
            .Append("<tr><th scope=\"row\">über 90 Tage</th><td>").Append(snapshot.AgeOver90Count).Append("</td></tr>")
            .Append("</tbody></table></details>");
        if (snapshot.TrendUsesShortHistory)
        {
            sb.Append("<p class=\"stat-hint\">Hinweis: Die Historie umfasst erst ").Append(snapshot.HistoryDays)
                .Append(" Tage; Trendwerte sind mit Vorsicht zu lesen.</p>");
        }

        sb.Append("</section>");
    }

    private static string DescribeTrend(RepositoryStatisticsSnapshotViewModel snapshot)
    {
        // Richtungssymbol zusätzlich zur Farbe: Farbe ist nie das einzige Unterscheidungsmerkmal.
        return snapshot.TrendState switch
        {
            RepositoryStatisticsTrendState.Growing => "▲ Wachsend" + FormatDelta(snapshot.TrendDelta),
            RepositoryStatisticsTrendState.Shrinking => "▼ Schrumpfend" + FormatDelta(snapshot.TrendDelta),
            RepositoryStatisticsTrendState.Stable => "■ Stabil" + FormatDelta(snapshot.TrendDelta),
            _ => "Keine ausreichende Historie",
        };

        static string FormatDelta(int? delta)
            => delta is { } value ? " (" + (value > 0 ? "+" : value < 0 ? "−" : string.Empty) + Math.Abs(value) + ")" : string.Empty;
    }

    private static string? DescribeTrendSubtext(RepositoryStatisticsSnapshotViewModel snapshot)
    {
        if (snapshot.TrendState == RepositoryStatisticsTrendState.InsufficientHistory)
        {
            return "Der Trend wird ab einer Historie von 7 Tagen berechnet.";
        }

        if (snapshot.TrendThreshold is { } threshold)
        {
            var baseText = "Schwelle: ±" + threshold + " im 30-Tage-Vergleich";
            return snapshot.TrendUsesShortHistory
                ? baseText + " (verkürzte Historie: " + snapshot.HistoryDays + " Tage)"
                : baseText;
        }

        return null;
    }

    private static string? DescribeTrendCssClass(RepositoryStatisticsSnapshotViewModel snapshot)
        => snapshot.TrendState switch
        {
            RepositoryStatisticsTrendState.Growing => "trend-growing",
            RepositoryStatisticsTrendState.Shrinking => "trend-shrinking",
            RepositoryStatisticsTrendState.Stable => "trend-stable",
            _ => null,
        };

    /// <summary>Nur <c>WaitingForRetry</c> wird vom Worker automatisch wieder aufgenommen;
    /// <c>Failed</c> ist terminal — ein dort vorhandener Retry-Zeitpunkt ist nur eine
    /// Sperrfrist für den manuellen erneuten Versuch, keine automatische Wiederholung.</summary>
    private static bool IsAutomaticRetry(RepositoryStatisticsPageViewModel model)
        => string.Equals(model.SyncStatus, nameof(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry), StringComparison.Ordinal);

    /// <summary>Übersetzt den Sync-Status. Ein mit <c>Queued</c> erneut eingereihter,
    /// aber bereits begonnener Lauf (erkennbar an <paramref name="hasProgress"/>) wartet
    /// nicht auf seinen ersten Start, sondern budgetbedingt auf seine Fortsetzung.</summary>
    private static string DescribeSyncStatus(string? status, bool hasProgress)
        => status switch
        {
            "Queued" => hasProgress ? "wartet auf Fortsetzung" : "wartet auf Start",
            "Running" => "läuft",
            "WaitingForRetry" => "wartet auf erneuten Versuch",
            "Succeeded" => "abgeschlossen",
            "Failed" => "fehlgeschlagen",
            null => "–",
            _ => status,
        };

    private static string DescribeStage(string? stage)
        => stage switch
        {
            null => "Repository-Informationen werden geprüft",
            "Metadaten" => "Repository-Informationen werden geprüft",
            "Issues" => "Issues werden von GitHub eingelesen",
            "Loeschpruefung" => "Es wird geprüft, ob frühere Issues bei GitHub noch vorhanden sind",
            "Berechnung" => "Die Statistikwerte werden berechnet",
            _ => stage,
        };

    private static string DescribeError(string lastError, bool hasSnapshot, bool automaticRetry)
    {
        // Der Zusatz „gespeicherte Daten bleiben erhalten“ darf nur erscheinen, wenn
        // tatsächlich ein erfolgreicher Datenstand existiert — bei einer fehlgeschlagenen
        // Erstbefüllung wäre er eine falsche Zusicherung.
        var preservationHint = hasSnapshot
            ? " Bereits erfolgreich synchronisierte Daten bleiben dabei erhalten."
            : string.Empty;

        // Die Wiederanlauf-Anweisung muss zum tatsächlichen Zustand passen: Nur bei
        // WaitingForRetry bzw. einem bereits laufenden erneuten Versuch gibt es eine
        // automatische Fortsetzung. Ein terminal fehlgeschlagener Lauf (Failed) wird
        // nicht automatisch wiederholt — dann darf der Text das Warten darauf nicht
        // empfehlen, sondern muss auf den manuellen erneuten Versuch verweisen.
        var retryGuidance = automaticRetry
            ? " Bitte warten Sie den automatischen Wiederanlauf ab; Sie müssen nichts weiter veranlassen."
            : " Die Aktualisierung wird nicht automatisch wiederholt. Sobald die Schaltfläche „Jetzt aktualisieren“ wieder verfügbar ist, können Sie die Aktualisierung damit erneut starten.";

        // Handlungsanweisungen für nicht-technische Endanwender: Die für ihre Rolle
        // ausführbare Handlung (betreibende Person informieren, technische Details
        // weitergeben) steht an erster Stelle. Serverseitige Prüfungen (Netzwerk, DNS,
        // Firewall, Token, App-Installation) erfordern Betreiberzugang und werden
        // ausdrücklich als Hinweis an diese Rolle adressiert.
        const string operatorHint = " Bleibt der Fehler bestehen, informieren Sie bitte die Person, die den Statusserver betreibt (Administration), und geben Sie dabei die unten aufgeführten technischen Details weiter.";

        // Der persistierte Fehlertext hat die Form „kategorie: nachricht“; die Kategorie
        // wird in eine verständliche deutsche Erklärung mit Handlungsorientierung übersetzt.
        var category = lastError.Split(':', 2)[0].Trim();
        return category switch
        {
            "rate-limit" => "GitHub hat die Abfrage vorübergehend gedrosselt, weil das Kontingent aufgebraucht ist." + retryGuidance + preservationHint,
            "secondary-rate-limit" => "GitHub hat die Abfrage vorübergehend gedrosselt (sekundäres Limit)." + retryGuidance + preservationHint,
            "network" => "Die Verbindung des Statusservers zu GitHub ist fehlgeschlagen." + retryGuidance + operatorHint
                + " Hinweis für die betreibende Person: Netzwerk, DNS und Firewall des Servers prüfen.",
            "timeout" => "Die Anfrage an GitHub hat zu lange gedauert." + retryGuidance + operatorHint
                + " Hinweis für die betreibende Person: bei häufigen Zeitüberschreitungen die Verbindung des Servers zu GitHub prüfen.",
            "server" => "GitHub meldet einen vorübergehenden Serverfehler." + retryGuidance + preservationHint,
            "authentication" => "Die Anmeldung des Statusservers bei GitHub ist fehlgeschlagen. Bitte informieren Sie die Person, die den Statusserver betreibt (Administration), und geben Sie dabei die unten aufgeführten technischen Details weiter."
                + " Hinweis für die betreibende Person: hinterlegtes Token bzw. App-Installation und deren Berechtigung auf dieses Repository prüfen.",
            "not-found" => "Das Repository wurde bei GitHub nicht gefunden oder ist für die hinterlegten Zugangsdaten nicht sichtbar. Bitte informieren Sie die Person, die den Statusserver betreibt (Administration), und geben Sie dabei die unten aufgeführten technischen Details weiter."
                + " Hinweis für die betreibende Person: Owner und Namen des Repositories sowie die Berechtigung bzw. App-Installation prüfen.",
            "invalid-response" => "GitHub hat eine unerwartete Antwort geliefert. Bitte wiederholen Sie die Aktualisierung später; bleibt der Fehler bestehen, informieren Sie bitte die Person, die den Statusserver betreibt (Administration), und geben Sie dabei die technischen Details weiter.",
            _ => "Die Aktualisierung ist fehlgeschlagen. Bitte versuchen Sie es später erneut; bleibt der Fehler bestehen, informieren Sie bitte die Person, die den Statusserver betreibt (Administration), und geben Sie dabei die technischen Details weiter." + preservationHint,
        };
    }

    private static void AppendMetric(StringBuilder sb, string label, string value, string? subtext = null, string? cssClass = null)
    {
        sb.Append("<div class=\"card stat-metric");
        if (cssClass is not null)
        {
            sb.Append(' ').Append(cssClass);
        }

        sb.Append("\"><div class=\"stat-metric-value\">").Append(PageShell.E(value))
            .Append("</div><div class=\"stat-metric-label\">").Append(PageShell.E(label)).Append("</div>");
        if (subtext is not null)
        {
            sb.Append("<div class=\"stat-metric-sub\">").Append(PageShell.E(subtext)).Append("</div>");
        }

        sb.Append("</div>");
    }

    private static void AppendDefinition(StringBuilder sb, string term, string value)
    {
        sb.Append("<dt>").Append(PageShell.E(term)).Append("</dt><dd>").Append(PageShell.E(value)).Append("</dd>");
    }

    private static string FormatMonth(string monthKey)
    {
        return monthKey.Length == 7
            ? monthKey.Substring(5, 2) + "/" + monthKey.Substring(0, 4)
            : monthKey;
    }

    private static string FormatDuration(TimeSpan? duration)
    {
        if (duration is not { } value)
        {
            return "–";
        }

        if (value.TotalDays >= 1)
        {
            return value.Days == 1
                ? "1 Tag " + value.Hours + " Std."
                : value.Days + " Tage " + value.Hours + " Std.";
        }

        return value.Hours > 0
            ? value.Hours + " Std. " + value.Minutes + " min"
            : value.Minutes + " min";
    }

    private string FormatLocal(DateTimeOffset utc)
        => TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Local).ToString("dd.MM.yyyy HH:mm:ss");

    private string DescribeLocalTimeZone()
    {
        // Kompakte Zeitzonenangabe mit dem aktuell gültigen UTC-Offset.
        var offset = TimeZoneInfo.Local.GetUtcOffset(_timeProvider.GetUtcNow());
        var offsetText = (offset < TimeSpan.Zero ? "UTC−" : "UTC+") + offset.Duration().ToString(@"hh\:mm");
        var name = TimeZoneInfo.Local.StandardName;
        return name + " (" + offsetText + ")";
    }

    private static bool IsSafeUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    private const string StatisticsCss = """
        <style>
        :root{--chart-blue:#1d4ed8;--chart-green:#15803d;--chart-orange:#b45309;--chart-red:#b91c1c;--chart-lime:#4d7c0f}
        :root[data-theme="dark"]{--chart-blue:#93c5fd;--chart-green:#4ade80;--chart-orange:#fbbf24;--chart-red:#f87171;--chart-lime:#a3e635}
        @media (prefers-color-scheme:dark){:root:not([data-theme="light"]){--chart-blue:#93c5fd;--chart-green:#4ade80;--chart-orange:#fbbf24;--chart-red:#f87171;--chart-lime:#a3e635}}
        .stat-repo-head{display:flex;align-items:baseline;gap:12px;flex-wrap:wrap}
        .stat-repo-meta{display:flex;gap:8px;flex-wrap:wrap;align-items:center;margin-top:6px}
        .stat-id{font-family:monospace;opacity:.8}
        .chip{display:inline-block;padding:2px 8px;border-radius:10px;background:var(--chip-bg,rgba(127,127,127,.18));font-size:.8em}
        .stat-seen{opacity:.75;font-size:.9em}
        .stat-freshness-row{display:flex;justify-content:space-between;gap:12px;flex-wrap:wrap;align-items:center}
        .stat-tz{opacity:.7;font-size:.85em}
        .stat-metrics{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px;margin:16px 0}
        .stat-metric-value{font-size:1.7em;font-weight:600}
        .stat-metric-label{opacity:.75;font-size:.9em}
        .stat-progress-grid{display:grid;grid-template-columns:max-content 1fr;gap:4px 16px}
        .stat-progress-grid dt{opacity:.75}
        .stat-hint{opacity:.75;font-size:.85em}
        .chart{max-width:100%;height:auto;display:block}
        .chart-scroll{overflow-x:auto;-webkit-overflow-scrolling:touch}
        .chart-scroll .chart{min-width:640px}
        .chart-grid{stroke:currentColor;stroke-opacity:.12;stroke-width:1}
        .chart-tick,.chart-label{fill:currentColor;opacity:.7;font-size:11px}
        .chart-value{fill:currentColor;opacity:.85;font-size:10px}
        .chart-empty{fill:currentColor;opacity:.6;font-size:13px}
        .chart-bar-new{fill:var(--chart-blue)}
        .chart-bar-closed{fill:var(--chart-green);stroke:currentColor;stroke-opacity:.5;stroke-width:1.2}
        .chart-line-backlog{stroke:var(--chart-red);stroke-width:2}
        .chart-point-backlog{fill:var(--chart-red)}
        .chart-current-month{fill:none;stroke:currentColor;stroke-opacity:.45;stroke-dasharray:4 3}
        .chart-current-label{fill:currentColor;opacity:.7;font-size:10px}
        .chart-age-0{fill:var(--chart-green)}
        .chart-age-1{fill:var(--chart-lime)}
        .chart-age-2{fill:var(--chart-orange)}
        .chart-age-3{fill:var(--chart-red)}
        .chart-legend{list-style:none;display:flex;gap:16px;flex-wrap:wrap;padding:0;font-size:.85em}
        .legend-swatch{display:inline-block;width:12px;height:12px;border-radius:3px;margin-right:5px;vertical-align:-1px}
        .swatch-new{background:var(--chart-blue)}
        .swatch-closed{background:var(--chart-green)}
        .swatch-outlined{outline:1.5px solid currentColor;outline-offset:-1.5px}
        .swatch-backlog{background:var(--chart-red)}
        .swatch-age-0{background:var(--chart-green)}
        .swatch-age-1{background:var(--chart-lime)}
        .swatch-age-2{background:var(--chart-orange)}
        .swatch-age-3{background:var(--chart-red)}
        .stat-metric-sub{opacity:.72;font-size:.78em;margin-top:4px}
        .stat-metric.trend-growing .stat-metric-value{color:var(--chart-red)}
        .stat-metric.trend-shrinking .stat-metric-value{color:var(--chart-green)}
        .stat-metric.trend-stable .stat-metric-value{color:var(--chart-orange)}
        .stat-metric.trend-growing{border-left:4px solid var(--chart-red)}
        .stat-metric.trend-shrinking{border-left:4px solid var(--chart-green)}
        .stat-metric.trend-stable{border-left:4px solid var(--chart-orange)}
        .stat-chart svg{max-width:100%}
        .refresh-action{max-width:330px;min-width:220px}
        .refresh-form{margin-bottom:0}
        .refresh-button{min-height:44px;padding:10px 18px;white-space:normal}
        .refresh-blocked{font-size:.82rem;color:var(--muted);margin-top:6px;line-height:1.35}
        .stat-error{border-left:5px solid var(--danger-strong);background:var(--err-bg)}
        .stat-error h2{color:var(--err-fg)}
        .stat-retry{border-left:5px solid var(--warn-strong);background:var(--warn-bg)}
        .stat-retry h2{color:var(--warn-fg)}
        .stat-info{border-left:5px solid var(--accent);background:var(--accent-soft-bg)}
        .stat-info h2{color:var(--accent-soft-fg)}
        .stat-scope-note{margin:4px 2px 10px}
        .stat-technical-details{margin-top:8px;font-size:.85em}
        .stat-technical-details summary{cursor:pointer;color:var(--muted);padding:7px 4px;min-height:24px}
        .stat-technical-details code{overflow-wrap:anywhere}
        .stat-glossary dl{display:grid;grid-template-columns:max-content 1fr;gap:6px 14px;font-size:.9em}
        .stat-glossary dt{font-weight:600}
        .stat-glossary dd{margin:0;color:var(--muted)}
        .chart-data{margin-top:10px;font-size:.88em}
        .chart-data summary{cursor:pointer;font-weight:600;color:var(--accent);padding:7px 4px;min-height:24px}
        .chart-data table{margin-top:8px;font-size:.85rem}
        @media (max-width:900px){.stat-metrics{grid-template-columns:repeat(2,1fr)}}
        @media (min-width:901px){.stat-metrics{grid-template-columns:repeat(6,minmax(0,1fr))}.stat-metrics .stat-metric:nth-child(5){grid-column:span 2}}
        @media (max-width:640px){.stat-metrics{grid-template-columns:1fr}.stat-glossary dl{grid-template-columns:1fr}}
        </style>
        """;
}
