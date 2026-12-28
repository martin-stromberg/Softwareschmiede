using System.Net.Http.Headers;
using System.Text.Json;
using Softwareschmiede.Orchestrator.Ingestion;

namespace Softwareschmiede.Orchestrator.Pull;

/// <summary>
/// Wiederholbarer Vollständigkeitsabgleich nach der Schritt-0c-Spezifikation: vergleicht
/// den produktiven V2-Strom (administrativer Export, serverseitig nach Consumer-Art
/// gefiltert) mit dem eigenen durable Speicher. Vollständigkeit wird damit nicht durch
/// Stichprobe behauptet, sondern zyklisch gegen die serverseitige Wahrheit bewiesen.
/// Erkenntnis aus der 0b-Abnahme: Reconciliation-Orders (deliveryId null) gehören zum
/// Live-Strom und sind hier INWEH — sie durchlaufen denselben Pull wie Webhook-Orders;
/// die Ursprungs-Dimension galt nur für rohe Replay-Vergleiche.
/// </summary>
public sealed class TruthReconciliationBackgroundService(
    ILogger<TruthReconciliationBackgroundService> logger,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    OperationsDiary diary,
    ComponentHealthRegistry components,
    IngestionStore store) : BackgroundService
{
    private static readonly TimeSpan ErstlaufVerzoegerung = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Kadenz = TimeSpan.FromHours(24);
    private const int PageSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("wahrheitsabgleich");
        try
        {
            await Task.Delay(ErstlaufVerzoegerung, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunReconciliationAsync(stoppingToken).ConfigureAwait(false);
                components.MarkHealthy("wahrheitsabgleich");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                WriteDiary("error", "wahrheitsabgleich", "abgleich-fehler", new { fehler = ex.Message });
                logger.LogWarning(ex, "Wahrheitsabgleich fehlgeschlagen — nächster Versuch nach Kadenz.");
                components.MarkFailed("wahrheitsabgleich", ex.Message);
            }

            try
            {
                await Task.Delay(Kadenz, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RunReconciliationAsync(CancellationToken cancellationToken)
    {
        var baseUrl = configuration["ScmPull:BaseUrl"]?.TrimEnd('/');
        var tokenFilePath = configuration["ScmPull:AdminTokenFilePath"]
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Softwareschmiede.Orchestrator", "secrets", "statusserver-admin-maschinentoken.txt");
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("ScmPull:BaseUrl fehlt.");
        var adminToken = (await File.ReadAllTextAsync(tokenFilePath, cancellationToken).ConfigureAwait(false)).Trim();

        // Produktionsseite: alle V2-Orders, keyset-paginiert
        var produktion = new Dictionary<string, string>(); // orderId -> eventKey
        long cursor = 0;
        var complete = false;
        using var client = httpClientFactory.CreateClient("scm-export");
        while (!complete && !cancellationToken.IsCancellationRequested)
        {
            var url = $"{baseUrl}/api/admin/scm-export/work-orders?consumerKind=SmartOrchestrationV2&pageSize={PageSize}&afterId={cursor}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var root = document.RootElement;
            foreach (var item in root.GetProperty("items").EnumerateArray())
            {
                var orderId = item.GetProperty("orderId").GetString()!;
                string? eventKey = null;
                if (item.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.Object
                    && ev.TryGetProperty("eventKey", out var ek))
                    eventKey = ek.GetString();
                produktion[orderId] = eventKey ?? string.Empty;
                if (item.TryGetProperty("rowId", out var rowId) && rowId.ValueKind == JsonValueKind.Number)
                    cursor = Math.Max(cursor, rowId.GetInt64());
            }
            complete = root.GetProperty("complete").GetBoolean();
        }

        // Lokale Seite: alle durable angenommenen Order-Ids und EventKeys
        var lokal = store.GetAllOrderIdentities();

        var fehlendLokal = produktion.Keys.Where(id => !lokal.OrderIds.Contains(id)).ToList();
        var unerwartetLokal = lokal.OrderIds.Where(id => !produktion.ContainsKey(id)).ToList();

        WriteDiary(
            fehlendLokal.Count > 0 ? "error" : unerwartetLokal.Count > 0 ? "warn" : "info",
            "wahrheitsabgleich",
            fehlendLokal.Count > 0 ? "abgleich-luecke" : "abgleich-durchlauf",
            new
            {
                produktionOrders = produktion.Count,
                lokalOrders = lokal.OrderIds.Count,
                fehlendLokal = fehlendLokal.Count,
                unerwartetLokal = unerwartetLokal.Count,
                beispieleFehlend = fehlendLokal.Take(3).ToArray(),
                beispieleUnerwartet = unerwartetLokal.Take(3).ToArray(),
            });

        if (fehlendLokal.Count > 0)
        {
            components.MarkFailed("wahrheitsabgleich", $"{fehlendLokal.Count} produktive Orders fehlen lokal");
            logger.LogError("Wahrheitsabgleich: {Anzahl} produktive Orders fehlen im lokalen Speicher!", fehlendLokal.Count);
        }
        else
        {
            logger.LogInformation("Wahrheitsabgleich: {Produktion} produktive Orders, {Lokal} lokal — vollständig.",
                produktion.Count, lokal.OrderIds.Count);
        }
    }

    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
            components.MarkHealthy("diary");
        else
            components.MarkFailed("diary", error);
    }
}
