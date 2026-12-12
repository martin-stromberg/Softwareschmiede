using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Ein einzelnes Issue des hermetischen Fake-GitHub-Endpunkts.</summary>
/// <param name="Number">Die Issue-Nummer.</param>
/// <param name="State">Der GitHub-Zustand (<c>open</c>/<c>closed</c>).</param>
/// <param name="CreatedUtc">Der Erstellungszeitpunkt.</param>
/// <param name="UpdatedUtc">Der Aktualisierungszeitpunkt.</param>
/// <param name="ClosedUtc">Der Abschlusszeitpunkt, sofern geschlossen.</param>
/// <param name="IsPullRequest">Gibt an, ob der Rohdatensatz ein Pull Request ist.</param>
public sealed record RepositoryStatisticsFakeIssue(
    long Number,
    string State,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ClosedUtc,
    bool IsPullRequest = false);

/// <summary>Aufgezeichneter Fake-GitHub-Request ohne geheime Headerwerte.</summary>
/// <param name="Path">Der Pfad des Request-Uri.</param>
/// <param name="Query">Die rohe Query inklusive führendem Fragezeichen.</param>
/// <param name="HasAuthorizationHeader">Gibt an, ob ein Authorization-Header gesendet wurde.</param>
public sealed record RecordedRepositoryStatisticsGitHubRequest(
    string Path,
    string Query,
    bool HasAuthorizationHeader)
{
    /// <summary>Pfad und Query als zusammengesetzte, tokenfreie Request-Adresse.</summary>
    public string PathAndQuery => Path + Query;
}

/// <summary>WebApplicationFactory für hermetische Endpunkt-/Flow-Tests der Repository-Statistik.
/// Ersetzt <c>github-statistics</c> und den Status-GitHub-Client durch aufzeichnende Fake-Handler,
/// nutzt die isolierte SQLite-Datei der Basisfactory und verkürzt das Worker-Polling auf eine Sekunde.
/// Es werden keine echten GitHub-Zugriffe ausgeführt; Authorization-Werte werden nicht aufgezeichnet.</summary>
public sealed class RepositoryStatisticsTestWebApplicationFactory : StatusWebApplicationFactory
{
    /// <summary>Die numerische Standard-Repository-Id der Fake-API.</summary>
    public const long RepositoryId = 123456789;

    /// <summary>Der vollständige Standardname der Fake-API.</summary>
    public const string FullName = "octo/demo";

    private readonly object _sync = new();
    private readonly List<RecordedRepositoryStatisticsGitHubRequest> _requests = [];
    private readonly IReadOnlyDictionary<string, string?> _settings;
    private readonly bool _syncWorkerEnabled;
    private List<RepositoryStatisticsFakeIssue> _issues;
    private bool _rateLimitEnabled;
    private int _rateLimitRetryAfterSeconds = 2;
    private int _issueApiDelayMilliseconds;

    /// <summary>Erstellt die Factory.</summary>
    /// <param name="settings">Zusätzliche Konfigurationsschlüssel der Testinstanz.</param>
    /// <param name="syncWorkerEnabled">Gibt an, ob der Statistik-Hintergrundworker aktiv ist.</param>
    /// <param name="configureConfiguredRepository">Gibt an, ob <c>octo/demo</c> als konfiguriertes Repository gesetzt wird.</param>
    public RepositoryStatisticsTestWebApplicationFactory(
        IReadOnlyDictionary<string, string?>? settings = null,
        bool syncWorkerEnabled = true,
        bool configureConfiguredRepository = true)
    {
        _settings = settings ?? new Dictionary<string, string?>();
        _syncWorkerEnabled = syncWorkerEnabled;
        ConfigureConfiguredRepository = configureConfiguredRepository;
        _issues = CreateDefaultIssues();
    }

    /// <summary>Gibt an, ob die Fake-Konfiguration <c>octo/demo</c> als konfiguriertes Repository enthält.</summary>
    public bool ConfigureConfiguredRepository { get; }

    /// <summary>Liefert eine Kopie aller bislang aufgezeichneten GitHub-Requests.</summary>
    /// <returns>Die tokenfreie Requestaufzeichnung.</returns>
    public IReadOnlyList<RecordedRepositoryStatisticsGitHubRequest> GetRecordedGitHubRequests()
    {
        lock (_sync)
        {
            return _requests.ToArray();
        }
    }

    /// <summary>Leert die Requestaufzeichnung für eine neue fachliche Phase.</summary>
    public void ClearRecordedGitHubRequests()
    {
        lock (_sync)
        {
            _requests.Clear();
        }
    }

    /// <summary>Ersetzt den statistischen Issue-Bestand der Fake-API.</summary>
    /// <param name="issues">Der neue Rohbestand inklusive etwaiger Pull-Request-Markierungen.</param>
    public void ReplaceIssues(IEnumerable<RepositoryStatisticsFakeIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        lock (_sync)
        {
            _issues = issues.ToList();
        }
    }

    /// <summary>Aktiviert oder deaktiviert den primären Rate-Limit-Fehler für statistische Issues-Abfragen.</summary>
    /// <param name="enabled">Gibt an, ob statistische Issues-Abfragen mit Rate-Limit antworten.</param>
    /// <param name="retryAfterSeconds">Das Retry-After-Intervall in Sekunden.</param>
    public void SetRateLimit(bool enabled, int retryAfterSeconds = 2)
    {
        lock (_sync)
        {
            _rateLimitEnabled = enabled;
            _rateLimitRetryAfterSeconds = retryAfterSeconds;
        }
    }

    /// <summary>Setzt eine künstliche Verzögerung der statistischen Issues-Endpunkte,
    /// um echte Request-Überlappung in Nebenläufigkeitstests deterministisch zu machen.</summary>
    /// <param name="delayMilliseconds">Die Verzögerung je Issues-API-Aufruf in Millisekunden.</param>
    public void SetIssueApiDelay(int delayMilliseconds)
    {
        lock (_sync)
        {
            _issueApiDelayMilliseconds = Math.Max(0, delayMilliseconds);
        }
    }

    /// <summary>Erstellt ein Standard-Issue der Fake-API.</summary>
    /// <param name="number">Die Issue-Nummer.</param>
    /// <param name="state">Der Zustand.</param>
    /// <param name="createdUtc">Der Erstellungszeitpunkt.</param>
    /// <param name="closedUtc">Der Abschlusszeitpunkt, sofern vorhanden.</param>
    /// <param name="isPullRequest">Gibt an, ob der Eintrag ein Pull Request ist.</param>
    /// <returns>Der Fake-Rohdatensatz.</returns>
    public static RepositoryStatisticsFakeIssue Issue(
        long number,
        string state,
        DateTimeOffset createdUtc,
        DateTimeOffset? closedUtc = null,
        bool isPullRequest = false)
    {
        var updated = closedUtc ?? createdUtc.AddHours(2);
        return new RepositoryStatisticsFakeIssue(number, state, createdUtc, updated, closedUtc, isPullRequest);
    }

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.UseSetting("RepositoryStatistics:SyncWorkerEnabled", _syncWorkerEnabled ? "true" : "false");
        builder.UseSetting("RepositoryStatistics:WorkerPollSeconds", "1");
        builder.UseSetting("RepositoryStatistics:PageSize", "2");
        builder.UseSetting("RepositoryStatistics:MaxActivationSeconds", "20");
        builder.UseSetting("RepositoryStatistics:RetryBaseSeconds", "1");
        builder.UseSetting("RepositoryStatistics:RetryMaxSeconds", "4");
        builder.UseSetting("GitHub:AutoDiscover", "false");
        if (ConfigureConfiguredRepository)
        {
            builder.UseSetting("GitHub:Repositories:0", FullName);
        }

        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient(GitHubRepositoryStatisticsApiClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(_ => new FakeGitHubHandler(this));
            services.AddHttpClient("github-status")
                .ConfigurePrimaryHttpMessageHandler(_ => new FakeGitHubHandler(this));
        });
    }

    private static List<RepositoryStatisticsFakeIssue> CreateDefaultIssues()
    {
        var now = DateTimeOffset.UtcNow;
        return
        [
            Issue(1, "closed", now.AddDays(-70), now.AddDays(-60)),
            Issue(2, "open", now.AddDays(-20)),
            Issue(3, "closed", now.AddDays(-15), now.AddDays(-10)),
            Issue(4, "open", now.AddDays(-5)),
            Issue(5, "open", now.AddDays(-4), isPullRequest: true),
        ];
    }

    private HttpResponseMessage HandleRequest(HttpRequestMessage request)
    {
        RepositoryStatisticsFakeIssue[] issues;
        bool rateLimitEnabled;
        int retryAfterSeconds;
        int issueApiDelayMilliseconds;
        lock (_sync)
        {
            issues = _issues.ToArray();
            rateLimitEnabled = _rateLimitEnabled;
            retryAfterSeconds = _rateLimitRetryAfterSeconds;
            issueApiDelayMilliseconds = _issueApiDelayMilliseconds;
            _requests.Add(new RecordedRepositoryStatisticsGitHubRequest(
                request.RequestUri!.AbsolutePath,
                request.RequestUri.Query,
                request.Headers.Authorization is not null));
        }

        var path = request.RequestUri!.AbsolutePath;
        var query = ParseQuery(request.RequestUri.Query);
        if (path is "/" or "")
        {
            return Json(new { ok = true });
        }

        if (path == "/repos/" + FullName || path == "/repositories/" + RepositoryId)
        {
            return Json(new
            {
                id = RepositoryId,
                name = "demo",
                full_name = FullName,
                owner = new { login = "octo" },
                html_url = "https://github.com/" + FullName,
                created_at = DateTimeOffset.UtcNow.AddYears(-2).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                @private = false,
            });
        }

        if (path == "/repos/" + FullName + "/pulls" || path == "/repos/" + FullName + "/releases")
        {
            return Json(Array.Empty<object>());
        }

        if (path == "/repos/" + FullName + "/issues" || path == "/repositories/" + RepositoryId + "/issues")
        {
            if (issueApiDelayMilliseconds > 0 && query.TryGetValue("state", out var delayedState)
                && string.Equals(delayedState, "all", StringComparison.OrdinalIgnoreCase))
            {
                Thread.Sleep(issueApiDelayMilliseconds);
            }

            var state = query.TryGetValue("state", out var stateValue) ? stateValue : "open";
            if (rateLimitEnabled && string.Equals(state, "all", StringComparison.OrdinalIgnoreCase))
            {
                var response = Json(new { message = "API rate limit exceeded" }, HttpStatusCode.Forbidden);
                response.Headers.Add("X-RateLimit-Remaining", "0");
                response.Headers.Add("Retry-After", retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return response;
            }

            var page = query.TryGetValue("page", out var pageValue) && int.TryParse(pageValue, out var parsedPage) ? parsedPage : 1;
            var pageSize = query.TryGetValue("per_page", out var sizeValue) && int.TryParse(sizeValue, out var parsedSize) ? parsedSize : 30;
            IEnumerable<RepositoryStatisticsFakeIssue> filtered = issues;
            if (string.Equals(state, "open", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(i => i.State == "open" && !i.IsPullRequest);
            }
            else
            {
                if (query.TryGetValue("since", out var sinceText)
                    && DateTimeOffset.TryParse(sinceText, out var since))
                {
                    filtered = filtered.Where(i => i.UpdatedUtc >= since);
                }

                var sort = query.TryGetValue("sort", out var sortValue) ? sortValue : "created";
                filtered = string.Equals(sort, "updated", StringComparison.OrdinalIgnoreCase)
                    ? filtered.OrderBy(i => i.UpdatedUtc)
                    : filtered.OrderBy(i => i.CreatedUtc);
            }

            var rows = filtered.Skip((page - 1) * pageSize).Take(pageSize)
                .Select(ToJsonModel)
                .ToArray();
            return Json(rows);
        }

        var issuePrefix = "/repos/" + FullName + "/issues/";
        if (path.StartsWith(issuePrefix, StringComparison.Ordinal)
            && long.TryParse(path[issuePrefix.Length..], out var issueNumber))
        {
            var issue = issues.FirstOrDefault(i => i.Number == issueNumber);
            return issue is null
                ? Json(new { message = "Not Found" }, HttpStatusCode.NotFound)
                : Json(ToJsonModel(issue));
        }

        return Json(new { message = "Not Found" }, HttpStatusCode.NotFound);
    }

    private static object ToJsonModel(RepositoryStatisticsFakeIssue issue)
    {
        return new
        {
            id = 500000 + issue.Number,
            number = issue.Number,
            title = (issue.IsPullRequest ? "PR " : "Issue ") + issue.Number,
            state = issue.State,
            created_at = FormatUtc(issue.CreatedUtc),
            updated_at = FormatUtc(issue.UpdatedUtc),
            closed_at = issue.ClosedUtc is { } closed ? FormatUtc(closed) : null,
            html_url = "https://github.com/" + FullName + "/issues/" + issue.Number,
            pull_request = issue.IsPullRequest ? new { url = "https://api.github.test/pulls/" + issue.Number } : null,
        };
    }

    private static string FormatUtc(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pieces[0]);
            var value = pieces.Length == 2 ? Uri.UnescapeDataString(pieces[1].Replace('+', ' ')) : string.Empty;
            result[key] = value;
        }

        return result;
    }

    private static HttpResponseMessage Json(object model, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(model), Encoding.UTF8, "application/json"),
        };
        response.Headers.Date = DateTimeOffset.UtcNow;
        return response;
    }

    private sealed class FakeGitHubHandler(RepositoryStatisticsTestWebApplicationFactory owner) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(owner.HandleRequest(request));
    }
}
