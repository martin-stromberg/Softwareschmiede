using System.Net;
using System.Text;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.Status;

/// <summary>
/// Rendert die read-only Status-Seite als server-seitiges HTML im Design
/// „Precision Operations": Gesamtstatus-Kopfzeile, Instanzkarten, instanz-
/// übergreifende Tabelle „Aktuelle Aufgaben", Feed „Letzte SCM-Ereignisse",
/// GitHub-Bereich und geführter Onboarding-Leerzustand.
/// </summary>
public sealed class StatusPageComposer
{
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Composer.</summary>
    /// <param name="timeProvider">Die Zeitquelle für Anzeige- und Veraltungsberechnungen.</param>
    public StatusPageComposer(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Rendert die komplette Status-Seite.</summary>
    /// <param name="instances">Die bekannten App-Instanzen aus dem Snapshot-Cache.</param>
    /// <param name="gitHub">Die aggregierten GitHub-Repository-Stati.</param>
    /// <param name="refreshSeconds">Das Meta-Refresh-Intervall der Seite.</param>
    /// <param name="user">Der Benutzerkontext für die Navigationszeile (Abmelden, Admin-Links).</param>
    /// <param name="discovery">Optionaler repository-übergreifender Discovery-Status;
    /// bei <see langword="null"/> bleibt das HTML unverändert.</param>
    /// <param name="catalogEntries">Die deduplizierten Repository-Katalogeinträge für den
    /// kompakten Abschnitt „Repository-Statistiken" und die kontextuellen Statistik-Links.</param>
    /// <returns>Das vollständige HTML-Dokument.</returns>
    public string Render(
        IReadOnlyList<InstanceSnapshotView> instances,
        IReadOnlyList<GitHubRepositoryStatus> gitHub,
        int refreshSeconds,
        PageUserContext user,
        GitHubRepositoryDiscoveryStatus? discovery = null,
        IReadOnlyList<GitHubRepositoryCatalogEntry>? catalogEntries = null)
    {
        var now = _timeProvider.GetUtcNow();
        var sb = new StringBuilder(16_000);
        sb.Append("<!doctype html><html lang=\"de\" data-theme=\"").Append(PageShell.ThemeName(user.Theme)).Append("\">");
        sb.Append("<head><meta charset=\"utf-8\">");
        sb.Append("<meta http-equiv=\"refresh\" content=\"").Append(refreshSeconds).Append("\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append("<title>Softwareschmiede-Status</title><style>");
        sb.Append(PageShell.ThemeCss).Append(Css).Append(PageShell.NavCss);
        sb.Append("</style></head><body>");
        PageShell.AppendShellHeader(sb, user);
        sb.Append("<div class=\"page\">");

        RenderPageHead(sb, instances, now);
        sb.Append("<div class=\"meta-line\">Stand ")
            .Append(FmtTime(now, now))
            .Append(" UTC · Aktualisierung alle ")
            .Append(refreshSeconds)
            .Append(" s · <a href=\"").Append(PageShell.BasePath).Append("/status.json\">")
            .Append(PageShell.BasePath).Append("/status.json</a>")
            .Append(" · <a class=\"reload\" href=\"\">Neu laden</a></div>");

        sb.Append("<section class=\"inst-section\"><h2>App-Instanzen <span class=\"count-chip\">")
            .Append(instances.Count)
            .Append(instances.Count == 1 ? " Instanz registriert" : " Instanzen registriert")
            .Append("</span></h2>");
        if (instances.Count == 0)
        {
            RenderOnboarding(sb, user);
        }
        else
        {
            sb.Append("<div class=\"inst-grid\">");
            foreach (var instance in instances)
                RenderInstanceCard(sb, instance, now);
            sb.Append("</div>");
        }

        sb.Append("</section>");

        if (instances.Count > 0)
        {
            var catalogLookup = new RepositoryCatalogLookup(catalogEntries);
            RenderTasksTable(sb, instances, now, refreshSeconds, catalogLookup);
            RenderScmFeed(sb, instances, now, catalogLookup);
        }

        if (discovery is not null)
            RenderGitHubDiscovery(sb, discovery, now);

        foreach (var repo in gitHub)
            RenderGitHubRepository(sb, repo, now);

        if (catalogEntries is not null)
            RenderRepositoryCatalog(sb, catalogEntries, now);

        sb.Append("<footer class=\"page-foot\"><span>softwareschmiede-status · server-gerendert · read-only</span>")
            .Append("<a class=\"reload\" href=\"\">Seite neu laden</a></footer>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private void RenderPageHead(StringBuilder sb, IReadOnlyList<InstanceSnapshotView> instances, DateTimeOffset now)
    {
        var anyConnected = instances.Any(i => i.Connected);
        var badge = instances.Count == 0
            ? ("offline", "keine Daten")
            : anyConnected
                ? (instances.Any(i => i.IsStale) ? ("stale", "teilweise veraltet") : ("online", "online"))
                : ("offline", "offline");
        sb.Append("<div class=\"page-head\"><div class=\"title-row\"><h1>Status</h1>");
        sb.Append("<span class=\"badge ").Append(badge.Item1).Append("\"><span class=\"dot\"></span>")
            .Append(badge.Item2).Append("</span></div>");
        sb.Append("<div class=\"page-sub\">Übersicht aller registrierten App-Instanzen, ")
            .Append("aktiven Aufgaben und externer Datenquellen</div>");
        sb.Append("</div>");
    }

    private static void RenderInstanceCard(StringBuilder sb, InstanceSnapshotView instance, DateTimeOffset now)
    {
        var displayName = instance.InstanceName ?? ShortId(instance.InstanceId);
        var chip = !instance.Connected
            ? ("offline", "Offline")
            : instance.IsStale
                ? ("stale", "Veraltet")
                : ("online", "Online");

        sb.Append("<div class=\"inst-card\">");
        if (!instance.Connected)
        {
            sb.Append("<div class=\"card-warn\">Instanz offline seit ")
                .Append(FmtAgo(instance.LastSeenUtc, now))
                .Append(" — Daten veraltet.</div>");
        }
        else if (instance.IsStale)
        {
            sb.Append("<div class=\"card-warn\">Kein Snapshot seit ")
                .Append(FmtAgo(instance.LastSeenUtc, now))
                .Append(" — Daten ggf. veraltet.</div>");
        }

        sb.Append("<div class=\"inst-head\"><div><div class=\"inst-name\">")
            .Append(E(displayName)).Append("</div><div class=\"inst-id\">")
            .Append(E(ShortId(instance.InstanceId))).Append("</div></div>");
        sb.Append("<div class=\"inst-chips\"><span class=\"badge ").Append(chip.Item1)
            .Append("\"><span class=\"dot\"></span>").Append(chip.Item2).Append("</span>");
        if (instance.Snapshot?.AppVersion is { Length: > 0 } version)
            sb.Append("<span class=\"chip ver\">").Append(E(version)).Append("</span>");
        sb.Append("</div></div>");

        if (instance.Snapshot is { } snapshot)
        {
            sb.Append("<div class=\"kv-grid\">");
            sb.Append("<div class=\"kv\"><span class=\"kv-label\">Letzter Kontakt</span><span class=\"kv-value")
                .Append(instance.IsStale ? " err" : string.Empty).Append("\">")
                .Append(FmtAgo(instance.LastSeenUtc, now)).Append("</span></div>");
            sb.Append("<div class=\"kv\"><span class=\"kv-label\">Aktive Automatisierungen</span>")
                .Append("<span class=\"kv-value\">").Append(snapshot.RunningAutomationsCount).Append("</span></div>");
            sb.Append("</div>");
        }
        else
        {
            sb.Append("<div class=\"empty\">Noch kein Snapshot empfangen.</div>");
        }

        sb.Append("</div>");
    }

    private static void RenderTasksTable(StringBuilder sb, IReadOnlyList<InstanceSnapshotView> instances,
        DateTimeOffset now, int refreshSeconds, RepositoryCatalogLookup catalogLookup)
    {
        var rows = instances
            .SelectMany(i => (i.Snapshot?.WorkItems ?? [])
                .Select(w => (Instance: i, Item: w)))
            .ToList();

        sb.Append("<section><h2>Aktuelle Aufgaben <span class=\"count-chip\">")
            .Append(rows.Count)
            .Append(rows.Count == 1 ? " Aufgabe" : " Aufgaben")
            .Append("</span></h2>");
        if (rows.Count == 0)
        {
            sb.Append("<div class=\"empty\">Keine aktiven Aufgaben.</div>");
        }
        else
        {
            sb.Append("<table class=\"tasks\"><thead><tr>")
                .Append("<th>Aufgabe</th><th>Status</th><th>Substatus</th><th>Art / Zweck</th>")
                .Append("<th>Instanz</th><th>Repository</th><th>Referenzen</th>")
                .Append("<th class=\"right\">Letzter Heartbeat</th></tr></thead><tbody>");
            foreach (var (instance, item) in rows)
                RenderTaskRow(sb, instance, item, now, catalogLookup);
            sb.Append("</tbody></table>");

            var paused = rows.Count(r => r.Item.PausedUntilUtc is { } until && until > now);
            var waiting = rows.Count(r => r.Item.RunStatus == "WaitingForInput"
                && !(r.Item.PausedUntilUtc is { } until2 && until2 > now));
            var active = rows.Count - paused - waiting;
            sb.Append("<div class=\"table-foot\"><span>")
                .Append(active).Append(" aktiv · ").Append(waiting).Append(" wartend · ")
                .Append(paused).Append(" pausiert</span>")
                .Append("<span>Aktualisierungsintervall: ").Append(refreshSeconds).Append(" s</span></div>");
        }

        sb.Append("</section>");
    }

    private static void RenderTaskRow(StringBuilder sb, InstanceSnapshotView instance,
        StatusSnapshotWorkItem item, DateTimeOffset now, RepositoryCatalogLookup catalogLookup)
    {
        sb.Append("<tr").Append(instance.IsStale ? " class=\"dim\"" : string.Empty).Append("><td>");
        if (item.IssueNumber is { } n)
            AppendRefChip(sb, $"#{n}", item.IssueUrl);
        sb.Append("<span class=\"task-title\">").Append(E(item.Title)).Append("</span></td>");
        sb.Append("<td>").Append(RunPill(item, now)).Append("</td>");
        sb.Append("<td class=\"muted\">").Append(E(SubStatusText(item, now))).Append("</td>");
        sb.Append("<td class=\"muted\">").Append(E(KindPurposeText(item))).Append("</td>");
        sb.Append("<td class=\"muted\">").Append(E(instance.InstanceName ?? ShortId(instance.InstanceId))).Append("</td>");
        sb.Append("<td class=\"muted\">").Append(E(item.RepositoryName ?? "–"));
        if (ResolveTaskRepositoryEntry(item, catalogLookup) is { } taskRepoEntry)
        {
            sb.Append(" <a class=\"stat-link\" href=\"").Append(PageShell.BasePath)
                .Append("/repositories/").Append(taskRepoEntry.RepositoryId)
                .Append("/statistics\" title=\"Issue-Statistik des Repositories\">Statistik</a>");
        }

        sb.Append("</td>");
        sb.Append("<td class=\"refs\">");
        // Fremd-Snapshots können null-Listen liefern — defensiv lesen wie WorkItems/ScmEvents.
        foreach (var pr in item.PullRequests ?? [])
        {
            AppendRefChip(sb, $"PR #{pr.Number}", pr.Url, pr.Title);
            if (!string.IsNullOrEmpty(pr.Status))
                sb.Append("<span class=\"chip type\">").Append(E(pr.Status)).Append("</span> ");
        }

        sb.Append("</td>");
        sb.Append("<td class=\"hb right muted")
            .Append(instance.IsStale ? " err" : string.Empty).Append("\">")
            .Append(FmtAgo(item.LastHeartbeatUtc, now)).Append("</td></tr>");
    }

    /// <summary>Ermittelt den eindeutigen Katalogeintrag einer Aufgabenzeile über die
    /// Identitäten der Aufgabe: zuerst die <c>IssueUrl</c> (owner/repo aus der GitHub-URL),
    /// dann die PR-<c>RepositoryId</c> im Format <c>owner/repo</c>, zuletzt ein exakt
    /// katalogisierter vollständiger Repository-Name. Bare lokale Anzeigenamen werden
    /// niemals geraten — ohne eindeutige Identität bleibt die Zelle reiner Text.</summary>
    private static GitHubRepositoryCatalogEntry? ResolveTaskRepositoryEntry(
        StatusSnapshotWorkItem item, RepositoryCatalogLookup catalogLookup)
    {
        if (GitHubRepositoryObservationParser.TryParseFullNameFromUrl(item.IssueUrl) is { } issueFullName
            && catalogLookup.TryFindByFullName(issueFullName) is { } byIssueUrl)
        {
            return byIssueUrl;
        }

        foreach (var pr in item.PullRequests ?? [])
        {
            if (!string.IsNullOrWhiteSpace(pr.RepositoryId)
                && pr.RepositoryId.Contains('/')
                && catalogLookup.TryFindByFullName(pr.RepositoryId.Trim()) is { } byPullRequest)
            {
                return byPullRequest;
            }

            // Auch die PR-URL ist eine eindeutige GitHub-Identität.
            if (GitHubRepositoryObservationParser.TryParseFullNameFromUrl(pr.Url) is { } prFullName
                && catalogLookup.TryFindByFullName(prFullName) is { } byPrUrl)
            {
                return byPrUrl;
            }
        }

        if (item.RepositoryName is { } repoName)
        {
            return catalogLookup.TryFindByFullName(repoName);
        }

        return null;
    }

    private static void RenderScmFeed(StringBuilder sb, IReadOnlyList<InstanceSnapshotView> instances,
        DateTimeOffset now, RepositoryCatalogLookup catalogLookup)
    {
        var events = instances
            .SelectMany(i => (i.Snapshot?.ScmEvents ?? [])
                .Select(e => (Instance: i, Event: e)))
            .OrderByDescending(x => x.Event.ReceivedUtc)
            .ToList();

        sb.Append("<section><h2>Letzte SCM-Ereignisse <span class=\"count-chip\">")
            .Append(events.Count)
            .Append(events.Count == 1 ? " Ereignis" : " Ereignisse")
            .Append("</span></h2>");
        sb.Append("<div class=\"page-sub\">Eingehende SCM-Ereignisse der gekoppelten Instanzen</div>");
        if (events.Count == 0)
        {
            sb.Append("<div class=\"empty\">Keine Ereignisse.</div>");
        }
        else
        {
            sb.Append("<div class=\"feed\">");
            foreach (var (instance, e) in events)
            {
                var (type, reference) = SplitReference(e.ReferenceDisplay);
                sb.Append("<div class=\"feed-row\"><div class=\"feed-main\">")
                    .Append(ScmStatusPill(e.Status));
                if (type is not null)
                    sb.Append("<span class=\"chip type\">").Append(E(type)).Append("</span>");
                sb.Append("<span class=\"feed-text\">").Append(E(e.Reason ?? "Ereignis")).Append("</span></div>");
                sb.Append("<div class=\"feed-meta\">");
                AppendRefChip(sb, reference ?? "Ereignis", e.Url);
                if (e.Url is { } eventUrl && catalogLookup.TryFindByUrlPrefix(eventUrl) is { } feedRepoEntry)
                {
                    sb.Append("<a class=\"stat-link\" href=\"").Append(PageShell.BasePath)
                        .Append("/repositories/").Append(feedRepoEntry.RepositoryId)
                        .Append("/statistics\" title=\"Issue-Statistik des Repositories\">Statistik</a>");
                }
                sb.Append("<span class=\"inst\">").Append(E(instance.InstanceName ?? ShortId(instance.InstanceId)))
                    .Append("</span>");
                sb.Append("<span class=\"feed-time\">").Append(FmtAgo(e.ReceivedUtc, now)).Append("</span>");
                sb.Append("</div></div>");
            }

            sb.Append("</div>");
        }

        sb.Append("</section>");
    }

    /// <summary>Teilt eine SCM-<c>ReferenceDisplay</c>-Anzeige (z. B. „IssueComment #478")
    /// am letzten Leerzeichen in Event-Typ und Referenz-Rest; einzeilige Anzeigen ohne
    /// Leerzeichen gelten komplett als Referenz.</summary>
    private static (string? Type, string? Reference) SplitReference(string? referenceDisplay)
    {
        if (string.IsNullOrWhiteSpace(referenceDisplay))
            return (null, null);

        var trimmed = referenceDisplay.Trim();
        var idx = trimmed.LastIndexOf(' ');
        return idx > 0
            ? (trimmed[..idx], trimmed[(idx + 1)..])
            : (null, trimmed);
    }

    /// <summary>Rendert den repository-übergreifenden Discovery-Abschnitt — nur bei
    /// Fehler, Stale-Nutzung, Kappung oder leerem Ergebnis; im störungsfreien Normalfall
    /// mit erkannten Repositories bleibt die Seite frei von zusätzlichem Noise.</summary>
    private static void RenderGitHubDiscovery(StringBuilder sb, GitHubRepositoryDiscoveryStatus discovery,
        DateTimeOffset now)
    {
        var hasError = discovery.Error is not null;
        var isEmpty = discovery.RepositoryCount == 0 && !hasError;
        if (!hasError && !discovery.UsesStaleData && !discovery.IsTruncated && !isEmpty)
            return;

        sb.Append("<section><h2>GitHub Repository-Erkennung ")
            .Append("<span class=\"src gh\">GitHub · ").Append(E(discovery.Mode)).Append("</span></h2>");

        if (hasError)
        {
            sb.Append("<div class=\"err-card\"><h3>Die automatische Repository-Erkennung ist fehlgeschlagen</h3><p>")
                .Append(E(discovery.Error));
            if (discovery.ErrorUtc is { } errUtc)
                sb.Append(" (").Append(FmtTime(errUtc, now)).Append(" UTC)");
            sb.Append("</p><a class=\"reload\" href=\"\">Erneut prüfen</a></div>");
        }

        if (discovery.UsesStaleData)
        {
            sb.Append("<div class=\"card-warn\">Die Erkennungsdaten sind veraltet");
            if (discovery.FetchedUtc is { } fetched)
                sb.Append(" — Datenstand ").Append(FmtTime(fetched, now)).Append(" UTC");
            sb.Append(".</div>");
        }

        if (discovery.IsTruncated)
        {
            sb.Append("<div class=\"card-warn\">Die Erkennung wurde auf ")
                .Append(discovery.MaxRepositories)
                .Append(discovery.MaxRepositories == 1
                    ? " zusätzliches Repository begrenzt"
                    : " zusätzliche Repositories begrenzt")
                .Append(" (GitHub:AutoDiscoverMaxRepositories); weitere erkannte Repositories werden nicht angezeigt.</div>");
        }

        if (isEmpty)
        {
            sb.Append("<div class=\"empty\">Die automatische Erkennung hat keine zusätzlichen Repositories gefunden. ")
                .Append("Filtereinstellungen (Forks, Archive, Sichtbarkeit) können die Erkennungsmenge einschränken.</div>");
        }

        sb.Append("</section>");
    }

    /// <summary>Rendert den kompakten Abschnitt „Repository-Statistiken": alle deduplizierten
    /// Katalog-Repositories mit Anzeigename, historischen Quellen-Chips, „Zuletzt erkannt"
    /// und numerischem Statistik-Link. Installations-/webhook-/scm-/app-erkannte Repositories
    /// ohne eigene GitHub-Statussektion erhalten hier ihren Repository-Kontext.</summary>
    private static void RenderRepositoryCatalog(
        StringBuilder sb,
        IReadOnlyList<GitHubRepositoryCatalogEntry> catalogEntries,
        DateTimeOffset now)
    {
        if (catalogEntries.Count == 0)
        {
            return;
        }

        sb.Append("<section><h2>Repository-Statistiken <span class=\"count-chip\">")
            .Append(catalogEntries.Count).Append(catalogEntries.Count == 1 ? " Repository" : " Repositories")
            .Append("</span></h2>");
        sb.Append("<div class=\"gh-card\"><table class=\"stat-catalog\"><thead><tr>")
            .Append("<th>Repository</th><th>Erkennungsquellen</th><th>Zuletzt erkannt</th><th></th>")
            .Append("</tr></thead><tbody>");
        foreach (var entry in catalogEntries.OrderBy(e => e.FullNameNormalized, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("<tr><td>");
            if (IsSafeHttpUrl(entry.HtmlUrl))
                sb.Append("<a href=\"").Append(E(entry.HtmlUrl)).Append("\">").Append(E(entry.FullName)).Append("</a>");
            else
                sb.Append(E(entry.FullName));
            sb.Append("</td><td>");
            foreach (var label in SourceLabels(entry.Sources))
            {
                sb.Append("<span class=\"chip\">").Append(E(label)).Append("</span> ");
            }

            sb.Append("</td><td>").Append(FmtTime(entry.LastSeenUtc, now)).Append(" UTC</td><td>");
            sb.Append("<a class=\"stat-link\" href=\"").Append(PageShell.BasePath)
                .Append("/repositories/").Append(entry.RepositoryId).Append("/statistics\">Issue-Statistik</a>");
            sb.Append("</td></tr>");
        }

        sb.Append("</tbody></table></div></section>");
    }

    /// <summary>Lesbare historische Erkennungsquellen eines Katalogeintrags.</summary>
    internal static IReadOnlyList<string> SourceLabels(int sources)
    {
        var labels = new List<string>();
        var flags = (RepositoryDiscoverySource)sources;
        if (flags.HasFlag(RepositoryDiscoverySource.Configured))
            labels.Add("Konfiguration");
        if (flags.HasFlag(RepositoryDiscoverySource.AutoDiscovered))
            labels.Add("Auto-Erkennung");
        if (flags.HasFlag(RepositoryDiscoverySource.AppInstallation))
            labels.Add("App-Installation");
        if (flags.HasFlag(RepositoryDiscoverySource.Webhook))
            labels.Add("Webhook");
        if (flags.HasFlag(RepositoryDiscoverySource.ScmEvent))
            labels.Add("SCM-Ereignis");
        if (flags.HasFlag(RepositoryDiscoverySource.AppSnapshot))
            labels.Add("App-Snapshot");
        return labels;
    }

    private static void RenderGitHubRepository(StringBuilder sb, GitHubRepositoryStatus repo, DateTimeOffset now)
    {
        var sourceTag = repo.FetchedUtc is { } f
            ? "<span class=\"src gh\">GitHub · " + FmtTime(f, now) + " UTC</span>"
            : "<span class=\"src gh\">GitHub</span>";

        sb.Append("<section><h2>GitHub ");
        if (IsSafeHttpUrl(repo.Url))
            sb.Append("<a href=\"").Append(E(repo.Url)).Append("\">").Append(E(repo.DisplayName)).Append("</a>");
        else
            sb.Append(E(repo.DisplayName));
        sb.Append(" ").Append(sourceTag);
        if (repo.OpenIssuesCount is { } issues)
            sb.Append(" <span class=\"count\">· ").Append(issues).Append(" offene Issues</span>");
        if (repo.RepositoryId is { } repositoryId && repositoryId > 0)
        {
            sb.Append(" <a class=\"stat-link\" href=\"").Append(PageShell.BasePath)
                .Append("/repositories/").Append(repositoryId).Append("/statistics\">Issue-Statistik</a>");
        }
        else
        {
            sb.Append(" <span class=\"stat-link-unresolved\" title=\"Die numerische Repository-Id ist noch nicht aufgelöst.\">Issue-Statistik noch nicht verfügbar</span>")
                .Append(" <span class=\"stat-link-reason\">(numerische Repository-ID wird noch aufgelöst)</span>");
        }

        sb.Append("</h2>");

        if (repo.Error is { } error)
        {
            sb.Append("<div class=\"err-card\"><h3>GitHub-Daten konnten nicht abgerufen werden</h3><p>")
                .Append(E(error));
            if (repo.ErrorUtc is { } errUtc)
                sb.Append(" (").Append(FmtTime(errUtc, now)).Append(" UTC)");
            sb.Append("</p><a class=\"reload\" href=\"\">Erneut prüfen</a></div>");
        }

        sb.Append("<div class=\"gh-grid\"><div class=\"gh-card\"><h3>Letzte Releases (")
            .Append(repo.Releases.Count).Append(")</h3>");
        if (repo.Releases.Count == 0)
        {
            sb.Append("<div class=\"empty\">Keine Releases.</div>");
        }
        else
        {
            foreach (var release in repo.Releases)
            {
                sb.Append("<div class=\"gh-row\"><div><span class=\"rel-tag\">");
                AppendLinked(sb, release.TagName, release.Url);
                sb.Append("</span> <span class=\"rel-name\">").Append(E(release.Name)).Append("</span></div>")
                    .Append("<span class=\"gh-date\">")
                    .Append(release.PublishedUtc is { } p ? p.ToString("dd.MM.yyyy") : string.Empty)
                    .Append("</span></div>");
            }
        }

        sb.Append("</div><div class=\"gh-card\"><h3>Offene Pull Requests (")
            .Append(repo.OpenPullRequests.Count).Append(")</h3>");
        if (repo.OpenPullRequests.Count == 0)
        {
            sb.Append("<div class=\"empty\">Keine offenen Pull Requests.</div>");
        }
        else
        {
            foreach (var pr in repo.OpenPullRequests)
            {
                sb.Append("<div class=\"gh-row\"><div>");
                AppendRefChip(sb, $"#{pr.Number}", pr.Url);
                sb.Append(" ");
                AppendLinked(sb, pr.Title, pr.Url);
                sb.Append("</div></div>");
            }
        }

        sb.Append("</div></div></section>");
    }

    /// <summary>Rendert den geführten Leer-Zustand: Onboarding-Karte mit drei
    /// Schritten (Token erstellen → Token in der App hinterlegen → Verbindung
    /// prüfen). Den Link in die Token-Verwaltung sehen nur Administratoren —
    /// Überwacher erhalten einen Hinweis.</summary>
    private static void RenderOnboarding(StringBuilder sb, PageUserContext user)
    {
        sb.Append("<div class=\"onboard\"><h3>Keine App-Instanzen registriert</h3>");
        sb.Append("<p class=\"onboard-hint\">Es hat sich noch keine App-Instanz am Relay gemeldet. ")
            .Append("Sobald in den App-Einstellungen die Remote-Übersicht aktiviert ist ")
            .Append("(Einstellungen → Automatisierung → Remote-Übersicht), erscheinen die Instanzen hier.</p>");
        sb.Append("<div class=\"steps\">");
        sb.Append("<div class=\"step\"><span class=\"step-num\">1</span><div><div class=\"step-title\">Token erstellen</div>")
            .Append("<p>In der Administration unter „Tokens“ ein neues Relay-Token erzeugen — ")
            .Append("der Klartext wird nur einmalig angezeigt.</p></div></div>");
        sb.Append("<div class=\"step\"><span class=\"step-num\">2</span><div><div class=\"step-title\">Token hinterlegen</div>")
            .Append("<p>Den Token in der App unter Einstellungen → Automatisierung → Remote-Übersicht ")
            .Append("eintragen.</p></div></div>");
        sb.Append("<div class=\"step\"><span class=\"step-num\">3</span><div><div class=\"step-title\">Verbindung prüfen</div>")
            .Append("<p>Die App verbindet sich mit dem Relay und sendet Snapshots — die Instanz erscheint ")
            .Append("automatisch in dieser Übersicht.</p></div></div>");
        sb.Append("</div>");
        if (user.IsAdmin)
        {
            sb.Append("<p class=\"onboard-actions\"><a class=\"action\" href=\"")
                .Append(PageShell.BasePath).Append("/admin/tokens\">Token erstellen</a></p>");
        }
        else
        {
            sb.Append("<p class=\"onboard-hint\">Die Token-Verwaltung steht nur ")
                .Append("Administratoren zur Verfügung.</p>");
        }

        sb.Append("</div>");
    }

    private static string SubStatusText(StatusSnapshotWorkItem item, DateTimeOffset now)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(item.RunStatus))
            parts.Add(item.RunStatus);
        if (item.PausedUntilUtc is { } until && until > now)
            parts.Add("pausiert bis " + FmtTime(until, now) + " UTC");
        return parts.Count == 0 ? "–" : string.Join(" · ", parts);
    }

    private static string KindPurposeText(StatusSnapshotWorkItem item)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(item.Kind))
            parts.Add(item.Kind);
        if (!string.IsNullOrEmpty(item.Purpose))
            parts.Add(item.Purpose);
        return parts.Count == 0 ? "–" : string.Join(" / ", parts);
    }

    private static string RunPill(StatusSnapshotWorkItem item, DateTimeOffset now)
    {
        if (item.PausedUntilUtc is { } until && until > now)
            return "<span class=\"pill pause\">pausiert</span>";
        if (item.RunStatus == "WaitingForInput")
            return "<span class=\"pill wait\">Wartet auf Eingabe</span>";
        if (item.HasActiveRun || item.RunStatus == "Running")
            return "<span class=\"pill run\">läuft</span>";
        return "<span class=\"pill wait\">" + E(item.RunStatus ?? item.Status) + "</span>";
    }

    private static string ScmStatusPill(string status) => status switch
    {
        "Verarbeitet" or "Aufgenommen" => "<span class=\"pill done\">" + E(status) + "</span>",
        "Abgelehnt" or "Fehlgeschlagen" => "<span class=\"pill err\">" + E(status) + "</span>",
        "Wartend" or "Verzögert" => "<span class=\"pill wait\">" + E(status) + "</span>",
        _ => "<span class=\"pill pause\">" + E(status) + "</span>",
    };

    /// <summary>Gibt <paramref name="text"/> als Referenz-Chip aus — verlinkt bei
    /// erlaubter absoluter http(s)-URL, sonst als reinen Text (Scheme-Whitelist
    /// gegen aktive Protokolle wie <c>javascript:</c>/<c>data:</c> aus Fremd-Snapshots).</summary>
    private static void AppendRefChip(StringBuilder sb, string text, string? url, string? title = null)
    {
        var titleAttr = title is { Length: > 0 }
            ? " title=\"" + E(title) + "\""
            : string.Empty;
        if (IsSafeHttpUrl(url))
            sb.Append("<a class=\"chip ref\" href=\"").Append(E(url)).Append('"').Append(titleAttr)
                .Append('>').Append(E(text)).Append("</a> ");
        else
            sb.Append("<span class=\"chip ref\"").Append(titleAttr).Append('>')
                .Append(E(text)).Append("</span> ");
    }

    /// <summary>Gibt <paramref name="text"/> als Link aus, sofern <paramref name="url"/> eine
    /// erlaubte absolute http(s)-URL ist; sonst als reinen Text (Scheme-Whitelist gegen
    /// aktive Protokolle wie <c>javascript:</c>/<c>data:</c> aus Fremd-Snapshots).</summary>
    private static void AppendLinked(StringBuilder sb, string text, string? url)
    {
        if (IsSafeHttpUrl(url))
            sb.Append("<a href=\"").Append(E(url)).Append("\">").Append(E(text)).Append(" ↗</a>");
        else
            sb.Append(E(text));
    }

    private static bool IsSafeHttpUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string ShortId(string instanceId)
        => instanceId.Length <= 8 ? instanceId : instanceId[..8] + "…";

    /// <summary>Relative Zeit-Anzeige für Feed-, Kontakt- und Heartbeat-Zeiten
    /// („vor 8 Sek." / „vor 47 Min." / „vor 2 Std."); ab ~2 Tagen fällt die Anzeige
    /// auf die absolute Form von <see cref="FmtTime"/> zurück.</summary>
    private static string FmtAgo(DateTimeOffset? value, DateTimeOffset now)
    {
        if (value is not { } v)
            return "–";

        var diff = now - v;
        if (diff < TimeSpan.Zero)
            diff = TimeSpan.Zero;
        if (diff.TotalSeconds < 90)
            return $"vor {Math.Max(1, (int)diff.TotalSeconds)} Sek.";
        if (diff.TotalMinutes < 90)
            return $"vor {Math.Max(1, (int)diff.TotalMinutes)} Min.";
        if (diff.TotalHours < 48)
            return $"vor {Math.Max(1, (int)diff.TotalHours)} Std.";
        return FmtTime(v, now);
    }

    /// <summary>Uhrzeit-Anzeige; bei abweichendem Kalendertag oder &gt;24 h Abstand wird
    /// zusätzlich das Datum ausgegeben (UTC bleibt an der Aufrufstelle gekennzeichnet).</summary>
    private static string FmtTime(DateTimeOffset? value, DateTimeOffset now)
        => value is { } v
            ? (v.Date != now.Date || Math.Abs((now - v).TotalHours) >= 24
                ? v.ToString("dd.MM. HH:mm:ss")
                : v.ToString("HH:mm:ss"))
            : "–";

    private static string E(string? value)
        => WebUtility.HtmlEncode(value ?? string.Empty);

    private const string Css = """
* { box-sizing: border-box; margin: 0; }
body { font-family: "Segoe UI", system-ui, sans-serif; background: var(--bg); color: var(--fg); }
.page { max-width: 1120px; margin: 0 auto; padding: 4px 20px 60px; }
a { color: var(--accent); text-decoration: none; }
.badge { display: inline-flex; align-items: center; gap: 7px; padding: 4px 12px;
  border-radius: 999px; font-size: 13px; font-weight: 600; }
.badge .dot { width: 9px; height: 9px; border-radius: 50%; }
.badge.online { background: var(--badge-online-bg); color: var(--badge-online-fg); } .badge.online .dot { background: var(--badge-online-dot); }
.badge.offline { background: var(--badge-offline-bg); color: var(--badge-offline-fg); } .badge.offline .dot { background: var(--badge-offline-dot); }
.badge.stale { background: var(--badge-stale-bg); color: var(--badge-stale-fg); } .badge.stale .dot { background: var(--badge-stale-dot); }
.meta-line { margin: 10px 4px 22px; font-size: 12.5px; color: var(--muted); }
.page-sub { margin: 6px 0 10px; font-size: 13px; color: var(--muted); }
section { background: var(--surface); border: 1px solid var(--border); border-radius: 10px;
  padding: 16px 20px; margin-bottom: 16px; }
section.inst-section { background: transparent; border: 0; padding: 0; }
section h2 { font-size: 15px; font-weight: 600; margin-bottom: 10px;
  display: flex; align-items: baseline; gap: 10px; flex-wrap: wrap; }
section.inst-section h2 { font-size: 17px; margin-bottom: 12px; }
.count-chip { font-size: 11px; font-weight: 600; color: var(--muted);
  background: var(--surface-high); border-radius: 999px; padding: 2px 9px; }
.src { font-size: 11px; font-weight: 500; color: var(--src-fg); border-radius: 4px; padding: 1px 7px; }
.src.gh { background: var(--src-gh); }
.count { color: var(--muted); font-weight: 500; }
.stat-link { display: inline-block; padding: 6px 7px; margin: -6px -4px; min-height: 24px; text-decoration: underline; text-underline-offset: 2px; }
.stat-link-unresolved { color: var(--muted); font-weight: 500; }
.stat-link-reason { color: var(--muted-faint); font-size: 11.5px; font-weight: 400; }
.chip { display: inline-block; font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 5px; }
.chip.ref { background: var(--chip-ref-bg); color: var(--chip-ref-fg); }
a.chip.ref:hover { text-decoration: underline; }
.chip.type { background: var(--chip-type-bg); color: var(--chip-type-fg); }
.chip.ver { background: var(--accent); color: var(--button-fg); }
.inst-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 14px; }
.inst-card { background: var(--surface); border: 1px solid var(--border); border-radius: 10px;
  padding: 14px 16px; display: flex; flex-direction: column; gap: 10px; }
.card-warn { background: var(--err-bg); border: 1px solid var(--err-border); color: var(--err-fg);
  font-size: 12.5px; border-radius: 8px; padding: 7px 12px; }
.inst-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
.inst-name { font-size: 15px; font-weight: 600; }
.inst-id { font-size: 11.5px; color: var(--muted-faint); font-family: Consolas, monospace; }
.inst-chips { display: flex; gap: 6px; flex-wrap: wrap; justify-content: flex-end; align-items: center; }
.kv-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 8px;
  background: var(--surface-low); border-radius: 8px; padding: 10px 12px; }
.kv { display: flex; flex-direction: column; gap: 2px; }
.kv-label { font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: .03em; }
.kv-value { font-size: 13.5px; font-weight: 500; }
.kv-value.err { color: var(--err-fg); }
table { width: 100%; border-collapse: collapse; font-size: 13.5px; }
/* anywhere statt break-word: nur anywhere fließt in die min-content-Breite der
   Tabelle ein — sonst wird die Seite auf Mobilgeräten breiter als der Viewport. */
td, th { text-align: left; padding: 7px 8px; overflow-wrap: anywhere; }
th { font-size: 11px; font-weight: 600; text-transform: uppercase; letter-spacing: .04em;
  color: var(--muted-faint); border-bottom: 1px solid var(--border); }
td { border-top: 1px solid var(--border-row); }
tbody tr:first-child td { border-top: 0; }
td.right, th.right { text-align: right; }
td.hb { white-space: nowrap; }
td.hb.err { color: var(--err-fg); font-weight: 600; }
td.muted { color: var(--muted); font-size: 12.5px; }
tr.dim td { color: var(--muted-faint); }
.task-title { font-weight: 600; }
.pill { display: inline-block; font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 999px; overflow-wrap: normal; }
.pill.run { background: var(--pill-run-bg); color: var(--pill-run-fg); }
.pill.wait { background: var(--warn-bg); color: var(--warn-fg); }
.pill.done { background: var(--ok-bg); color: var(--ok-fg); }
.pill.err { background: var(--err-bg); color: var(--err-fg); }
.pill.pause { background: var(--pause-bg); color: var(--pause-fg); }
.table-foot { display: flex; align-items: center; justify-content: space-between; gap: 10px;
  flex-wrap: wrap; margin-top: 10px; font-size: 12px; color: var(--muted); }
/* Links brechen nur an Wortgrenzen — „IssueComm ent“-Zeilenumbrüche vermeiden. */
td a { overflow-wrap: normal; }
.inst { font-size: 12px; color: var(--muted); font-weight: 500; min-width: 0; overflow-wrap: anywhere;
  background: var(--surface-low); border: 1px solid var(--border); border-radius: 5px; padding: 2px 8px; }
.feed { display: flex; flex-direction: column; }
.feed-row { display: flex; align-items: center; justify-content: space-between; gap: 10px;
  flex-wrap: wrap; padding: 9px 0; border-top: 1px solid var(--border-row); }
.feed-row:first-child { border-top: 0; padding-top: 4px; }
.feed-main { display: flex; align-items: center; gap: 8px; min-width: 0; flex-wrap: wrap; }
.feed-text { font-size: 13px; overflow-wrap: anywhere; }
.feed-meta { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: 12px; color: var(--muted); }
.feed-time { min-width: 80px; text-align: right; }
.gh-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 14px; margin-top: 4px; }
.gh-card { background: var(--surface-low); border: 1px solid var(--border-row); border-radius: 10px; padding: 12px 16px; }
.gh-card h3 { font-size: 13px; font-weight: 600; margin-bottom: 8px; }
.gh-row { display: flex; align-items: center; justify-content: space-between; gap: 10px;
  padding: 7px 0; border-top: 1px solid var(--border-row); }
.gh-row:first-of-type { border-top: 0; }
.rel-tag { font-family: Consolas, monospace; font-weight: 600; }
.rel-name { font-size: 13px; }
.gh-date { font-size: 12px; color: var(--muted); white-space: nowrap; }
.err-card { background: var(--err-bg); border: 1px solid var(--err-border); border-radius: 10px;
  padding: 16px; margin-bottom: 12px; }
.err-card h3 { color: var(--err-fg); font-size: 14px; margin-bottom: 6px; }
.err-card p { font-size: 12.5px; color: var(--err-fg); margin-bottom: 10px; }
.err-card a.reload { font-size: 12.5px; font-weight: 600; color: var(--accent); }
.onboard { background: var(--surface); border: 1px solid var(--border); border-radius: 10px;
  padding: 26px 20px; text-align: center; }
.onboard h3 { font-size: 16px; font-weight: 600; margin-bottom: 8px; }
.onboard-hint { max-width: 560px; margin: 0 auto 18px; font-size: 13px; color: var(--muted); }
.steps { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 14px;
  background: var(--surface-low); border-radius: 10px; padding: 16px; margin-bottom: 18px; text-align: left; }
.step { display: flex; gap: 10px; }
.step-num { width: 22px; height: 22px; flex: 0 0 22px; border-radius: 50%;
  background: var(--accent-soft-bg); color: var(--accent-soft-fg); font-size: 11.5px; font-weight: 700;
  display: inline-flex; align-items: center; justify-content: center; }
.step-title { font-size: 13px; font-weight: 600; margin-bottom: 3px; }
.step p { font-size: 12px; color: var(--muted); }
.onboard-actions { margin: 0; }
.onboard-actions a.action { display: inline-block; background: var(--accent); color: var(--button-fg);
  font-size: 13px; font-weight: 600; padding: 8px 16px; border-radius: 6px; }
.onboard-actions a.action:hover { background: var(--accent-hover); }
.empty { color: var(--muted); font-size: 13px; padding: 10px 4px; }
@media (max-width: 600px) {
  .page { padding: 4px 8px 40px; }
  section { padding: 12px 10px; }
  td, th { padding: 6px 4px; }
  .feed-time { min-width: 0; }
  .kv-grid { grid-template-columns: 1fr; }
}
""";
    /// <summary>Eindeutige Zuordnung bekannter Katalog-Repositories für kontextuelle
    /// Statistik-Links: exakter <c>owner/repo</c>-Vollname (case-insensitiv) sowie
    /// URL-Präfix der kanonischen Repository-URL. Mehrdeutige oder fehlende Treffer
    /// erzeugen bewusst keinen Link — nie raten.</summary>
    private sealed class RepositoryCatalogLookup
    {
        private readonly Dictionary<string, GitHubRepositoryCatalogEntry> _byFullName = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string UrlPrefix, GitHubRepositoryCatalogEntry Entry)> _byUrl = [];

        public RepositoryCatalogLookup(IReadOnlyList<GitHubRepositoryCatalogEntry>? entries)
        {
            if (entries is null)
                return;

            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.FullNameNormalized))
                    _byFullName[entry.FullNameNormalized] = entry;
                if (!string.IsNullOrWhiteSpace(entry.FullName))
                    _byFullName[entry.FullName] = entry;
                if (entry.HtmlUrl is { } url && url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                    _byUrl.Add((url.TrimEnd('/') + "/", entry));
            }

            // Längste Präfixe zuerst, damit verschachtelte Pfade eindeutig dem
            // spezifischsten Repository zugeordnet werden.
            _byUrl.Sort((a, b) => b.UrlPrefix.Length.CompareTo(a.UrlPrefix.Length));
        }

        public GitHubRepositoryCatalogEntry? TryFindByFullName(string repositoryName)
        {
            return _byFullName.GetValueOrDefault(repositoryName.Trim());
        }

        public GitHubRepositoryCatalogEntry? TryFindByUrlPrefix(string url)
        {
            foreach (var (prefix, entry) in _byUrl)
            {
                if (url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            return null;
        }
    }

}
