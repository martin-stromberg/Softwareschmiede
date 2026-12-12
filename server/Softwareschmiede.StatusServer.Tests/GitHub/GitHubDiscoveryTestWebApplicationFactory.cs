using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary><see cref="StatusWebApplicationFactory"/>-Erweiterung für hermetische
/// Endpunkt-Tests der GitHub-Repository-Erkennung: Der typed <see cref="Softwareschmiede.StatusServer.GitHub.GitHubStatusService"/>-HttpClient
/// wird gegen einen kontrollierten Fake-<see cref="HttpMessageHandler"/> betrieben, die
/// <c>GitHub:*</c>-Konfiguration ist je Test einstellbar und die Zeitquelle ist eine
/// steuerbare <see cref="MutableTimeProvider"/> (TTL-Ablauf ohne echtes Warten).</summary>
public sealed class GitHubDiscoveryTestWebApplicationFactory : StatusWebApplicationFactory
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    private readonly IReadOnlyDictionary<string, string?> _settings;

    /// <summary>Erstellt die Fabrik.</summary>
    /// <param name="responder">Antwortlogik des Fake-GitHub-Handlers.</param>
    /// <param name="settings">Zusätzliche Konfigurationsschlüssel (z. B. <c>GitHub:AutoDiscover</c>).</param>
    /// <param name="useMutableTimeProvider">Ob die Server-Zeitquelle durch die steuerbare
    /// <see cref="Time"/> ersetzt wird (für TTL-Ablauf ohne echtes Warten).</param>
    public GitHubDiscoveryTestWebApplicationFactory(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool useMutableTimeProvider = false)
    {
        _responder = responder;
        _settings = settings ?? new Dictionary<string, string?>();
        UseMutableTimeProvider = useMutableTimeProvider;
    }

    /// <summary>Ob die steuerbare Zeitquelle registriert wird.</summary>
    public bool UseMutableTimeProvider { get; }

    /// <summary>Aufgezeichneter HTTP-Aufruf des Fake-GitHub-Handlers.</summary>
    public sealed record RecordedRequest(string Uri, IReadOnlyList<string> IfNoneMatch);

    /// <summary>Alle bislang aufgezeichneten GitHub-HTTP-Aufrufe.</summary>
    public List<RecordedRequest> RecordedRequests { get; } = [];

    /// <summary>Die steuerbare Zeitquelle des Servers (TTL-Ablauf per <c>Advance</c>).
    /// Startet bewusst auf der echten aktuellen UTC-Zeit: Authentifizierungs-Cookies und
    /// andere zeitabhängige Mechanismen mischen DI-Zeit teilweise mit der realen Uhr —
    /// ein Start in der Vergangenheit ließe ausgestellte Cookies sofort abgelaufen erscheinen.</summary>
    public MutableTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        foreach (var (key, value) in _settings)
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            if (UseMutableTimeProvider)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Time);
            }

            services.AddHttpClient("github-status")
                .ConfigurePrimaryHttpMessageHandler(_ => new RecordingHandler(_responder, RecordedRequests));
        });
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        List<RecordedRequest> recordedRequests) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (recordedRequests)
            {
                recordedRequests.Add(new RecordedRequest(
                    request.RequestUri!.AbsoluteUri,
                    request.Headers.IfNoneMatch.Select(e => e.Tag).ToList()));
            }

            return Task.FromResult(responder(request));
        }
    }
}
