using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Softwareschmiede.Orchestrator;

/// <summary>
/// Status-Abrufschnittstelle Grundform: minimaler HTTP-Listener auf http://127.0.0.1:{Port}/status.
///
/// Bewusst als roher TcpListener mit handgeschriebenem Minimal-HTTP umgesetzt statt mit
/// Kestrel oder HttpListener, weil:
/// - HttpListener auf Windows über HTTP.sys läuft und für Nicht-Administratoren eine
///   urlacl-Reservierung (Admin-Rechte) bräuchte — der Orchestrator muss aber als normaler
///   Benutzer unter der Aufgabenplanung laufen können.
/// - Kestrel ist beim Bind-Fehler (Port belegt) für den gesamten Host fatal; hier ist die
///   Status-Schnittstelle dagegen ausdrücklich nicht lebenswichtig — ein belegter Port soll
///   nur ins Tagebuch geschrieben werden und der Rest weiterlaufen.
///
/// SICHERHEIT: Loopback-only, ohne Authentifizierung — das ist in dieser kopflosen
/// Entwicklungsphase bewusst so. Spätere Schichten (UI-Einbettung, externe Clients) müssen
/// diese Schnittstelle härten (Auth, ggf. IPC statt HTTP).
/// </summary>
public sealed class StatusHttpServer(
    ILogger<StatusHttpServer> logger,
    IConfiguration configuration,
    OperationsDiary diary) : BackgroundService
{
    private const int MaxHeaderBytes = 8192;

    private static readonly string HealthFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softwareschmiede.Orchestrator",
        "status",
        "health.json");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var port = configuration.GetValue("Orchestrator:StatusPort", 4731);
        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (SocketException ex)
        {
            // Port belegt o. ä.: belegt ins Tagebuch schreiben, aber der Orchestrator läuft weiter.
            diary.TryWrite("error", "status", "listen-failure", new { port, error = ex.Message }, out _);
            logger.LogWarning("Status-Listener auf Port {Port} konnte nicht gestartet werden: {Message}", port, ex.Message);
            return;
        }

        diary.TryWrite("info", "status", "listening", new { port }, out _);
        logger.LogInformation("Status-Listener aktiv auf http://127.0.0.1:{Port}/status", port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stoppingToken);
                // Fire-and-forget pro Verbindung; Fehler einzelner Requests dürfen den
                // Listener nicht mitreißen.
                _ = Task.Run(() => HandleClientAsync(client), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            listener.Stop();
            diary.TryWrite("info", "status", "stopped", new { port }, out _);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                var stream = client.GetStream();

                // Nur die Request-Zeile interessiert (reine GET-Endpunkte ohne Body).
                var header = await ReadHeaderAsync(stream);
                if (header is null)
                {
                    return;
                }

                var requestLine = header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                var parts = requestLine.Split(' ');
                var path = parts.Length >= 2 ? parts[1] : "/";
                if (parts.Length < 1 || !parts[0].Equals("GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8", "nur GET erlaubt");
                    return;
                }

                switch (path.Split('?')[0])
                {
                    case "/status":
                        await ServeFileAsync(stream, HealthFilePath, "application/json; charset=utf-8");
                        break;
                    case "/status/diary/today":
                        var todayPath = OperationsDiary.FilePathForDate(diary.DirectoryPath, DateOnly.FromDateTime(DateTime.UtcNow));
                        await ServeFileAsync(stream, todayPath, "text/plain; charset=utf-8");
                        break;
                    default:
                        await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "unbekannter pfad");
                        break;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // Client hat z. B. vorzeitig getrennt — kein Tagebucheintrag nötig, kein Fehler des Orchestrators.
                logger.LogDebug("Status-Request endete mit: {Message}", ex.Message);
            }
        }
    }

    private static async Task ServeFileAsync(NetworkStream stream, string path, string contentType)
    {
        if (!File.Exists(path))
        {
            await WriteResponseAsync(stream, 503, "Service Unavailable", "text/plain; charset=utf-8", $"datei noch nicht vorhanden: {Path.GetFileName(path)}");
            return;
        }

        byte[] bytes;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var memory = new MemoryStream())
        {
            await file.CopyToAsync(memory);
            bytes = memory.ToArray();
        }

        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header);
        await stream.WriteAsync(bytes);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string reason, string contentType, string body)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header);
        await stream.WriteAsync(bodyBytes);
    }

    /// <summary>Liest bis zum Ende der HTTP-Header (\r\n\r\n), begrenzt auf <see cref="MaxHeaderBytes"/>.</summary>
    private static async Task<string?> ReadHeaderAsync(NetworkStream stream)
    {
        var buffer = new byte[1024];
        var collected = new MemoryStream();
        while (collected.Length < MaxHeaderBytes)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer);
            }
            catch (IOException)
            {
                return null;
            }

            if (read == 0)
            {
                return null;
            }

            collected.Write(buffer, 0, read);
            var text = Encoding.ASCII.GetString(collected.GetBuffer(), 0, (int)collected.Length);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                return text;
            }
        }

        return null;
    }
}
