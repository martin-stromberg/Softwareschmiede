using System.Security.Cryptography;
using System.Text;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>In-flight-deduplizierter, gecachter Zugang zur Devin-Aktivierungsprobe.
/// Gleichzeitige Aufrufer teilen sich denselben laufenden Probe-Task; ein erfolgreicher Report
/// wird 15 Minuten, ein fehlgeschlagener 30 Sekunden wiederverwendet. Die Probe besitzt ein
/// eigenes CancellationToken: Gewöhnliche Cancellation eines einzelnen Aufrufers löst nur diesen
/// Warter von der geteilten Probe; die Probe selbst wird abgebrochen, wenn der letzte Warter
/// abgemeldet ist oder die explizite UI-Aktion <see cref="CancelActiveProbe"/> den Probe-Token
/// auslöst. Ein Abbruch erzeugt weder ein Ergebnis noch einen Cache-Eintrag — die nächste
/// Anforderung startet eine vollständig neue Probe. Die Probe bleibt fail-closed: Ein technischer
/// Fehlschlag des Laufs erzeugt niemals eine Freigabe.</summary>
public sealed class DevinOrchestrationActivationProbe
{
    /// <summary>Cache-Dauer eines erfolgreichen Aktivierungsreports.</summary>
    public static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromMinutes(15);

    /// <summary>Cache-Dauer eines fehlgeschlagenen Aktivierungsreports.</summary>
    public static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromSeconds(30);

    private readonly Func<CancellationToken, Task<OrchestrationCertificationReport>> _runner;
    private readonly TimeProvider _timeProvider;
    private readonly ICredentialStore? _credentialStore;
    private readonly Func<string>? _inputKeyProvider;
    private readonly object _sync = new();
    private InFlightRun? _inFlight;
    private OrchestrationCertificationReport? _cachedReport;
    private DateTimeOffset _cachedUntil = DateTimeOffset.MinValue;
    private string? _cachedInputKey;

    private sealed class InFlightRun(
        string inputKey,
        CancellationTokenSource probeCts)
    {
        public string InputKey { get; } = inputKey;
        public CancellationTokenSource ProbeCts { get; } = probeCts;
        public Task<OrchestrationCertificationReport> Task { get; set; } = null!;
        public int Waiters;
    }

    /// <summary>Erstellt den produktiven Probe-Zugang auf Grundlage des realen <see cref="DevinOrchestrationCertifier"/>.</summary>
    public DevinOrchestrationActivationProbe(ICredentialStore? credentialStore = null)
        : this(null, null, credentialStore)
    {
    }

    /// <summary>Erstellt einen Probe-Zugang mit injizierbarem Lauf (nur für Tests).</summary>
    /// <param name="runner">Injizierter Probelauf; <see langword="null"/> verwendet den produktiven Zertifizierer.</param>
    /// <param name="timeProvider">Injizierbare Zeitquelle; <see langword="null"/> verwendet die Systemzeit.</param>
    /// <param name="credentialStore">Produktiver Einstellungsspeicher der effektiven Backend-Executable.</param>
    /// <param name="inputKeyProvider">Injizierbarer Eingabeschlüssel für das Probelauf-Caching; <see langword="null"/> verwendet den produktiven Schlüssel aus dem Einstellungsspeicher.</param>
    internal DevinOrchestrationActivationProbe(
        Func<CancellationToken, Task<OrchestrationCertificationReport>>? runner,
        TimeProvider? timeProvider,
        ICredentialStore? credentialStore = null,
        Func<string>? inputKeyProvider = null)
    {
        _credentialStore = credentialStore;
        _inputKeyProvider = inputKeyProvider;
        _runnerIsInjected = runner is not null;
        // Die Probe prüft exakt dieselbe effektive Executable-Auflösung wie das produktive Backend.
        // Der produktive Resolver wird bewusst erst beim tatsächlichen Probelauf erzeugt: Bereits
        // der Aufbau des Zertifizierungskatalogs darf dadurch nicht an fehlender Laufzeitkonfiguration
        // scheitern; ein echter Probelauf ohne nachweisbare Konfiguration bleibt weiter fail-closed.
        _runner = runner ?? (ct => CreateProductionRunner(credentialStore, executablePathOverride: null)(ct));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private readonly bool _runnerIsInjected;

    /// <summary>Erzeugt den produktiven Probelauf für eine bestimmte Executable-Konfiguration.
    /// Ohne Override liest der Resolver die persistierte Plugin-Einstellung aus dem CredentialStore
    /// — exakt wie das produktive Backend. Mit Override steht der noch ungespeicherte Zielwert des
    /// Speichervorgangs an derselben Konfigurationsstelle: Ein nicht-leerer Override ersetzt die
    /// persistierte konfigurierte Executable; eine leere Zeichenfolge führt bewusst zur automatischen
    /// Auflösung (Umgebungsvariable/PATH), ohne die persistierte Konfiguration wieder einzuziehen.</summary>
    private static Func<CancellationToken, Task<OrchestrationCertificationReport>> CreateProductionRunner(ICredentialStore? credentialStore, string? executablePathOverride)
    {
        var resolver = executablePathOverride is null
            ? DevinNativeExecutableResolver.CreateProduction(credentialStore)
            : new DevinNativeExecutableResolver(configuredPathProvider: () => executablePathOverride);
        return ct => new DevinOrchestrationCertifier(
            new DevinOrchestrationCertificationOptions { Resolver = resolver }).CertifyActivationAsync(ct);
    }

    /// <summary>Wählt den Lauf für diese Anforderung: Ein injizierter Testlauf gilt für alle
    /// Eingaben; der produktive Lauf wird bei einem ExecutablePath-Override mit genau diesem
    /// Zielwert erzeugt, damit die Probe nachweislich die später wirksame Installation prüft.</summary>
    private Func<CancellationToken, Task<OrchestrationCertificationReport>> SelectRunner(string? executablePathOverride)
        => _runnerIsInjected || executablePathOverride is null
            ? _runner
            : CreateProductionRunner(_credentialStore, executablePathOverride);

    /// <summary>Liefert den gecachten Report oder beteiligt den Aufrufer als Warter an genau einem
    /// dedupliziert geteilten Probelauf. Die Cancellation des Aufrufers löst ausschließlich diesen
    /// Warter; erst wenn kein Warter mehr an der Probe hängt, wird ihr probe-eigenes Token ausgelöst.</summary>
    /// <param name="ct">Abbruchtoken dieses Wartens.</param>
    /// <param name="executablePathOverride">Expliziter, noch nicht persistierter Zielwert der
    /// Devin-Executable-Konfiguration aus dem aktuellen Speichervorgang; <see langword="null"/>
    /// bedeutet „kein Override — die persistierte Konfiguration gilt". Ein nicht-leerer Override
    /// ersetzt die persistierte konfigurierte Executable für genau diese Probe; eine leere
    /// Zeichenfolge bedeutet „automatische Auflösung ohne konfigurierten Pfad" (die persistierte
    /// Konfiguration wird für die Probe also nicht etwa doch wieder herangezogen). Der Override
    /// ist Teil des Eingabeschlüssels: Cache-Treffer oder in-flight Läufe anderer Pfade werden
    /// niemals als Freigabe dieses Zielpfads verwendet.</param>
    public Task<OrchestrationCertificationReport> GetOrRunAsync(CancellationToken ct = default, string? executablePathOverride = null)
    {
        // Ein bereits abgebrochener Aufrufer darf keine neue Probe mehr erzeugen — sonst würde
        // der Prozess erst gestartet und erst im unmittelbar folgenden Warter-Abbruch wieder
        // beendet. Der Abbruch vor dem Probestart ist damit vollständig wirksam: Es entsteht
        // weder ein Ergebnis noch ein neuer Probe-Lauf.
        ct.ThrowIfCancellationRequested();
        var inputKey = ComputeInputKey(executablePathOverride);
        InFlightRun run;
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            if (_cachedReport is not null && now < _cachedUntil && string.Equals(_cachedInputKey, inputKey, StringComparison.Ordinal))
                return Task.FromResult(_cachedReport);
            // Ein bereits abgeschlossener in-flight Lauf hat sein Ergebnis immer vor Abschluss in den
            // Cache geschrieben (oder ist ohne Ergebnis geendet und darf erneut laufen): Er ist kein
            // laufender Lauf mehr und darf die Cache-Logik nicht überstimmen. Ein Lauf veralteter
            // Eingaben wird abgebrochen und niemals als Freigabe des geänderten Zustands verwendet.
            // Ein in-flight Lauf, dessen Probe-Token bereits ausgelöst wurde (expliziter Abbruch oder
            // Abmeldung des letzten Warters), wird ebenfalls niemals für neue Warter wiederverwendet:
            // Er befindet sich im Abbruch-Teardown und kann nur noch ergebnislos enden — ein neuer
            // Aufrufer würde sonst kommentarlos in einer OperationCanceledException enden. Stattdessen
            // startet er eine sauber getrennte neue Probe, während der Alt-Lauf seinen Teardown
            // ungestört zu Ende führt.
            if (_inFlight is { Task.IsCompleted: false }
                && !_inFlight.ProbeCts.IsCancellationRequested
                && string.Equals(_inFlight.InputKey, inputKey, StringComparison.Ordinal))
            {
                run = _inFlight;
            }
            else
            {
                if (_inFlight is { Task.IsCompleted: false })
                    _inFlight.ProbeCts.Cancel();
                var probeCts = new CancellationTokenSource();
                run = new InFlightRun(inputKey, probeCts);
                // Der Lauf muss bereits als in-flight registriert sein, bevor er gestartet wird:
                // Ein synchron oder sehr schnell abschließender Runner durchläuft RunAndCacheAsync
                // vollständig innerhalb des Starts — nur so kann er seinen Report verbindlich in
                // den Cache schreiben statt ihn wegen des noch nicht zugewiesenen in-flight Eintrags
                // zu verwerfen.
                _inFlight = run;
                run.Task = RunAndCacheAsync(run, inputKey, SelectRunner(executablePathOverride), probeCts.Token);
            }
            run.Waiters++;
        }
        return AwaitAsWaiterAsync(run, ct);
    }

    /// <summary>Bricht die aktuell laufende geteilte Probe über ihren probe-eigenen CancellationToken
    /// ausdrücklich ab (explizite UI-Aktion `Probe abbrechen` sowie kontrollierte Anwendungsbeendigung).
    /// Ohne laufende Probe ist der Aufruf wirkungslos. Ein abgebrochener Lauf hinterlässt keinen
    /// Cache-Eintrag; die nächste Anforderung startet eine neue Probe.</summary>
    public void CancelActiveProbe()
    {
        InFlightRun? run;
        lock (_sync)
        {
            run = _inFlight is { Task.IsCompleted: false } ? _inFlight : null;
        }
        run?.ProbeCts.Cancel();
    }

    /// <summary>Kontrollierte Anwendungsbeendigung: Bricht die aktuell laufende Probe ab und wartet
    /// hart begrenzt auf ihren Abschluss — der Abschluss umfasst den probe-eigenen Teardown des
    /// Zertifizierungslaufs (kontrolliertes Prozessende des Probe-Agenten). Der Rückgabewert wird
    /// auch bei einem Abbruch- oder Fehlerausgang der Probe sowie beim Überschreiten der Wartezeit
    /// niemals zu einer Ausnahme: Das Herunterfahren der Anwendung darf niemals unbegrenzt blockiert
    /// werden, und ein bereits abgebrochener Lauf besitzt kein Ergebnis mehr.</summary>
    public async Task CancelActiveProbeAndWaitAsync(TimeSpan timeout)
    {
        InFlightRun? run;
        lock (_sync)
        {
            run = _inFlight is { Task.IsCompleted: false } ? _inFlight : null;
        }
        if (run is null)
            return;
        run.ProbeCts.Cancel();
        try
        {
            await run.Task.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Timeout, kontrollierter Abbruch und Fehlerausgang der Probe sind beim Herunterfahren
            // gleichermaßen ohne weitere Wirkung — der begrenzte Rückstellpfad endet hier bewusst.
        }
    }

    private async Task<OrchestrationCertificationReport> AwaitAsWaiterAsync(InFlightRun run, CancellationToken ct)
    {
        try
        {
            return await run.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            var cancelProbe = false;
            lock (_sync)
            {
                run.Waiters--;
                // Erst wenn kein einziger Warter mehr an der geteilten Probe hängt, wird sie
                // abgebrochen — solange ein anderer Aufrufer das Ergebnis noch erwartet, läuft sie weiter.
                if (run.Waiters <= 0 && !run.Task.IsCompleted)
                    cancelProbe = true;
            }
            if (cancelProbe)
                run.ProbeCts.Cancel();
        }
    }

    private async Task<OrchestrationCertificationReport> RunAndCacheAsync(InFlightRun run, string inputKey, Func<CancellationToken, Task<OrchestrationCertificationReport>> runner, CancellationToken probeCt)
    {
        // Der geteilte Lauf ist an den probe-eigenen Token gekoppelt, nicht an einen einzelnen
        // Aufrufer: Ein abgemeldeter Warter darf die für alle verbindliche Freigabeentscheidung
        // nicht zerstören. Ausnahmen und Abbrüche erzeugen bewusst keinen Cache-Eintrag.
        var report = await runner(probeCt).ConfigureAwait(false);
        lock (_sync)
        {
            // Nur genau dieser noch aktuelle Lauf unveränderter Eingaben darf seinen Report
            // zwischenspeichern. Der InputKey allein reicht nicht: Nach einem bereits als abgeschlossen
            // betrachteten sehr schnellen Lauf darf dessen späte Cache-Fortsetzung niemals einen inzwischen
            // gestarteten Nachfolger mit zufällig gleichem Schlüssel überstimmen.
            if (_inFlight is not null && ReferenceEquals(_inFlight, run) && string.Equals(_inFlight.InputKey, inputKey, StringComparison.Ordinal))
            {
                _cachedReport = report;
                _cachedInputKey = inputKey;
                _cachedUntil = _timeProvider.GetUtcNow() + (report.Succeeded ? SuccessCacheDuration : NegativeCacheDuration);
            }
        }
        return report;
    }

    /// <summary>Berechnet den geheimnisfreien Eingabeschlüssel der Probe aus der effektiven
    /// produktiven Resolver-Konfiguration, den identitätsrelevanten Metadaten aller auswertbaren
    /// Executable-Kandidaten und den Metadaten der realen Credential-Datei. Secret-Inhalte werden
    /// niemals gelesen oder abgelegt; Länge/Änderungszeit reichen als Änderungsindikator.</summary>
    private string ComputeInputKey(string? executablePathOverride = null)
    {
        if (_inputKeyProvider is not null)
            return _inputKeyProvider();
        var material = new StringBuilder();
        string? configured = null;
        if (executablePathOverride is not null)
        {
            // Der noch ungespeicherte Zielwert des Speichervorgangs steht im Schlüssel an derselben
            // Konfigurationsstelle wie der persistierte Wert: Ein Cache-Treffer oder in-flight Lauf
            // eines anderen Pfads kann niemals als Freigabe dieses Zielpfads durchrutschen. Die
            // leere Zeichenfolge (automatische Auflösung) ist davon deutlich unterschieden, ebenso
            // vom fehlenden Override (persistierter Stand).
            configured = executablePathOverride;
            material.Append("override=1;");
        }
        else
        {
            try
            {
                configured = _credentialStore?.GetCredential(DevinNativeExecutableResolver.ConfiguredExecutablePathSettingKey);
            }
            catch (Exception ex)
            {
                material.Append("configured-error=").Append(ex.GetType().Name).Append(';');
            }
        }
        material.Append("configured=").Append(configured ?? string.Empty).Append(';');
        var explicitEnvironment = Environment.GetEnvironmentVariable(DevinNativeExecutableResolver.ExplicitPathEnvironmentVariable);
        material.Append("env=").Append(explicitEnvironment ?? string.Empty).Append(';');
        AppendFileIdentity(material, configured);
        AppendFileIdentity(material, explicitEnvironment);

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        material.Append("path=").Append(pathValue ?? string.Empty).Append(';');
        if (!string.IsNullOrWhiteSpace(pathValue))
        {
            foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    AppendFileIdentity(material, Path.Combine(directory, "devin.exe"));
                }
                catch (ArgumentException)
                {
                }
            }
        }

        try
        {
            AppendFileIdentity(material, new DevinCredentialProvider().CredentialPath);
        }
        catch (Exception ex)
        {
            material.Append("credential-path-error=").Append(ex.GetType().Name).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())));
    }

    private static void AppendFileIdentity(StringBuilder material, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            var expanded = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            var info = new FileInfo(expanded);
            material.Append("file=").Append(expanded).Append(':')
                .Append(info.Exists ? info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing").Append(':')
                .Append(info.Exists ? info.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0").Append(';');
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            material.Append("file-error=").Append(path).Append(':').Append(ex.GetType().Name).Append(';');
        }
    }
}
