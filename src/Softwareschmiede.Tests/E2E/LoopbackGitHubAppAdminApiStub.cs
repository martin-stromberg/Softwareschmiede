using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Minimaler Loopback-HTTP-Stub der GitHub-App-Admin-API für FlaUI-E2E-Tests.
/// Er beantwortet nur die benötigten GET-Endpunkte und schließt jede Verbindung sofort;
/// der produktive App-Prozess greift dabei wie im realen Betrieb über HTTP zu.</summary>
internal sealed class LoopbackGitHubAppAdminApiStub : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;
    private volatile bool _migrated;

    /// <summary>Erstellt und startet den Stub auf einem freien Loopback-Port.</summary>
    public LoopbackGitHubAppAdminApiStub()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        BaseUrl = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>Basis-URL für die Remote-Status-Einstellung der gestarteten App.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gibt an, ob die Stub-Diagnose eine vollständig migrierte App meldet.</summary>
    public bool Migrated
    {
        get => _migrated;
        set => _migrated = value;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        try
        {
            _acceptLoop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Der Accept-Loop endet beim Schließen des Listeners regelmäßig mit einer Abbruchfehlermeldung.
        }
        _stop.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => HandleClientAsync(client), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            await using var stream = client.GetStream();
            var headerBytes = new List<byte>(2048);
            var buffer = new byte[1024];
            while (!ContainsHeaderEnd(headerBytes) && headerBytes.Count < 16_384)
            {
                var read = await stream.ReadAsync(buffer, _stop.Token);
                if (read == 0)
                    return;
                for (var i = 0; i < read; i++)
                    headerBytes.Add(buffer[i]);
            }

            var requestLine = Encoding.ASCII.GetString(headerBytes.ToArray()).Split('\n')[0].TrimEnd('\r');
            var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != "GET")
            {
                await WriteResponseAsync(stream, HttpStatusCode.MethodNotAllowed, "{}");
                return;
            }

            var path = parts[1].Split('?', 2)[0];
            var (status, body) = path switch
            {
                "/api/admin/github-apps/status" => (HttpStatusCode.OK, StatusJson()),
                "/api/admin/github-apps/migration" => (HttpStatusCode.OK, MigrationJson()),
                // Die Aktivierung der smarten Orchestrierung prüft zusätzlich dieselbe
                // seitenefektfreie Pending-Schnittstelle wie der produktive Pull. Ohne diesen
                // Endpunkt scheitert der echte HTTP-Gate-Pfad bereits am Stub statt am Verhalten.
                "/api/scm/work-orders/v1/pending" => (HttpStatusCode.OK, "{\"protocolVersion\":1,\"orders\":[]}"),
                _ => (HttpStatusCode.NotFound, "{}"),
            };
            await WriteResponseAsync(stream, status, body);
        }
    }

    private string StatusJson()
        => """
           {"totalCount":1,"completeCount":1,"incompleteCount":0,"isComplete":true,"connections":[{"id":"11111111-1111-1111-1111-111111111111","name":"E2E-GitHub-App","appId":42,"createdUtc":"2026-12-05T10:15:30+00:00","updatedUtc":"2026-12-05T10:15:30+00:00","hasPrivateKey":true,"hasWebhookSecret":true,"isComplete":true}]}
           """;

    private string MigrationJson()
    {
        var canDeliver = _migrated ? "true" : "false";
        var requiresMigration = _migrated ? "false" : "true";
        var missing = _migrated
            ? "[]"
            : "[\"Repository-Berechtigung Actions (read)\",\"Webhook-Abonnement Workflow runs\"]";
        return $$"""
               {"connections":[{"connectionId":"11111111-1111-1111-1111-111111111111","name":"E2E-GitHub-App","appId":42,"isConfigured":true,"slug":"e2e-github-app","metadataError":null,"requiresMigration":{{requiresMigration}},"eventTypes":[{"eventType":"workflow_run","canDeliver":{{canDeliver}},"hasRequiredPermission":{{canDeliver}},"isWebhookSubscribed":{{canDeliver}},"observed":{{canDeliver}},"missingRequirements":{{missing}}}]}],"manualSteps":["Die GitHub-App-Registrierung öffnen.","Fehlende Berechtigungen und Webhook-Ereignisse ergänzen.","Speichern und Installationsfreigaben bestätigen."]}
               """;
    }

    private static bool ContainsHeaderEnd(List<byte> bytes)
    {
        for (var i = 3; i < bytes.Count; i++)
            if (bytes[i - 3] == (byte)'\r' && bytes[i - 2] == (byte)'\n'
                && bytes[i - 1] == (byte)'\r' && bytes[i] == (byte)'\n')
                return true;
        return false;
    }

    private static async Task WriteResponseAsync(NetworkStream stream, HttpStatusCode statusCode, string body)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(int)statusCode} {statusCode}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header);
        await stream.WriteAsync(payload);
    }
}
