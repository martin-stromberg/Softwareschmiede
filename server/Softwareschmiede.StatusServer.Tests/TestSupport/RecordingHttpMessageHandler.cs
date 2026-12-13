namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Aufzeichnender HTTP-Handler für hermetische GitHub-Tests.</summary>
internal sealed class RecordingHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    /// <summary>Erstellt den Handler.</summary>
    /// <param name="responder">Die Antwortfunktion.</param>
    public RecordingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        _responder = responder;
    }

    /// <summary>Die aufgezeichneten Anfragen mit URI und Authorization-Header.</summary>
    public List<(string Uri, string? Authorization)> Requests { get; } = [];

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
        return Task.FromResult(_responder(request));
    }
}

/// <summary>HttpClient-Factory, die unabhängig vom logischen Namen denselben Testclient liefert.</summary>
internal sealed class SingleHttpClientFactory : IHttpClientFactory
{
    private readonly HttpClient _client;

    /// <summary>Erstellt die Factory.</summary>
    /// <param name="handler">Der aufzeichnende Handler.</param>
    /// <param name="baseAddress">Die Basisadresse des Testclients.</param>
    public SingleHttpClientFactory(HttpMessageHandler handler, Uri baseAddress)
    {
        _client = new HttpClient(handler) { BaseAddress = baseAddress };
    }

    /// <inheritdoc/>
    public HttpClient CreateClient(string name) => _client;
}
