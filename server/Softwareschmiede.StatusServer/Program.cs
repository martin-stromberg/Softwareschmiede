using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using msTools.Updater;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Endpoints;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Relay;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Status;
using Softwareschmiede.StatusServer.Update;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<StatusServerOptions>(builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<IOptions<StatusServerOptions>>().Value;
    return new InstanceSnapshotCache(
        sp.GetRequiredService<TimeProvider>(),
        TimeSpan.FromSeconds(Math.Max(10, options.App.StaleAfterSeconds)));
});
builder.Services.AddSingleton<StatusPageComposer>();
// Der TTL-/ETag-Cache des GitHubStatusService ist bewusst request-übergreifend:
// Ein typed HttpClient wäre transient und der In-Memory-Cache würde keinen Request
// überleben (Stale-Fallback und 304-Revalidierung wären in Produktion wirkungslos).
// Daher Singleton — der Dienst ist dafür thread-sicher ausgelegt (Semaphore-geschützter Cache).
builder.Services.AddHttpClient("github-status", (sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<StatusServerOptions>>().Value;
    var apiBaseUrl = string.IsNullOrWhiteSpace(options.GitHub.ApiBaseUrl) ? "https://api.github.com/" : options.GitHub.ApiBaseUrl;
    client.BaseAddress = new Uri(apiBaseUrl, UriKind.Absolute);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.Timeout = TimeSpan.FromSeconds(20);
    var gitHubToken = GitHubTokenNormalizer.Normalize(options.GitHub.Token);
    if (gitHubToken is not null)
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", gitHubToken);
});
builder.Services.AddSingleton(sp => new GitHubStatusService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("github-status"),
    sp.GetRequiredService<IOptions<StatusServerOptions>>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILogger<GitHubStatusService>>()));

// Self-Update über msTools.Updater: Quelle, Orchestrierung und die beiden
// Bibliotheks-Hintergrunddienste (periodische Prüfung/Download im Zeitfenster,
// tägliche Installation zur ScheduledInstallTime). Der Datenbankpfad wird vorab
// aufgelöst, damit ein konfiguriertes Ziel innerhalb des Anwendungsverzeichnisses
// beim Update-Dateiaustausch geschützt werden kann.
var databasePath = builder.Configuration["Data:DatabasePath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "data", "statusserver.db");
var updateOptions = builder.Configuration
    .GetSection(StatusServerUpdateOptions.SectionName)
    .Get<StatusServerUpdateOptions>() ?? new StatusServerUpdateOptions();
builder.UseAutoUpdate(cfg => cfg.SetInitialConfiguration(
    updateOptions, databasePath, builder.Environment.ContentRootPath));
builder.Services.AddSingleton(updateOptions);
builder.Services.AddHttpClient(StatusServerUpdateSourceFactory.HttpClientName, (sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<StatusServerOptions>>().Value;
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    var gitHubToken = GitHubTokenNormalizer.Normalize(options.GitHub.Token);
    if (gitHubToken is not null)
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", gitHubToken);
});
builder.Services.AddSingleton<StatusServerUpdateSourceFactory>();
builder.Services.AddSingleton<UpdateStatusMapper>();
builder.Services.AddScoped<StatusServerUpdateService>();
builder.Services.AddScoped<UpdateTriggerRateLimiter>();
builder.Services.AddSingleton<McpAdminAccessValidator>();
builder.Services.AddHttpContextAccessor();

var databaseDirectory = Path.GetDirectoryName(databasePath);
if (!string.IsNullOrEmpty(databaseDirectory))
    Directory.CreateDirectory(databaseDirectory);
builder.Services.AddDbContext<StatusServerDbContext>(options =>
    options.UseSqlite($"Data Source={databasePath}"));

// Geschützte Secret-Ablage außerhalb der regulären Datenbank: Die GitHub-App-
// Geheimnisse liegen AES-256-GCM-verschlüsselt in einer separaten SQLite-Datei.
// Produktiv ist der Master-Schlüssel zwingend über SecretStorage:MasterKey aus der
// Konfiguration (außerhalb der Datenablage) zu beziehen — ohne ihn scheitert der
// Serverstart hier sofort mit einer klaren Fehlermeldung (fail-fast). Nur in der
// Development-Umgebung darf der Speicher eine lokale master.key-Datei erzeugen/lesen.
var secretsDirectory = builder.Configuration["Data:SecretsDirectory"]
    ?? Path.Combine(databaseDirectory ?? Path.Combine(builder.Environment.ContentRootPath, "data"), "secrets");
builder.Services.AddSingleton(new ProtectedSecretStorage(
    secretsDirectory,
    builder.Configuration["SecretStorage:MasterKey"],
    allowMasterKeyFileFallback: builder.Environment.IsDevelopment()));
builder.Services.AddScoped<GitHubAppConnectionService>();
builder.Services.AddScoped<IGitHubWebhookIngestionService, GitHubWebhookIngestionService>();
builder.Services.AddScoped<GitHubWebhookEventTransformer>();
builder.Services.AddScoped<ScmWorkOrderStore>();
builder.Services.AddScoped<GitHubWebhookDeliveryRetentionService>();
builder.Services.AddHostedService<GitHubWebhookDeliveryRetentionBackgroundService>();
builder.Services.AddHostedService<ScmWorkOrderRetentionBackgroundService>();
builder.Services.AddHttpClient<GitHubAppAuthService>(client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.Timeout = TimeSpan.FromSeconds(20);
});

// Installationserkennung: reaktive Webhook-Auswertung (Primärweg), persistenter
// Zuordnungsspeicher sowie periodischer API-Abgleich (Korrektiv, für die spätere
// Reconciliation wiederverwendbar aufgebaut).
builder.Services.Configure<GitHubInstallationSyncOptions>(
    builder.Configuration.GetSection(GitHubInstallationSyncOptions.SectionName));
builder.Services.AddScoped<GitHubAppInstallationStore>();
builder.Services.AddScoped<GitHubInstallationWebhookProcessor>();
builder.Services.AddHttpClient<GitHubAppInstallationApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddScoped<GitHubAppMigrationDiagnosticsService>();
builder.Services.AddScoped<GitHubAppInstallationSyncService>();
builder.Services.AddScoped<GitHubReconciliationCheckpointStore>();
builder.Services.AddScoped<GitHubWorkOrderReconciliationService>();
builder.Services.AddScoped<ScmConsumerKindWatermarkService>();
builder.Services.AddScoped<GitHubWebhookBackfillService>();
builder.Services.AddSingleton<ScmBackfillRequestSignal>();
builder.Services.AddHostedService<GitHubWebhookBackfillBackgroundService>();

// MCP-Endpunkt (Streamable HTTP) für die maschinelle Update-Steuerung: bedarfsausgelöster
// Trigger der Update-Prüfung/-Installation durch das Orchestrierungs-System.
// Die Absicherung erfolgt request-seitig per Bearer-Relay-Token (Middleware unten).
builder.Services.AddMcpServer()
    // Stateless: Der Endpunkt ist ein reiner Befehlsauslöser ohne Sitzungszustand —
    // keine Session-Verwaltung, kein Affinitätsbedarf hinter einem Reverse Proxy.
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<StatusServerUpdateTools>();
builder.Services.AddHttpClient<GitHubReconciliationApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHostedService<GitHubAppInstallationSyncBackgroundService>();

// Repositorybezogene Issue-Statistik: Der named Client "github-statistics" trägt
// bewusst KEIN statisches DefaultRequestHeaders.Authorization — jede Anfrage setzt
// Authorization explizit pro Credential oder lässt den Header beim anonymen
// Kandidaten nachweislich leer. ApiBaseUrl ist nur ein interner Test-/Diagnose-Override.
builder.Services.Configure<RepositoryStatisticsOptions>(
    builder.Configuration.GetSection(RepositoryStatisticsOptions.SectionName));
builder.Services.AddHttpClient(GitHubRepositoryStatisticsApiClient.HttpClientName, (sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<RepositoryStatisticsOptions>>().Value;
    var baseUrl = string.IsNullOrWhiteSpace(options.ApiBaseUrl) ? "https://api.github.com/" : options.ApiBaseUrl;
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<GitHubInstallationTokenCache>();
builder.Services.AddSingleton<GitHubRepositoryIdentityResolutionCache>();
builder.Services.AddScoped<GitHubRepositoryStatisticsApiClient>();
builder.Services.AddScoped<GitHubStatisticsAccessService>();
builder.Services.AddScoped<GitHubRepositoryIdentityResolver>();
builder.Services.AddScoped<RepositoryStatisticsStore>();
builder.Services.AddScoped<RepositoryCatalogService>();
builder.Services.AddHostedService<RepositoryCatalogBackgroundService>();
builder.Services.AddSingleton<RepositoryStatisticsSyncQueue>();
builder.Services.AddScoped<RepositoryStatisticsSyncRequestService>();
builder.Services.AddScoped<RepositoryStatisticsSyncRunner>();
builder.Services.AddHostedService<RepositoryStatisticsSyncBackgroundService>();
builder.Services.AddScoped<RepositoryStatisticsViewModelFactory>();
builder.Services.AddSingleton<RepositoryStatisticsPageComposer>();

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = PasswordPolicy.MinLength;
        options.Lockout.MaxFailedAccessAttempts = 3;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromHours(1);
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<StatusServerDbContext>();

builder.Services.AddAntiforgery();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(StatusRoles.PageAccessPolicy,
        policy => policy.RequireRole(StatusRoles.Administration, StatusRoles.Ueberwacher));
    options.AddPolicy(StatusRoles.AdminOnlyPolicy,
        policy => policy.RequireRole(StatusRoles.Administration));
});
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/access-denied";
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(ServerSettingsService.DefaultSessionDurationMinutes);
    // Erneuerung erst nach halber Ticket-Laufzeit; die eigentliche Erneuerungs-
    // entscheidung trifft StatusServerCookieEvents.ValidatePrincipal mit der
    // admin-konfigurierbaren Dauer.
    options.SlidingExpiration = true;
    options.EventsType = typeof(StatusServerCookieEvents);
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Reverse-Proxy-Betrieb: Scheme/Host des eingehenden Requests übernehmen
    // (Trusted-Proxy-Liste für Self-Hosting geleert).
    options.ForwardedHeaders = ForwardedHeaders.All;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddScoped<RelayTokenValidator>();
builder.Services.AddScoped<RelayTokenService>();
builder.Services.AddSingleton<RelayTokenPlaintextStore>();
builder.Services.AddScoped<ServerSettingsService>();
builder.Services.AddScoped<UserAdminService>();
builder.Services.AddScoped<StatusServerCookieEvents>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await StatusServerDatabaseInitializer.InitializeAsync(scope.ServiceProvider).ConfigureAwait(false);
    // Bereitstellungs-Watermark des nachrüstungsfähigen Serverstands: einmalig beim
    // ersten Start dieses Stands setzen — er begrenzt den Backfill-Horizont aller
    // Consumer-Arten nach unten („nur Ereignisse ab Bereitstellung").
    await scope.ServiceProvider.GetRequiredService<ScmConsumerKindWatermarkService>()
        .EnsureDeploymentWatermarkAsync()
        .ConfigureAwait(false);
}

// Optionaler PathBase-Betrieb hinter einem Reverse Proxy unter einem URL-Unterpfad
// (z.B. https://example.com/softwareschmiede/) statt auf dem Domain-Root. Gesteuert
// ueber den Konfigurationsschluessel "PathBase"; leer = unveraendertes Verhalten.
// PageShell.BasePath wird zusaetzlich request-lokal aus der konfigurierten externen
// PathBase gespeist, weil die server-gerenderten Seiten ihre Links/Formular-Aktionen/
// Redirects als literale, root-absolute Pfade bauen (kein Blazor-Router), die von
// UsePathBase selbst nicht erfasst werden.
var configuredPathBase = app.Configuration["PathBase"]?.TrimEnd('/');
if (!string.IsNullOrWhiteSpace(configuredPathBase))
    app.UsePathBase(configuredPathBase);
app.Use(async (context, next) =>
{
    // Reverse Proxies können den Präfix entweder durchreichen (UsePathBase
    // extrahiert ihn dann) oder bereits vor der Weiterleitung abschneiden.
    // Für Links zählt daher die konfigurierte externe PathBase dieser Server-
    // instanz; die Request-Pipeline macht sie nur async-lokal statt prozessglobal wirksam.
    using var basePathScope = PageShell.UseBasePath(
        string.IsNullOrWhiteSpace(configuredPathBase) ? context.Request.PathBase.Value : configuredPathBase);
    await next(context);
});

// Persistierte Admin-Einstellungen (Kanal/Modus/Installationszeit) auf die
// Bibliotheksoptionen anwenden, bevor app.Run() die Hintergrunddienste startet.
await app.ApplyPersistedUpdateSettingsAsync().ConfigureAwait(false);

app.UseForwardedHeaders();

// MCP-Absicherung: Der /mcp-Pfad steuert den Code-Austausch und Neustart des Servers
// und ist daher ausschließlich mit dem dedizierten Admin-Maschinentoken der
// Server-Konfiguration (McpAdmin:Token) erreichbar — NIEMALS mit Consumer-Relay-Tokens:
// Die Relay-Tokens werden flächendeckend an App-Installationen auf Anwender-Maschinen
// ausgegeben und dürften den Update-Trigger nicht auslösen können (Berechtigungstrennung,
// siehe docs/projects/projekt-ereignisverarbeitung/schritt-2-bedrohungsbetrachtung-update-trigger.md).
// Dieselbe Schutzart gilt für den administrativen SCM-Export unter /api/admin/scm-export:
// Die exportierten Webhook-Rohbelege enthalten private Repository-Inhalte — die härteste
// existente Schutzart (Admin-Maschinentoken statt Cookie-Session oder Relay-Token) ist
// angemessen, weil der Export maschinell und wiederholbar durch die Orchestrierung erfolgt.
// Query-Tokens werden nicht akzeptiert (kein Secret in URLs/Proxy-Logs); ohne
// konfiguriertes Admin-Token ist der Trigger fail-closed deaktiviert.
_ = app.Services.GetRequiredService<McpAdminAccessValidator>();
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/mcp")
        || context.Request.Path.StartsWithSegments("/api/admin/scm-export"),
    branch => branch.Use(async (context, next) =>
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : null;
        var validator = context.RequestServices.GetRequiredService<McpAdminAccessValidator>();
        if (!validator.IsValid(token))
        {
            // Ein Audit-Eintrag je Fehlversuch — bewusst ohne Throttling: Fehlerhafte
            // Orchestrierungs-Konfigurationen und Scans sind sonst forensisch unsichtbar.
            // Der Klartext wird niemals protokolliert, nur der nicht reversible Fingerabdruck.
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Softwareschmiede.StatusServer.Security.McpAdminAccess");
            var hasToken = !string.IsNullOrEmpty(token);
            logger.LogWarning(
                "Audit: MCP-Zugriff abgelehnt (401) — Grund {RejectionReason}, Remote-IP {RemoteIpAddress}, Token-Fingerabdruck {TokenFingerprint}.",
                hasToken ? "ungueltig" : "fehlend",
                context.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
                hasToken ? McpAdminAccessValidator.Fingerprint(token!) : "kein-token");
            context.Response.Headers.WWWAuthenticate = "Bearer";
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // Audit-Identität für das Tool: Der nicht reversible Fingerabdruck des
        // authentifizierten Tokens — die Token-Identität wird nicht verworfen.
        context.Items[McpAdminAccessValidator.TokenFingerprintItemKey] = McpAdminAccessValidator.Fingerprint(token!);
        await next(context).ConfigureAwait(false);
    }));
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapHub<StatusRelayHub>("/relay");
app.MapAuthEndpoints();
app.MapAdminEndpoints();
app.MapGitHubAppAdminEndpoints();
app.MapGitHubWebhookEndpoints();
// Verwaltete Fehlerinjektion (Gatter-Proben): bei aktivem scm-503-Schalter antworten die
// SCM-Arbeitsauftrags-Endpunkte mit echtem HTTP 503 — der Pull-Client muss das als
// Fehlerklasse server klassifizieren. Nur Schalter-fähig über das Admin-Maschinentoken.
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api/scm/work-orders"),
    branch => branch.Use(async (context, next) =>
    {
        if (Softwareschmiede.StatusServer.Endpoints.FaultInjectionEndpoints.Scm503IstAktiv)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "30";
            await context.Response.WriteAsJsonAsync(new { error = "verwaltete fehlerinjektion: scm-503 aktiv" });
            return;
        }
        await next();
    }));
app.MapScmWorkOrderEndpoints();
app.MapFaultInjectionEndpoints();
app.MapScmExportEndpoints();
app.MapRepositoryStatisticsEndpoints();
app.MapMcp("/mcp");

app.MapGet("/", async (
    HttpContext httpContext,
    InstanceSnapshotCache cache,
    GitHubStatusService gitHub,
    StatusPageComposer composer,
    IOptions<StatusServerOptions> options,
    UserManager<ApplicationUser> userManager,
    IAntiforgery antiforgery,
    RepositoryCatalogService repositoryCatalog,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    var overview = await gitHub.GetRepositoryStatusOverviewAsync(cancellationToken).ConfigureAwait(false);
    var instances = cache.GetAll();

    // Katalog-Upserts in der geplanten Reihenfolge: konfigurierte/discovered Repositories,
    // indizierte Systemquellen, dann die aktuellen App-Snapshots. Fehler der kumulativen
    // Katalogpflege dürfen die Statusseite selbst nicht verschlechtern.
    var catalogLogger = loggerFactory.CreateLogger("Softwareschmiede.StatusServer.Statistics.RepositoryCatalogIngestion");
    IReadOnlyList<Softwareschmiede.StatusServer.Data.GitHubRepositoryCatalogEntry> catalogEntries = [];
    try
    {
        await repositoryCatalog.UpsertFromStatusRepositoriesAsync(overview.Repositories, cancellationToken).ConfigureAwait(false);
        await repositoryCatalog.EnsureSystemSourcesAsync(cancellationToken).ConfigureAwait(false);
        await repositoryCatalog.AnalyzeAppSnapshotsAsync(instances, cancellationToken).ConfigureAwait(false);
        catalogEntries = await repositoryCatalog.ListEntriesAsync(cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        catalogLogger.LogWarning(ex, "Repository-Katalog-Pflege beim Rendern der Statusseite fehlgeschlagen.");
    }

    var user = await EndpointSecurityExtensions
        .BuildUserContextAsync(httpContext, userManager, antiforgery)
        .ConfigureAwait(false);
    var html = composer.Render(instances, overview.Repositories, options.Value.Page.RefreshSeconds, user,
        overview.Discovery, catalogEntries);
    return Results.Content(html, PageShell.HtmlContentType);
}).RequireAuthorization(StatusRoles.PageAccessPolicy);

app.MapGet("/status.json", async (
    InstanceSnapshotCache cache,
    GitHubStatusService gitHub,
    TimeProvider timeProvider,
    CancellationToken cancellationToken) =>
{
    var overview = await gitHub.GetRepositoryStatusOverviewAsync(cancellationToken).ConfigureAwait(false);
    // Bei deaktivierter Discovery exakt die bisherige JSON-Form ohne gitHubDiscovery-Feld.
    if (overview.Discovery is null)
    {
        return Results.Json(new
        {
            GeneratedUtc = timeProvider.GetUtcNow(),
            Instances = cache.GetAll(),
            GitHub = overview.Repositories,
        });
    }

    return Results.Json(new
    {
        GeneratedUtc = timeProvider.GetUtcNow(),
        Instances = cache.GetAll(),
        GitHub = overview.Repositories,
        GitHubDiscovery = overview.Discovery,
    });
}).RequireAuthorization(StatusRoles.PageAccessPolicy);

app.Run();

/// <summary>Programmeinstieg des Status-Servers (partial für <c>WebApplicationFactory</c>-Tests).</summary>
public partial class Program;
