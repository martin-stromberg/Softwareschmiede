using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.UIA3;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.App.Views;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Services;
using Softwareschmiede.Tests.Infrastructure.Services;
using System.Diagnostics;
using System.IO;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// Basisklasse für WPF-E2E-Tests. Startet die Anwendung als separaten Prozess,
/// wartet auf das Hauptfenster und beendet den Prozess nach dem Test.
/// </summary>
public abstract class WpfTestBase : IDisposable
{
    private const string BuildConfigDebug = "Debug";
    private const string BuildConfigRelease = "Release";

    // Fallback, falls der TFM nicht aus dem Test-Ausgabeverzeichnis abgeleitet werden kann.
    private const string TargetFramework = "net11.0-windows10.0.17763.0";

    /// <summary>
    /// Kurzes Timeout (20s) für schnell erscheinende UI-Elemente. Siehe <see cref="ElementWaitHelper.Short"/>
    /// für die Begründung des konkreten Werts.
    /// </summary>
    protected static readonly TimeSpan Short = ElementWaitHelper.Short;

    /// <summary>Mittleres Timeout (15s) für UI-Elemente nach asynchronen Operationen.</summary>
    protected static readonly TimeSpan Medium = ElementWaitHelper.Medium;

    /// <summary>Langes Timeout (30s), z. B. für das initiale Erscheinen des Hauptfensters.</summary>
    protected static readonly TimeSpan Long = ElementWaitHelper.Long;

    /// <summary>
    /// Credential-Schlüssel, die von E2E-Tests direkt oder indirekt (über die UI) im OS-weiten
    /// Windows Credential Store gesetzt werden. Wird ein neuer Schlüssel von einem E2E-Test
    /// verwendet, muss er hier ergänzt werden, damit er vom Backup/Restore erfasst wird.
    /// </summary>
    private static readonly string[] ManagedCredentialKeys =
    [
        "Softwareschmiede.Codex.CommandLineParameters",
        "LocalDirectoryPlugin.ConfirmGitInitInSourceDirectory",
        "LocalDirectoryPlugin.WorkspaceMode",
        "LocalDirectoryPlugin.SourceDirectory",
        "Softwareschmiede.Codex.ExecutablePath",
        "Softwareschmiede.Devin.ExecutablePath",
        "Softwareschmiede.Devin.SessionMode",
        "Softwareschmiede.Devin.CommandLineParameters",
        "Softwareschmiede:RemoteStatus:RelayToken",
    ];
    private static readonly string[] ProjectsButtonNames = [" Projekte", "Projekte"];
    private static readonly string[] SettingsButtonNames = [" Einstellungen", "Einstellungen"];

    private FlaUI.Core.Application? _application;
    private UIA3Automation? _automation;
    private string _testDbPath;
    private readonly CredentialStoreSnapshot _credentialSnapshot;
    private string? _appLogDirectory;
    private LogSnapshot _appLogSnapshot;
    private IReadOnlyDictionary<string, string?>? _lastLaunchEnvironmentVariables;
    private string? _lastLaunchAppExecutablePathOverride;

    /// <summary>
    /// Pfad zur SQLite-Testdatenbank des laufenden App-Prozesses. Ermöglicht Tests, Vorbedingungen
    /// direkt in der Datenbank zu hinterlegen, die über die UI (noch) nicht abbildbar sind
    /// (z. B. ein vorkonfiguriertes Arbeitsverzeichnis, solange kein Plugin die Verzeichnisstruktur-
    /// Vorschau unterstützt).
    /// </summary>
    protected string TestDbPath => _testDbPath;

    /// <summary>Gibt den FlaUI-Automatisierungskontext zurück.</summary>
    /// <exception cref="InvalidOperationException">Wird geworfen, wenn <see cref="LaunchApp"/> noch nicht aufgerufen wurde.</exception>
    protected UIA3Automation Automation => _automation ?? throw new InvalidOperationException("LaunchApp muss vor dem Zugriff auf Automation aufgerufen werden.");

    /// <summary>Gibt den gestarteten FlaUI-Application-Handle zurück.</summary>
    /// <exception cref="InvalidOperationException">Wird geworfen, wenn <see cref="LaunchApp"/> noch nicht aufgerufen wurde.</exception>
    protected FlaUI.Core.Application FlaUiApp => _application ?? throw new InvalidOperationException("LaunchApp muss vor dem Zugriff auf FlaUiApp aufgerufen werden.");

    /// <summary>Initialisiert eine neue Instanz und erzeugt einen temporären DB-Pfad.</summary>
    protected WpfTestBase()
    {
        _testDbPath = Path.Combine(
            Path.GetTempPath(),
            $"softwareschmiede_e2e_{Guid.NewGuid():N}.db");
        _credentialSnapshot = new CredentialStoreSnapshot(new WindowsCredentialStore(), ManagedCredentialKeys);
    }

    /// <summary>
    /// Löscht die temporäre Testdatenbank, falls sie existiert. Sollte nach jedem Test aufgerufen werden, um sicherzustellen, dass keine Testdaten zurückbleiben.
    /// </summary>
    protected void DeleteTestDatabase()
    {
        if (File.Exists(_testDbPath))
            File.Delete(_testDbPath);
    }

    /// <summary>
    /// Löscht die Logdatei des <see cref="Softwareschmiede.Infrastructure.Services.RecordingProcessStarter"/>, falls sie existiert.
    /// Verhindert, dass Einträge aus vorherigen Testläufen die Substring-Prüfungen von
    /// <see cref="WaitForProcessStartEntryAsync"/> verfälschen.
    /// </summary>
    private void DeleteProcessStartLog()
    {
        var path = ResolveProcessStartLogPath();
        if (File.Exists(path))
            File.Delete(path);
    }

    /// <summary>Löst den Pfad der Prozessstart-Logdatei für die Testdatenbank dieser Instanz auf.</summary>
    /// <returns>Der Pfad zur Prozessstart-Logdatei.</returns>
    protected string ResolveProcessStartLogPath()
        => RecordingProcessStarter.ResolveLogFilePath(_testDbPath);

    /// <summary>
    /// Löscht die Logdatei des <see cref="Softwareschmiede.Infrastructure.Services.RecordingSystemShutdownService"/>, falls sie existiert.
    /// Verhindert, dass Einträge aus vorherigen Testläufen die Substring-Prüfungen von
    /// <see cref="WaitForSystemShutdownEntryAsync"/> verfälschen.
    /// </summary>
    private void DeleteSystemShutdownLog()
    {
        var path = ResolveSystemShutdownLogPath();
        if (File.Exists(path))
            File.Delete(path);
    }

    /// <summary>Löst den Pfad der System-Shutdown-Logdatei für die Testdatenbank dieser Instanz auf.</summary>
    /// <returns>Der Pfad zur System-Shutdown-Logdatei.</returns>
    protected string ResolveSystemShutdownLogPath()
        => RecordingSystemShutdownService.ResolveLogFilePath(_testDbPath);

    /// <summary>
    /// Wartet, bis die Logdatei des <see cref="Softwareschmiede.Infrastructure.Services.RecordingSystemShutdownService"/> einen
    /// Eintrag enthält, der <paramref name="substring"/> enthält. Voraussetzung: die App läuft im Testmodus
    /// (<see cref="LaunchApp"/> wurde aufgerufen), sodass <c>ISystemShutdownService</c> auf
    /// <see cref="Softwareschmiede.Infrastructure.Services.RecordingSystemShutdownService"/> zeigt.
    /// </summary>
    /// <param name="substring">Der erwartete Teilstring innerhalb eines Logeintrags (z. B. <c>erzwingen=True</c>).</param>
    /// <param name="timeout">Maximale Wartezeit. Standard: <see cref="Short"/>.</param>
    /// <exception cref="TimeoutException">Wird geworfen, wenn kein passender Eintrag innerhalb von <paramref name="timeout"/> erscheint.</exception>
    protected async Task WaitForSystemShutdownEntryAsync(string substring, TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? Short;
        var path = ResolveSystemShutdownLogPath();
        var deadline = DateTime.UtcNow + effectiveTimeout;

        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                try
                {
                    var content = await File.ReadAllTextAsync(path);
                    if (content.Contains(substring, StringComparison.Ordinal))
                        return;
                }
                catch (IOException)
                {
                    // Die Logdatei wird gerade parallel von der App beschrieben — nächster Poll versucht erneut.
                }
            }

            await Task.Delay(200);
        }

        throw new TimeoutException(
            $"Die System-Shutdown-Logdatei enthielt nicht innerhalb von {effectiveTimeout.TotalSeconds}s einen Eintrag mit '{substring}'.");
    }

    /// <summary>
    /// Wartet, bis die Logdatei des <see cref="Softwareschmiede.Infrastructure.Services.RecordingProcessStarter"/> einen
    /// Eintrag enthält, der <paramref name="substring"/> enthält. Voraussetzung: die App läuft im Testmodus
    /// (<see cref="LaunchApp"/> wurde aufgerufen), sodass <c>IProcessStarter</c> auf
    /// <see cref="Softwareschmiede.Infrastructure.Services.RecordingProcessStarter"/> zeigt.
    /// </summary>
    /// <param name="substring">Der erwartete Teilstring innerhalb eines Logeintrags.</param>
    /// <param name="timeout">Maximale Wartezeit. Standard: <see cref="Short"/>.</param>
    /// <param name="sinceContent">
    /// Bereits zuvor gelesener Loginhalt der Logdatei. Ist er nicht leer, wird nur der seit diesem Inhalt
    /// neu hinzugekommene Teil der Logdatei durchsucht - notwendig, wenn ein zuvor bereits aufgezeichneter
    /// Prozessstart denselben Teilstring enthält (z. B. denselben aufgelösten Arbeitsverzeichnis-Pfad) und
    /// deshalb allein kein Beweis für einen NEUEN Prozessstart wäre.
    /// </param>
    /// <exception cref="TimeoutException">Wird geworfen, wenn kein passender Eintrag innerhalb von <paramref name="timeout"/> erscheint.</exception>
    protected async Task WaitForProcessStartEntryAsync(string substring, TimeSpan? timeout = null, string sinceContent = "")
    {
        var effectiveTimeout = timeout ?? Short;
        var path = ResolveProcessStartLogPath();
        var deadline = DateTime.UtcNow + effectiveTimeout;

        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                try
                {
                    var content = await File.ReadAllTextAsync(path);
                    if (content.Length > sinceContent.Length
                        && content[sinceContent.Length..].Contains(substring, StringComparison.Ordinal))
                        return;
                }
                catch (IOException)
                {
                    // Die Logdatei wird gerade parallel von der App per File.AppendAllText beschrieben
                    // (AufzeichnenderProzessStarter.Starten). Ein kollidierender Zugriff wird beim
                    // nächsten Poll-Intervall erneut versucht, statt den Test abzubrechen.
                }
            }

            await Task.Delay(200);
        }

        throw new TimeoutException(
            $"Die Prozessstart-Logdatei enthielt nicht innerhalb von {effectiveTimeout.TotalSeconds}s einen Eintrag mit '{substring}'.");
    }

    /// <summary>
    /// Startet die Anwendung als Prozess mit einem temporären Datenbankpfad.
    /// Wartet, bis das Hauptfenster sichtbar ist.
    /// </summary>
    /// <remarks>
    /// Zentraler Skip-Punkt für ALLE echten Fenster-E2E-Tests: Jeder FlaUI-App-Start - auch
    /// indirekt über <see cref="LaunchAppAndGetMainWindow"/>, <see cref="RestartAppPreservingDatabase"/>
    /// oder die Fixture-basierten Pfade - läuft durch diese Methode. Ist
    /// <c>SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1</c> gesetzt (<see cref="WpfE2EEnvironmentProbe"/>),
    /// wirft der Aufruf eine <c>Xunit.Sdk.SkipException</c> (via <c>Assert.SkipWhen</c>),
    /// bevor der Prozess überhaupt startet. xUnit.v3 wertet das für jede Testmethode
    /// als "Skipped" statt als Fehler - ohne zusätzliches Attribut.
    /// </remarks>
    /// <param name="ensureDatabaseDeleted">Gibt an, ob die Testdatenbank vor dem Start gelöscht werden soll. Sollte normalerweise auf true gesetzt werden, um sicherzustellen, dass jeder Test mit einer frischen Datenbank beginnt.</param>
    /// <param name="environmentVariables">
    /// Zusätzliche prozessbezogene Umgebungsvariablen für den gestarteten App-Prozess
    /// (z. B. <c>SOFTWARESCHMIEDE_UPDATE_TEST_CONFIG</c>). Werte von <c>null</c> entfernen die
    /// Variable im Kindprozess. Die Variablen werden ausschließlich über <see cref="ProcessStartInfo.Environment"/>
    /// gesetzt und beeinflussen den Testprozess selbst nicht.
    /// </param>
    /// <param name="appExecutablePathOverride">
    /// Optionaler expliziter Pfad zu einer isolierten App-Kopie. Für Szenarien, deren automatischer
    /// Datenbankpfad nicht im gemeinsamen Build-Ausgabeverzeichnis liegen darf.
    /// </param>
    protected FlaUI.Core.Application LaunchApp(
        bool ensureDatabaseDeleted = true,
        IReadOnlyDictionary<string, string?>? environmentVariables = null,
        string? appExecutablePathOverride = null)
    {
        SkipWhenWpfE2ENotAvailable();

        // Ein expliziter Datenbankpfad in den prozessbezogenen Umgebungsvariablen (z. B. der
        // fixture-eigene DB-Pfad der Update-E2E-Umgebung) wird zum effektiven Test-DB-Pfad, damit
        // DeleteTestDatabase/OpenTestDbContext/ResolveProzessStartLogPfad konsistent bleiben.
        if (environmentVariables is not null
            && environmentVariables.TryGetValue("SOFTWARESCHMIEDE_TEST_DB_PATH", out var dbPathOverride)
            && !string.IsNullOrWhiteSpace(dbPathOverride))
        {
            _testDbPath = dbPathOverride;
        }

        if (ensureDatabaseDeleted)
        {
            DeleteTestDatabase();
        }

        DeleteProcessStartLog();
        DeleteSystemShutdownLog();
        _lastLaunchEnvironmentVariables = environmentVariables;
        _lastLaunchAppExecutablePathOverride = appExecutablePathOverride;

        var appPath = appExecutablePathOverride ?? ResolveAppExePath();
        if (!File.Exists(appPath))
        {
            throw new FileNotFoundException($"Die zu startende Softwareschmiede.App.exe existiert nicht: {appPath}");
        }

        _appLogDirectory = ResolveAppLogDirectory(appPath);
        _appLogSnapshot = AppStartupLogInspector.Snapshot(_appLogDirectory);

        var startInfo = new ProcessStartInfo
        {
            FileName = appPath,
            UseShellExecute = false
        };
        startInfo.Environment["SOFTWARESCHMIEDE_TEST_DB_PATH"] = _testDbPath;
        if (environmentVariables is not null)
        {
            foreach (var (name, value) in environmentVariables)
            {
                if (value is null)
                    startInfo.Environment.Remove(name);
                else
                    startInfo.Environment[name] = value;
            }
        }

        // Testisolation: Unit-Tests des Kopierprozessors setzen die Warte-PID zeitweise
        // prozessweit auf den Testhost. Ohne dieses Entfernen könnte ein parallel gestarteter
        // E2E-App-Prozess die Variable erben und bis zu 60s auf das Ende des Testhosts warten.
        // Explizit gesetzte Werte bleiben selbstverständlich erhalten.
        if (environmentVariables is null
            || !environmentVariables.ContainsKey(PendingDatabaseCopyProcessor.RestartWaitPidVariable))
        {
            startInfo.Environment.Remove(PendingDatabaseCopyProcessor.RestartWaitPidVariable);
        }

        _automation = new UIA3Automation();
        _application = FlaUI.Core.Application.Launch(startInfo);
        _application.WaitWhileMainHandleIsMissing(Long);

        if (_application.HasExited || _application.MainWindowHandle == IntPtr.Zero)
        {
            var startupException = CheckAppStartupException();
            if (startupException is not null)
            {
                throw new InvalidOperationException(
                    $"Die Anwendung wurde gestartet, aber das Hauptfenster ist nicht verfügbar. Log-Auszug:{Environment.NewLine}{startupException}");
            }

            throw new InvalidOperationException(
                "Die Anwendung wurde gestartet, aber das Hauptfenster ist nicht verfügbar (Prozess bereits beendet oder hängt). " +
                "Im App-Log wurde keine [ERR]/[FTL]-Zeile gefunden.");
        }

        // Kurz warten, bis WPF-Rendering und EF-Migrationen abgeschlossen sind.
        Thread.Sleep(2000);

        return _application;
    }

    /// <summary>
    /// Startet die Anwendung und gibt das Hauptfenster zurück. Wartet, bis das Hauptfenster sichtbar ist.
    /// </summary>
    /// <returns>Das Hauptfenster der gestarteten Anwendung.</returns>
    protected Window LaunchAppAndGetMainWindow()
    {
        var app = LaunchApp();
        return WaitOnRealMainwindow(app);
    }

    /// <summary>
    /// Startet die Anwendung unter Beibehaltung der bestehenden Testdatenbank neu: Das testeigene
    /// Fenster wird regulär geschlossen, der Prozess-Exit abgewartet, die UI-Automation-Handles neu
    /// aufgebaut und die App mit denselben prozessbezogenen Umgebungsvariablen wie beim letzten
    /// <see cref="LaunchApp"/>-Aufruf erneut gestartet (<c>ensureDatabaseDeleted: false</c>).
    /// Gespeicherte Settings bleiben erhalten; es werden weder fremde Prozesse berührt noch
    /// Build-Artefakte wie <c>version.json</c> verändert.
    /// </summary>
    /// <param name="environmentVariables">
    /// Optionale neue Umgebungsvariablen für den Neustart. Bei <c>null</c> werden die Variablen des
    /// letzten <see cref="LaunchApp"/>-Aufrufs wiederverwendet.
    /// </param>
    /// <returns>Das Hauptfenster der neu gestarteten Anwendung.</returns>
    /// <exception cref="TimeoutException">Der zu schließende Testprozess ist nicht rechtzeitig beendet worden.</exception>
    protected Window RestartAppPreservingDatabase(IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        var processId = _application?.ProcessId
            ?? throw new InvalidOperationException("RestartAppPreservingDatabase erfordert einen zuvor per LaunchApp gestarteten Prozess.");

        // Nur das testeigene Fenster normal schließen; kein Kill, keine fremden Prozesse.
        _application!.Close();
        WaitForProcessExitOrThrow(processId, TimeSpan.FromSeconds(30));

        _automation?.Dispose();
        _automation = null;
        _application = null;

        LaunchApp(
            ensureDatabaseDeleted: false,
            environmentVariables ?? _lastLaunchEnvironmentVariables,
            _lastLaunchAppExecutablePathOverride);
        return WaitOnRealMainwindow(FlaUiApp);
    }

    /// <summary>
    /// Liefert das Hauptfenster der Anwendung und wiederholt die Abfrage, solange
    /// <c>GetMainWindow</c> ein fremdes Top-Level-Fenster desselben Prozesses zurückgibt.
    /// WPF-Popup-Roots (z. B. ein ToolTip über dem Update-Button, auf dem der Mauszeiger
    /// nach einem echten Klick liegen bleibt) sind unowned Top-Level-Fenster und können
    /// die <c>Process.MainWindowHandle</c>-Heuristik kurzzeitig gewinnen - sie verschwinden
    /// nach wenigen Sekunden von selbst. Erkannt werden sie am fehlenden Fenstertitel.
    /// </summary>
    /// <param name="app">Der gestartete Anwendungsprozess.</param>
    /// <returns>Das echte Hauptfenster (Titel beginnt mit "Softwareschmiede").</returns>
    /// <exception cref="TimeoutException">Innerhalb von <see cref="Long"/> kam nur ein fremdes Fenster.</exception>
    protected Window WaitOnRealMainwindow(FlaUI.Core.Application app)
    {
        var deadline = DateTime.UtcNow + Long;
        var seen = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                // Nicht GetMainWindow/MainWindowHandle: WPF-Popup-Roots (z. B. ein ToolTip
                // über dem Update-Button, auf dem der Mauszeiger nach einem echten Klick
                // liegen bleibt) sind unowned Top-Level-Fenster und können die Heuristik
                // gewinnen. Stattdessen alle Top-Level-Fenster des Prozesses enumerieren
                // und anhand des Titels wählen.
                // Kein GetAllTopLevelWindows/desktopweite UIA-Enumeration: Jede Desktop-Traversierung
                // fragt alle Top-Level-Fenster aller Prozesse ab und kann an einem nicht antwortenden
                // Fremd-Provider die volle UIA-Timeout-Zeit hängen (gemessen: ~80s pro Aufruf).
                var window = ProcessWindowEnumeration.TopLevelWindowsAndTitles(app.ProcessId);
                seen = string.Join(" | ", window.Select(f => $"'{f.Title}'"));
                var mainHandle = window.FirstOrDefault(
                    f => f.Title.StartsWith("Softwareschmiede", StringComparison.Ordinal)).Hwnd;
                if (mainHandle != IntPtr.Zero)
                {
                    // Auf einem belegten Desktop (maximierte Fremdfenster über der Kaskaden-
                    // Position des Testfensters) landen echte Mausklicks sonst auf dem
                    // verdeckenden Fenster; die Topmost-Band liegt über allen normalen
                    // Fenstern und wird mit dem Schließen der Testanwendung aufgehoben.
                    ProcessWindowEnumeration.MakeTopmost(mainHandle);
                    var mainWindow = Automation.FromHandle(mainHandle)?.AsWindow();
                    if (mainWindow is not null)
                        return mainWindow;
                }
            }
            catch (FlaUI.Core.Exceptions.FlaUIException)
            {
                // Fenster können zwischen Enumeration und Element-Erzeugung verschwinden.
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // UIA-Provider eines enumerierten Fensters transient nicht erreichbar
                // (z. B. hängender Fremdprozess) - nächster Schleifendurchlauf versucht erneut.
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Das Hauptfenster der Testanwendung wurde nicht gefunden (Top-Level-Fenster: {seen}).");
    }

    /// <summary>
    /// Deklariert den effektiven Datenbankpfad für Läufe ohne <c>SOFTWARESCHMIEDE_TEST_DB_PATH</c>-Override:
    /// In Szenarien, in denen der Datenbankpfad über die Bootstrap-Konfiguration gesteuert wird
    /// (Datenbankpfad-Wechsel-E2E), zeigt <see cref="TestDbPath"/> auf den jeweils wirksamen Pfad,
    /// damit Hilfsmethoden wie <see cref="OpenTestDbContext"/> und die Log-Pfad-Auflösung konsistent bleiben.
    /// </summary>
    /// <param name="effectiveTestDbPath">Der aktuell wirksame Datenbankpfad des laufenden Test-App-Prozesses.</param>
    protected void UseEffectiveTestDbPath(string effectiveTestDbPath)
    {
        _testDbPath = effectiveTestDbPath;
    }

    /// <summary>
    /// Hängt den Test nach einem Selbst-Neustart der Anwendung an die neu gestartete Instanz:
    /// Wartet auf die vom bisherigen Prozess vor seinem Ende geschriebene erkennbare Logzeile
    /// (<c>Selbst-Neustart: neue Instanz gestartet (PID …)</c>), liest die Kind-PID daraus und
    /// attacht per FlaUI auf diesen Prozess. Danach wird — wie beim regulären Start — auf das
    /// echte Hauptfenster gewartet. Der bisherige <see cref="FlaUiApp"/>-Handle wird durch den
    /// der neuen Instanz ersetzt, sodass <see cref="Dispose"/> die neue Instanz aufräumt.
    /// </summary>
    /// <param name="timeout">Maximale Wartezeit auf die Neustart-Logzeile. Standard: <see cref="Long"/>.</param>
    /// <returns>Das Hauptfenster der neu gestarteten Instanz.</returns>
    /// <exception cref="TimeoutException">Wird geworfen, wenn keine Neustart-Logzeile erscheint oder der Kindprozess nicht erreichbar ist.</exception>
    protected Window AttachToRestartedApp(TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? Long;
        var deadline = DateTime.UtcNow + effectiveTimeout;
        var logContent = string.Empty;

        while (DateTime.UtcNow < deadline)
        {
            logContent = GetLatestAppLogContent();

            // Letzte (neueste) Neustart-Logzeile verwenden: Bei mehreren aufeinanderfolgenden
            // Selbst-Neustarts sammeln sich die Zeilen im Log an. Zusätzlich wird eine Zeile
            // ignoriert, deren PID die der aktuell angebundenen Instanz ist — das ist der
            // Neustart, durch den genau diese Instanz entstanden ist: Ohne den Ausschluss
            // gewänne die sofort erste Poll-Iteration eine veraltete Zeile (der neue Neustart
            // wird erst nach dem Bestätigungs-Klick ausgelöst) und attachte auf die sterbende
            // Vorgängerinstanz.
            var currentPid = _application?.ProcessId;
            var matches = System.Text.RegularExpressions.Regex.Matches(
                logContent,
                @"Selbst-Neustart: neue Instanz gestartet \(PID (\d+)\)")
                .Where(m => !int.TryParse(m.Groups[1].Value, out var pid) || pid != currentPid)
                .ToArray();
            var match = matches.Length > 0 ? matches[matches.Length - 1] : System.Text.RegularExpressions.Match.Empty;
            if (match.Success && int.TryParse(match.Groups[1].Value, out var childPid))
            {
                try
                {
                    var process = Process.GetProcessById(childPid);

                    // Der bisherige Prozess hat sich bereits selbst beendet (Shutdown nach dem
                    // Kindstart) — nur die FlaUI-Verwaltungsstrukturen umbauen, kein Close/Kill.
                    _application = FlaUI.Core.Application.Attach(process);
                    _application.WaitWhileMainHandleIsMissing(Long);
                    return WaitOnRealMainwindow(_application);
                }
                catch (ArgumentException)
                {
                    // Kindprozess noch nicht im Prozessverzeichnis sichtbar — weiter pollen.
                }
            }

            Thread.Sleep(250);
        }

        throw new TimeoutException(
            $"Es erschien innerhalb von {effectiveTimeout.TotalSeconds}s keine Selbst-Neustart-Logzeile mit erreichbarem Kindprozess. Log-Neuinhalt: {logContent}");
    }

    /// <summary>
    /// Schließt die per <see cref="AttachToRestartedApp"/> angebundene neu gestartete Instanz und
    /// wartet auf deren Prozessende. Läuft das reguläre Schließen in einen Timeout, wird
    /// ausschließlich diese eine, dem Test eindeutig zugeordnete PID gekillt — dokumentierte
    /// Ausnahme der Selbsthosting-Regel: Der Prozess wurde vom Test selbst (über den Selbst-Neustart
    /// der Test-App aus dem Build-Ausgabeverzeichnis) erzeugt und kann nicht die hostende
    /// Desktop-Installation sein.
    /// </summary>
    protected void CloseRestartedAppAndWait()
    {
        var processId = _application?.ProcessId;
        if (processId is null)
            return;

        try { _application!.Close(); }
        catch (Exception ex) { Debug.WriteLine($"CloseRestartedAppAndWait: Fehler beim Schließen: {ex}"); }

        try
        {
            using var process = Process.GetProcessById(processId.Value);
            if (!process.WaitForExit((int)TimeSpan.FromSeconds(30).TotalMilliseconds))
            {
                process.Kill();
                process.WaitForExit((int)TimeSpan.FromSeconds(10).TotalMilliseconds);
            }
        }
        catch (ArgumentException)
        {
            // Prozess bereits beendet.
        }
        catch (InvalidOperationException)
        {
            // Prozess bereits beendet/zugeordnet.
        }

        _application = null;
    }

    private static void WaitForProcessExitOrThrow(int processId, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                throw new TimeoutException(
                    $"Der Test-App-Prozess {processId} wurde nach dem regulären Schließen nicht innerhalb von {timeout.TotalSeconds}s beendet. Der Prozess bleibt unberührt.");
            }
        }
        catch (ArgumentException)
        {
            // Prozess ist bereits beendet.
        }
    }

    /// <summary>
    /// Öffnet einen <see cref="SoftwareschmiedeDbContext"/> gegen die SQLite-Testdatenbank des laufenden
    /// App-Prozesses (<see cref="TestDbPath"/>). Für Testvorbedingungen, die über die UI nicht abbildbar sind.
    /// </summary>
    protected SoftwareschmiedeDbContext OpenTestDbContext()
    {
        var options = new DbContextOptionsBuilder<SoftwareschmiedeDbContext>()
            .UseSqlite($"Data Source={_testDbPath}")
            .Options;
        return new SoftwareschmiedeDbContext(options);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        var processId = _application?.ProcessId;

        try { _application?.Close(); }
        catch (Exception ex) { Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Schließen der Anwendung: {ex}"); }

        try { _application?.WaitWhileMainHandleIsMissing(TimeSpan.FromSeconds(5)); }
        catch (Exception ex) { Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Warten auf das Schließen des Hauptfensters: {ex}"); }

        WaitForProcessExit(processId);

        _automation?.Dispose();

        try { DeleteTestDatabase(); }
        catch (Exception ex) { Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Löschen der Testdatenbank: {ex}"); }

        try { DeleteProcessStartLog(); }
        catch (Exception ex) { Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Löschen der Prozessstart-Logdatei: {ex}"); }

        // Credential-Store-Zustand aus dem OS-weiten Windows-Credential-Store wiederherstellen,
        // damit produktive Werte durch den Testlauf nicht verloren gehen oder zwischen E2E-Tests leaken.
        try { _credentialSnapshot.Restore(); }
        catch (Exception ex) { Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Wiederherstellen des Credential-Store-Zustands: {ex}"); }
    }

    /// <summary>
    /// Bestätigt für E2E-Erfolgsszenarien explizit, dass das LocalDirectoryPlugin im Quellverzeichnis git init ausführen darf.
    /// </summary>
    protected static void ConfirmLocalDirectoryGitInitInSourceDirectory()
        => new WindowsCredentialStore().SetCredential("LocalDirectoryPlugin.ConfirmGitInitInSourceDirectory", "true");

    /// <summary>Setzt den Workspace-Modus des LocalDirectoryPlugins für E2E-Tests.</summary>
    protected static void SetLocalDirectoryWorkspaceMode(string workspaceMode)
        => new WindowsCredentialStore().SetCredential("LocalDirectoryPlugin.WorkspaceMode", workspaceMode);
    /// <summary>
    /// Wechselt die Ansicht innerhalb der Aufgabenansicht, z. B. von "Info" zu "Protokoll" oder "CLI".
    /// </summary>
    /// <param name="mainWindow"></param>
    /// <param name="viewButtonName"></param>
    protected void SwitchWorkitemsview(Window mainWindow, string viewButtonName)
    {
        var infoButton = WaitForElement(mainWindow, cf => cf.ByName(viewButtonName), Short);
        infoButton.AsButton().ClickInForeground();
    }

    /// <summary>
    /// Wartet, bis ein Element im Teilbaum von <paramref name="parent"/> gefunden wird.
    /// Wirft <see cref="TimeoutException"/>, wenn das Element nicht innerhalb von <paramref name="timeout"/> erscheint.
    /// </summary>
    /// <remarks>
    /// Als Fail-Fast-Diagnose wird bei jeder Polling-Iteration zusätzlich nach einem Fehlerbanner
    /// ("ErrorMessage") gesucht: Tests, die auf ein *anderes* Element warten, sollen sofort mit einer
    /// aussagekräftigen Meldung abbrechen, statt erst nach Ablauf des vollen Timeouts. Da die Suche nach
    /// <paramref name="conditionFunc"/> und die Suche nach "ErrorMessage" zwei separate, nicht-atomare
    /// UI-Automation-Aufrufe sind, kann es vorkommen, dass der erste Aufruf ein gerade erst erscheinendes
    /// Element knapp verpasst, während der zweite (Millisekunden später) es bereits findet. Für Aufrufer,
    /// deren <paramref name="conditionFunc"/> selbst auf "ErrorMessage" zielt (z. B. Fehlerfall-Tests, die
    /// genau dieses Element als Erfolgskriterium erwarten), würde das fälschlich als Abbruchgrund statt als
    /// gefundenes Zielelement gewertet. Deshalb wird die Zielsuche unmittelbar vor dem Werfen der Exception
    /// erneut versucht: Ist "ErrorMessage" tatsächlich das gesuchte Zielelement, ist es zu diesem Zeitpunkt
    /// im Automation-Baum bereits vorhanden (der Fehlerbanner-Check hat es ja soeben gefunden) und die
    /// erneute Zielsuche liefert es als regulären Treffer zurück. Zielt <paramref name="conditionFunc"/> auf
    /// ein anderes Element, bleibt die erneute Suche erfolglos und die Fail-Fast-Diagnose greift wie bisher.
    /// </remarks>
    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="conditionFunc">Die Suchbedingung.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Das gefundene Element.</returns>
    protected static AutomationElement WaitForElement(
        AutomationElement parent,
        Func<ConditionFactory, ConditionBase> conditionFunc,
        TimeSpan timeout)
        => ElementWaitHelper.WaitForElement(parent, conditionFunc, timeout);

    /// <summary>
    /// Liest den <c>HelpText</c> eines Elements aus; fällt auf <c>Name</c> zurück, wenn <c>HelpText</c>
    /// leer ist oder von der zugrunde liegenden Automatisierung nicht unterstützt wird.
    /// </summary>
    /// <param name="element">Das auszulesende Element.</param>
    /// <returns>Der HelpText, oder falls leer, der Name des Elements.</returns>
    protected static string GetHelpTextOrName(AutomationElement element)
        => ElementWaitHelper.GetHelpTextOrName(element);

    /// <summary>
    /// Wartet, bis ein Top-Level-Fenster mit dem angegebenen Titel auf dem Desktop erscheint.
    /// </summary>
    /// <remarks>
    /// Filtert zusätzlich auf <see cref="FlaUI.Core.Definitions.ControlType.Window"/>: Ohne diesen Filter kann
    /// die Teilbaum-Suche von <c>Automation.GetDesktop()</c> nach reinem Namen ein anderes, bereits vorhandenes
    /// Element mit demselben AutomationProperties.Name im Baum treffen (z. B. eine gleichnamige RibbonGroup
    /// in einer bereits offenen Ansicht), statt auf das tatsächliche Fenster zu warten. Das wäre eine latente
    /// Race Condition, sobald sich das Timing bis zur tatsächlichen Fenster-Erstellung leicht verschiebt, und
    /// ist bereits das etablierte Muster in mehreren anderen E2E-Tests (z. B. E2E_PluginAktivierung.cs).
    /// </remarks>
    protected AutomationElement WaitForWindow(string title, TimeSpan timeout)
        => ElementWaitHelper.WaitForTitledWindow(Automation.GetDesktop(), title, timeout);

    /// <summary>Navigiert zur Projektliste.</summary>
    protected void NavigateToProjects(AutomationElement mainWindow)
    {
        WaitForNavigationButton(mainWindow, ProjectsButtonNames, Short).AsButton().ClickInForeground();
    }
    /// <summary>
    /// Navigiert von der Projekt-Kachel zurück zur Projektliste. Wird benötigt, wenn ein Test nach dem Öffnen eines Projekts wieder zur Projektliste zurückkehren muss.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    protected void NavigateBackFromProjectCardToProjectsList(AutomationElement mainWindow)
    {
        var button = WaitForElement(mainWindow, cf => cf.ByName("Back"), Short);
        button.AsButton().ClickInForeground();
    }
    /// <summary>
    /// Navigiert von einer geöffneten Aufgabendetailansicht zurück zur Projektdetailansicht.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster mit geöffneter Aufgabe.</param>
    protected void NavigateBackFromTaskToProject(Window mainWindow)
    {
        var button = WaitForElement(mainWindow, cf => cf.ByName("Back"), Short);
        button.AsButton().ClickInForeground();
    }

    /// <summary>
    /// Navigiert vom Dashboard zurück zur Projektliste. Wird benötigt, wenn ein Test nach dem Öffnen des Dashboards wieder zur Projektliste zurückkehren muss. 
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    protected void NavigateBackToDashboard(AutomationElement mainWindow)
    {
        var dashboardButton = WaitForElement(mainWindow, cf => cf.ByName("Dashboard"), Short);
        dashboardButton.AsButton().ClickInForeground();
    }

    /// <summary>Navigiert zur Einstellungsseite und wartet, bis die Einstellungen-Tabs geladen sind.</summary>
    protected void NavigateToSettings(AutomationElement mainWindow)
    {
        var deadline = DateTime.UtcNow + Long;
        while (DateTime.UtcNow < deadline)
        {
            mainWindow.Focus();

            var button = FindNavigationButton(mainWindow, SettingsButtonNames);
            if (button is not null)
                button.AsButton().ClickInForeground();

            var settingsTab = mainWindow.FindFirstDescendant(cf => cf.ByName("Plugins"));
            if (settingsTab is not null)
                return;

            Thread.Sleep(300);
        }

        WaitForElement(mainWindow, cf => cf.ByName("Plugins"), Short);
    }

    private static AutomationElement WaitForNavigationButton(
        AutomationElement mainWindow,
        IReadOnlyList<string> name,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var button = FindNavigationButton(mainWindow, name);
            if (button is not null)
                return button;

            Thread.Sleep(200);
        }

        throw new TimeoutException($"Navigations-Button wurde nicht innerhalb von {timeout.TotalSeconds}s gefunden. Gesucht: {string.Join(", ", name)}");
    }

    private static AutomationElement? FindNavigationButton(AutomationElement mainWindow, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            var button = mainWindow.FindFirstDescendant(
                cf => cf.ByName(name).And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button)));
            if (button is not null)
                return button;
        }

        return null;
    }

    /// <summary>
    /// Wartet, bis ein Element im Teilbaum von <paramref name="parent"/> verschwunden ist.
    /// Assertiert anschließend, dass das Element nicht mehr vorhanden ist.
    /// </summary>
    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="conditionFunc">Die Suchbedingung.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    protected static void WaitUntilGone(
        AutomationElement parent,
        Func<ConditionFactory, ConditionBase> conditionFunc,
        TimeSpan timeout)
        => Assert.Null(ElementWaitHelper.PollUntilGone(parent, conditionFunc, timeout));

    /// <summary>
    /// Legt ein neues Projekt an und speichert es. Nach dem Speichern navigiert das ViewModel automatisch
    /// zurück. Delegiert an <see cref="Views.ProjectListView.CreateProject"/> (siehe
    /// <see cref="Views.BaseWindowView"/> für die Begründung dieser Komposition statt eigener
    /// Klick-/Warte-Logik).
    /// </summary>
    protected void CreateProject(AutomationElement mainWindow, string name)
        => new Softwareschmiede.Tests.E2E.Views.ProjectListView((Window)mainWindow).CreateProject(name);

    /// <summary>
    /// Öffnet ein Projekt aus der Liste anhand seines Namens. Delegiert an
    /// <see cref="Views.ProjectListView.OpenProject"/>.
    /// </summary>
    protected void OpenProject(AutomationElement mainWindow, string name)
        => new Softwareschmiede.Tests.E2E.Views.ProjectListView((Window)mainWindow).OpenProject(name);

    /// <summary>Legt ein neues Projekt an, speichert es und öffnet es wieder.</summary>
    protected void CreateAndOpenProject(AutomationElement mainWindow, string name)
    {
        CreateProject(mainWindow, name);
        OpenProject(mainWindow, name);
    }

    /// <summary>
    /// Startet die Anwendung, wartet auf das Hauptfenster und navigiert zur Projektliste.
    /// Ist <paramref name="projectName"/> angegeben, wird zusätzlich ein Projekt mit diesem Namen
    /// angelegt und geöffnet.
    /// </summary>
    protected AutomationElement StartAndNavigateToProjects(string? projectName = null)
    {
        var app = LaunchApp();
        var mainWindow = WaitOnRealMainwindow(app);
        NavigateToProjects(mainWindow);

        if (projectName is not null)
            CreateAndOpenProject(mainWindow, projectName);

        return mainWindow;
    }
    /// <summary>
    /// Navigiert in einer bereits gestarteten Anwendung zur Projektliste, erstellt ein Projekt und öffnet es.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    /// <param name="projectName">Der Name des Projekts, das erstellt und geöffnet werden soll.</param>
    /// <returns>Das Hauptfenster der Anwendung mit geöffneter Projektdetailansicht.</returns>
    protected AutomationElement NavigateToProjectsAndCreateProject(Window mainWindow, string projectName)
    {
        NavigateToProjects(mainWindow);
        CreateAndOpenProject(mainWindow, projectName);

        return mainWindow;
    }

    /// <summary>
    /// Wählt einen Eintrag in einer ComboBox per Klick auf das ComboBoxItem aus (robuster als
    /// FlaUI's <c>Select(string)</c>, das bei manchen TwoWay-Bindings das Binding nicht zuverlässig aktualisiert).
    /// </summary>
    protected static void SelectComboBoxItemByClick(AutomationElement comboBoxElement, string itemText, TimeSpan timeout)
        => ElementWaitHelper.SelectComboBoxItemByClick(comboBoxElement, itemText, timeout);

    /// <summary>Wartet, bis eine ComboBox den erwarteten selektierten Eintrag anzeigt.</summary>
    protected static void WaitForSelectedComboBoxItem(AutomationElement comboBoxElement, string expectedItemText, TimeSpan timeout)
        => ElementWaitHelper.WaitForSelectedComboBoxItem(comboBoxElement, expectedItemText, timeout);

    /// <summary>
    /// Erstellt ein temporäres lokales Quellverzeichnis mit einem Unterordner (simuliertes Repository)
    /// für Tests des LocalDirectoryPlugin. Gibt den Pfad des Quellverzeichnisses zurück.
    /// </summary>
    protected string CreateLocalSourceDirectory(string repositoryFolderName, bool initializeGitRepository = true)
    {
        var sourceDirectory = Path.Combine(
            Path.GetTempPath(),
            $"softwareschmiede_e2e_source_{Guid.NewGuid():N}");
        var repositoryPath = Path.Combine(sourceDirectory, repositoryFolderName);
        Directory.CreateDirectory(repositoryPath);
        File.WriteAllText(Path.Combine(repositoryPath, "readme.txt"), "E2E-Testdatei");

        if (initializeGitRepository)
        {
            InitializeGitRepository(repositoryPath);
        }

        return sourceDirectory;
    }

    private static void InitializeGitRepository(string repositoryPath)
    {
        RunGitCommand(repositoryPath, "init");
        RunGitCommand(repositoryPath, "config", "user.name", "Softwareschmiede E2E");
        RunGitCommand(repositoryPath, "config", "user.email", "e2e@softwareschmiede.local");
        RunGitCommand(repositoryPath, "add", ".");
        RunGitCommand(repositoryPath, "commit", "-m", "Initial E2E repository snapshot");
    }

    private static void RunGitCommand(string workingDirectory, params string[] arguments)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Git-Testrepository konnte nicht vorbereitet werden: git {string.Join(' ', arguments)} in '{workingDirectory}' " +
                $"endete mit Exit-Code {process.ExitCode}.{Environment.NewLine}{stdout}{stderr}");
        }
    }

    /// <summary>
    /// Prüft, ob <paramref name="branchName"/> im lokalen Git-Repository unter <paramref name="repositoryPath"/>
    /// als lokaler Branch existiert (via <c>git branch --list</c>).
    /// </summary>
    protected static bool GitBranchExistsLocally(string repositoryPath, string branchName)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = repositoryPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        process.StartInfo.ArgumentList.Add("branch");
        process.StartInfo.ArgumentList.Add("--list");
        process.StartInfo.ArgumentList.Add(branchName);

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();

        return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout);
    }

    /// <summary>
    /// Ermittelt den Namen des aktuell in <paramref name="repositoryPath"/> ausgecheckten Branches
    /// (via <c>git rev-parse --abbrev-ref HEAD</c>). Anders als <see cref="GitBranchExistsLocally"/>, das nur
    /// die reine Existenz eines Branch-Refs prüft, verifiziert dies, dass HEAD tatsächlich auf den Branch zeigt.
    /// </summary>
    protected static string GitCurrentBranch(string repositoryPath)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = repositoryPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        process.StartInfo.ArgumentList.Add("rev-parse");
        process.StartInfo.ArgumentList.Add("--abbrev-ref");
        process.StartInfo.ArgumentList.Add("HEAD");

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git rev-parse --abbrev-ref HEAD in '{repositoryPath}' endete mit Exit-Code {process.ExitCode}.{Environment.NewLine}{stderr}");
        }

        return stdout.Trim();
    }

    /// <summary>
    /// Löst den tatsächlichen Repository-Pfad unter <paramref name="repoMainPath"/> auf: Legt
    /// <c>LocalDirectoryPlugin</c> im InSourceDirectory-Modus dort nur die Pointer-Datei
    /// <c>.softwareschmiede-local-workspace</c> ab (statt tatsächlich zu klonen), wird deren Inhalt (das
    /// tatsächliche Quellverzeichnis) zurückgegeben; andernfalls wird <paramref name="repoMainPath"/> selbst
    /// zurückgegeben.
    /// </summary>
    protected static string ResolveLocalWorkspacePointerPath(string repoMainPath)
    {
        var pointerPath = Path.Combine(repoMainPath, ".softwareschmiede-local-workspace");
        return File.Exists(pointerPath) ? File.ReadAllText(pointerPath).Trim() : repoMainPath;
    }

    /// <summary>
    /// Öffnet die Einstellungsseite, wählt das LocalDirectoryPlugin als SCM-Plugin, setzt WorkspaceMode
    /// auf InSourceDirectory (Standard) oder SeparateWorkingDirectory, trägt das Quellverzeichnis ein
    /// und speichert. Navigiert anschließend zurück zum Dashboard.
    /// SeparateWorkingDirectory wird benötigt, wenn mehrere Aufgaben dasselbe Quellverzeichnis nutzen,
    /// da InSourceDirectory nach dem ersten Lauf uncommitted changes im Quellverzeichnis hinterlassen kann.
    /// </summary>
    protected void ConfigureLocalDirectoryPlugin(AutomationElement mainWindow, string sourceDirectory, bool useInSourceDirectoryMode = true)
    {
        NavigateToSettings(mainWindow);

        var pluginsTab = WaitForElement(mainWindow, cf => cf.ByName("Plugins"), Short);
        pluginsTab.ClickInForeground();

        // Klickt gezielt auf das Namens-Label (nicht die Aktivierungs-CheckBox selbst), damit nur
        // der Listeneintrag ausgewählt wird, ohne den Aktivierungsstatus des Plugins zu verändern.
        var localDirectoryPluginEntry = WaitForElement(mainWindow, cf => cf.ByName("LocalDirectoryPlugin.Entry"), Short);
        localDirectoryPluginEntry.ClickInForeground();

        var workspaceModeBox = WaitForElement(mainWindow, cf => cf.ByName("WorkspaceMode"), Short);
        var workspaceMode = useInSourceDirectoryMode ? "InSourceDirectory" : "SeparateWorkingDirectory";
        SelectComboBoxItemByClick(workspaceModeBox, workspaceMode, Short);

        var sourceDirectoryBox = WaitForElement(mainWindow, cf => cf.ByName("SourceDirectory"), Short);
        sourceDirectoryBox.AsTextBox().Text = sourceDirectory;

        var saveButton = WaitForElement(mainWindow, cf => cf.ByName("Save"), Short);
        saveButton.AsButton().ClickInForeground();

        WaitForElement(mainWindow, cf => cf.ByName("Einstellungen gespeichert."), Short);

        var dashboardButton = WaitForElement(mainWindow, cf => cf.ByName("Dashboard"), Short);
        dashboardButton.AsButton().ClickInForeground();
    }

    /// <summary>
    /// Öffnet den Repository-Zuweisungs-Dialog, wählt das erste Repository aus der Liste
    /// (LocalDirectoryPlugin ist im Test-Modus das einzige verfügbare SCM-Plugin) und bestätigt die Zuweisung.
    /// </summary>
    protected void AssignLocalDirectoryRepository(AutomationElement mainWindow)
    {
        var assignButton = WaitForElement(mainWindow, cf => cf.ByName("Assign"), Short);
        assignButton.AsButton().ClickInForeground();

        var dialog = WaitForWindow("Repository zuweisen", Short);

        AutomationElement[] items = [];
        var deadline = DateTime.UtcNow + Short;
        while (DateTime.UtcNow < deadline)
        {
            var listBox = dialog.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.List));
            if (listBox is not null)
            {
                items = listBox.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem));
                if (items.Length > 0)
                    break;
            }
            Thread.Sleep(200);
        }

        if (items.Length == 0)
            throw new TimeoutException("Repository-Liste im Zuweisungsdialog enthielt kein Element innerhalb des Timeouts.");

        items[0].ClickInForeground();

        var assignConfirmButton = WaitForElement(dialog, cf => cf.ByName("Assign"), Short);
        assignConfirmButton.AsButton().ClickInForeground();
    }

    /// <summary>
    /// Öffnet den Repository-Zuweisungs-Dialog über den "Zuweisen"-Button und wartet, bis das
    /// Dialogfenster erscheint.
    /// </summary>
    protected AutomationElement OpenRepositoryAssignDialog(AutomationElement mainWindow)
    {
        var assignButton = WaitForElement(mainWindow, cf => cf.ByName("Assign"), Short);
        assignButton.AsButton().ClickInForeground();
        return WaitForWindow("Repository zuweisen", Short);
    }

    /// <summary>
    /// Wartet, bis die Repository-Liste im Zuweisungsdialog mindestens ein Element enthält, und
    /// gibt das erste Listenelement zurück.
    /// </summary>
    protected static AutomationElement WaitForFirstRepositoryItem(AutomationElement dialog)
    {
        AutomationElement[] items = [];
        var deadline = DateTime.UtcNow + Short;
        while (DateTime.UtcNow < deadline)
        {
            var listBox = dialog.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.List));
            if (listBox is not null)
            {
                items = listBox.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem));
                if (items.Length > 0)
                    return items[0];
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException("Repository-Liste im Zuweisungsdialog enthielt kein Element innerhalb des Timeouts.");
    }

    /// <summary>
    /// Startet die Anwendung, konfiguriert das LocalDirectoryPlugin mit einem neu erstellten lokalen
    /// Quellverzeichnis, legt ein Projekt an, öffnet es, weist das Repository zu und erstellt eine
    /// neue Aufgabe. Gibt das Hauptfenster zurück, in dem die Aufgabe im Edit-Panel (Status "Neu")
    /// bereit zum Starten ist.
    /// </summary>
    protected AutomationElement SetupProjectWithNewWorkItem(
        Window mainWindow,
        string repositoryFolderName,
        string projectName,
        bool useInSourceDirectoryMode = true,
        bool initializeSourceGitRepository = true)
    {
        return SetupProjectWithNewWorkItemForStartedApp(mainWindow, repositoryFolderName, projectName, useInSourceDirectoryMode, initializeSourceGitRepository);
    }
    /// <summary>
    /// Konfiguriert das LocalDirectoryPlugin mit einem neu erstellten lokalen Quellverzeichnis, legt ein Projekt an, öffnet es, weist das Repository zu und erstellt eine neue Aufgabe. Gibt das Hauptfenster zurück, in dem die Aufgabe im Edit-Panel (Status "Neu") bereit zum Starten ist.
    /// Im Gegensatz zu <see cref="SetupProjectWithNewWorkItem"/> startet diese Überladung keine neue Anwendung, sondern nutzt ein bereits laufendes Hauptfenster - für Testphasen, die als weiterer Schritt in einem gemeinsamen App-Lifecycle laufen.
    /// </summary>
    /// <param name="mainWindow">Das bereits laufende Hauptfenster, in dem Projekt und Aufgabe angelegt werden.</param>
    /// <param name="repositoryFolderName">Name des lokalen Quellverzeichnisses/Repositorys, das angelegt wird.</param>
    /// <param name="projectName">Name des anzulegenden Projekts.</param>
    /// <param name="useInSourceDirectoryMode">Ob das LocalDirectoryPlugin im In-Source-Directory-Modus konfiguriert wird.</param>
    /// <param name="initializeSourceGitRepository">Ob im lokalen Quellverzeichnis ein Git-Repository initialisiert wird.</param>
    /// <returns>Das Hauptfenster mit der neu angelegten Aufgabe im Edit-Panel.</returns>
    protected AutomationElement SetupProjectWithNewWorkItemForStartedApp(
        Window mainWindow,
        string repositoryFolderName,
        string projectName,
        bool useInSourceDirectoryMode = true,
        bool initializeSourceGitRepository = true)
    {
        var sourceDirectory = CreateLocalSourceDirectory(repositoryFolderName, initializeSourceGitRepository);

        ConfigureLocalDirectoryPlugin(mainWindow, sourceDirectory, useInSourceDirectoryMode);

        NavigateToProjects(mainWindow);
        CreateAndOpenProject(mainWindow, projectName);

        AssignLocalDirectoryRepository(mainWindow);

        NewWorkItemCreate(mainWindow);

        return mainWindow;
    }


    /// <summary>
    /// Überspringt den aufrufenden Test (via <c>Assert.SkipWhen</c>), wenn die Umgebungsvariable
    /// <c>SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1</c> gesetzt ist (siehe
    /// <see cref="ConPtyEnvironmentProbe"/> und CLAUDE.md, Abschnitt Testing). Betrifft alle Tests,
    /// die über einen CLI-Prozess (ConPTY, z. B. via <see cref="StartAndPluginSelect"/>)
    /// sichtbare Terminal-Ausgabe erwarten - ohne funktionierende Konsolen-Isolation scheitern sie
    /// sonst mit einem nichtssagenden <see cref="TimeoutException"/> statt mit einer erklärenden
    /// Meldung. Muss als erste Zeile des jeweiligen Testkörpers aufgerufen werden, vor jedem
    /// App-Start.
    /// </summary>
    protected static void SkipWhenConPtyNotAvailable()
    {
        Assert.SkipWhen(!ConPtyEnvironmentProbe.IsAvailable, ConPtyEnvironmentProbe.UnavailableReason);
    }

    /// <summary>
    /// Überspringt den aufrufenden Test (via <c>Assert.SkipWhen</c>), wenn die Umgebungsvariable
    /// <c>SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1</c> gesetzt ist (siehe
    /// <see cref="WpfE2EEnvironmentProbe"/>). Betrifft alle Tests, die ein echtes
    /// WPF-Hauptfenster via FlaUI fahren - ohne interaktive Desktop-Session scheitern sie
    /// sonst erst nach dem Fenster-Timeout mit einer nichtssagenden <see cref="TimeoutException"/>.
    /// Dieselbe Prüfung läuft zusätzlich zentral in <see cref="LaunchApp"/>, sodass jeder
    /// App-Start abgedeckt ist; ein direkter Aufruf als erste Zeile des Testkörpers lohnt sich
    /// nur bei teurem Vorab-Setup (z. B. Fixture-Aufbau vor dem ersten App-Start).
    /// </summary>
    protected static void SkipWhenWpfE2ENotAvailable()
    {
        Assert.SkipWhen(!WpfE2EEnvironmentProbe.IsAvailable, WpfE2EEnvironmentProbe.UnavailableReason);
    }

    /// <summary>
    /// Schreibt einen optionalen Nachweis-Screenshot des Elements in das Verzeichnis aus der
    /// Umgebungsvariable <c>SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR</c>. Ohne gesetzte Variable ist
    /// der Aufruf ein No-Op, sodass reguläre Testläufe keine Bilddateien erzeugen.
    /// </summary>
    /// <param name="element">Das zu erfassende UI-Element (z. B. das Hauptfenster).</param>
    /// <param name="fileName">Dateiname des Bildes (Endung bestimmt das Format, z. B. .png).</param>
    protected static void CaptureEvidence(AutomationElement element, string fileName)
    {
        var dir = Environment.GetEnvironmentVariable("SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        Directory.CreateDirectory(dir);
        using var shot = element.Capture();
        shot.Save(Path.Combine(dir, fileName));
    }

    /// <summary>
    /// Klickt den "Starten"-Button und bedient den anschließend erscheinenden Plugin-Auswahl-Dialog:
    /// wählt das angegebene KI-Plugin aus, setzt optional die "UseForProject"-Checkbox
    /// (Projekt-Standard speichern) und bestätigt mit "OK". Delegiert an
    /// <see cref="Views.TaskDetailView.Start"/>.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    /// <param name="pluginName">Der Name des im Dialog auszuwählenden KI-Plugins.</param>
    /// <param name="forProjectUse">Wenn <c>true</c>, wird vor dem Bestätigen die
    /// "UseForProject"-Checkbox gesetzt, damit das gewählte Plugin als Projekt-Standard
    /// gespeichert wird.</param>
    protected void StartAndPluginSelect(AutomationElement mainWindow, string pluginName, bool forProjectUse = false)
        => new Softwareschmiede.Tests.E2E.Views.TaskDetailView((Window)mainWindow).Start(pluginName, forProjectUse);

    /// <summary>Löst den Standardpfad der für E2E-Tests zu startenden App-exe auf.</summary>
    protected static string ResolveAppExePath()
    {
        // Test-only override: erlaubt E2E-Läufe gegen ein App-Build außerhalb des Repo-bin,
        // z. B. wenn das bin-Verzeichnis durch eine laufende (Self-Hosting-)Instanz gesperrt ist.
        var envOverride = Environment.GetEnvironmentVariable("SOFTWARESCHMIEDE_E2E_APP_PATH");
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            var overridePath = Path.GetFullPath(envOverride);
            if (File.Exists(overridePath))
                return overridePath;

            throw new FileNotFoundException(
                $"SOFTWARESCHMIEDE_E2E_APP_PATH zeigt auf eine nicht vorhandene Datei: {overridePath}");
        }

        var baseDir = AppContext.BaseDirectory;

        // TFM aus dem eigenen Ausgabeverzeichnis ableiten (…\bin\<Config>\<tfm>\), damit der
        // gesuchte App-Pfad bei TargetFramework-Updates automatisch mitwandert.
        var tfm = new DirectoryInfo(baseDir.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;
        var targetFramework = tfm.StartsWith("net", StringComparison.OrdinalIgnoreCase)
            ? tfm
            : TargetFramework;

        // Bei Tests läuft das Test-Binary in src\Softwareschmiede.Tests\bin\<Config>\<tfm>\;
        // das App-Binary liegt im selben src-Verzeichnis unter Softwareschmiede.App\bin\<Config>\<tfm>\
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(
                baseDir,
                "..", "..", "..", "..",
                "Softwareschmiede.App", "bin", BuildConfigDebug,
                targetFramework,
                "Softwareschmiede.App.exe")),
            Path.GetFullPath(Path.Combine(
                baseDir,
                "..", "..", "..", "..",
                "Softwareschmiede.App", "bin", BuildConfigRelease,
                targetFramework,
                "Softwareschmiede.App.exe")),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException(
            $"Softwareschmiede.App.exe wurde nicht gefunden. Bitte zuerst das App-Projekt bauen. " +
            $"Gesuchte Pfade:{Environment.NewLine}{string.Join(Environment.NewLine, candidates)}");
    }

    private static string ResolveAppLogDirectory(string appExePath)
        => Path.Combine(Path.GetDirectoryName(appExePath) ?? string.Empty, "logs");

    /// <summary>
    /// Gibt den seit dem in <see cref="LaunchApp"/> gemerkten Offset angehängten Inhalt der neuesten
    /// App-Log-Datei zurück.
    /// </summary>
    /// <returns>Neu angehängter Log-Inhalt, oder ein leerer String, falls kein Log-Verzeichnis bekannt ist oder kein neuer Inhalt vorliegt.</returns>
    protected string GetLatestAppLogContent()
        => _appLogDirectory is null ? string.Empty : AppStartupLogInspector.GetNewEntries(_appLogDirectory, _appLogSnapshot);

    /// <summary>Prüft die seit dem Start neu angehängten Log-Zeilen auf eine Startup-Fehlersignatur.</summary>
    /// <returns>Diagnosetext der Fehlerzeilen, oder <c>null</c>, falls keine Startup-Exception erkannt wurde.</returns>
    protected string? CheckAppStartupException()
        => AppStartupLogInspector.CheckAppStartupException(GetLatestAppLogContent());

    private static void WaitForProcessExit(int? processId)
    {
        if (processId is null)
            return;

        try
        {
            var process = Process.GetProcessById(processId.Value);
            if (!process.WaitForExit((int)TimeSpan.FromSeconds(10).TotalMilliseconds))
            {
                Debug.WriteLine($"WpfTestBase.Dispose: Prozess {processId} ist nach Ablauf des Timeouts weiterhin aktiv.");
            }
        }
        catch (ArgumentException)
        {
            // Prozess ist bereits beendet.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"WpfTestBase.Dispose: Fehler beim Warten auf den vollständigen Prozess-Exit: {ex}");
        }
    }

    /// <summary>
    /// Klickt den "AufgabeNeu"-Button; die App legt die Aufgabe sofort mit Status "Neu" an und
    /// navigiert in die separate <c>TaskDetailView</c>. Wartet auf das "EditTitle"-Feld und gibt es zurück.
    /// </summary>
    protected AutomationElement NewWorkItemCreate(AutomationElement mainWindow)
    {
        var workItemNewButton = WaitForElement(mainWindow, cf => cf.ByName("NewWorkItem"), Short);
        workItemNewButton.AsButton().ClickInForeground();

        return WaitForElement(mainWindow, cf => cf.ByName("EditTitle"), Short);
    }

    /// <summary>
    /// Ersetzt das "EditTitle"-Feld durch <paramref name="title"/> und prüft dessen vollständigen Wert.
    /// Voraussetzung: <c>TaskDetailView</c> im Edit-Modus sichtbar (z. B. nach <see cref="NewWorkItemCreate"/>).
    /// </summary>
    protected void SetWorkItemTitle(AutomationElement mainWindow, string title)
    {
        var titleBox = WaitForElement(mainWindow, cf => cf.ByName("EditTitle"), Short);
        FieldContentReplace(titleBox, title);
    }

    /// <summary>
    /// Klickt den "Speichern"-Button in der <c>TaskDetailView</c> und wartet auf das Wiedererscheinen
    /// von "ProjectName" (Rückkehr zur <c>ProjectDetailView</c>).
    /// </summary>
    protected void SaveWorkItemDetail(AutomationElement mainWindow, bool navigateBackToProject)
    {
        var saveButton = WaitForElement(mainWindow, cf => cf.ByName("Save"), Short);
        saveButton.AsButton().ClickInForeground();
        if (navigateBackToProject)
        {
            NavigateBackFromTaskToProject((Window)mainWindow);
            WaitForElement(mainWindow, cf => cf.ByName("ProjectName"), Medium);
        }
    }

    /// <summary>
    /// Verwirft die Bearbeitung über den "Zurück"-Button in der <c>TaskDetailView</c> und wartet auf
    /// das Wiedererscheinen von "ProjectName" (Rückkehr zur <c>ProjectDetailView</c>). Delegiert an
    /// <see cref="Views.TaskDetailView.GoBack"/>.
    /// </summary>
    protected void WorkItemDetailBack(AutomationElement mainWindow)
        => new Softwareschmiede.Tests.E2E.Views.TaskDetailView((Window)mainWindow).GoBack();

    /// <summary>
    /// Löscht das aktuell in der <c>ProjectDetailView</c> geöffnete Projekt über den "Löschen"-Button
    /// und bestätigt den nativen Win32-Bestätigungsdialog. Für mehrphasige Tests, die nach einer Phase
    /// ihr Projekt aufräumen müssen, bevor die nächste Phase im selben App-Lifecycle beginnt. Delegiert
    /// an <see cref="Views.ProjectDetailView.DeleteProject"/> (das dortige
    /// <see cref="Views.Dialogs.DeleteConfirmationDialogView"/> nutzt die stabilen, sprachunabhängigen
    /// Win32-Dialog-Control-IDs IDYES/IDNO statt der Button-Beschriftung).
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster mit geöffneter <c>ProjectDetailView</c> (Voraussetzung: "AufgabeNeu" sichtbar).</param>
    protected void DeleteCurrentProject(AutomationElement mainWindow)
        => new Softwareschmiede.Tests.E2E.Views.ProjectDetailView((Window)mainWindow).DeleteProject();

    /// <summary>
    /// Löscht die aktuell im Edit-Panel geöffnete Aufgabe über den "Löschen"-Button und bestätigt den
    /// nativen Win32-Bestätigungsdialog. Für mehrphasige Tests, die nach einer Phase ihre Aufgabe
    /// aufräumen müssen, bevor die nächste Phase im selben App-Lifecycle beginnt. Delegiert an
    /// <see cref="Views.TaskDetailView.DeleteTask"/>.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster mit geöffneter Aufgabe (Voraussetzung: "Starten" sichtbar, d. h. kein laufender CLI-Prozess).</param>
    protected void DeleteCurrentTask(AutomationElement mainWindow)
        => new Softwareschmiede.Tests.E2E.Views.TaskDetailView((Window)mainWindow).DeleteTask();

    /// <summary>
    /// Wartet auf die "OpenWorkItemsList" und gibt deren ListItem-Kinder zurück. Delegiert an
    /// <see cref="Views.ProjectDetailView.GetTaskElements"/>.
    /// </summary>
    protected AutomationElement[] OpenWorkItemsItems(AutomationElement mainWindow)
        => new Softwareschmiede.Tests.E2E.Views.ProjectDetailView((Window)mainWindow).GetTaskElements();

    /// <summary>
    /// Öffnet das erste Item aus einer bereits ermittelten Aufgabenliste per Doppelklick, wodurch die
    /// <c>TaskDetailView</c> fensterumfassend erscheint. Für Aufrufer, die <see cref="OpenWorkItemsItems"/>
    /// bereits selbst (z. B. für ein eigenes Assert) abgefragt haben, um eine erneute UI-Automation-Abfrage
    /// derselben Liste zu vermeiden. Voraussetzung: <paramref name="items"/> enthält mindestens ein Element.
    /// </summary>
    /// <param name="items">Die bereits ermittelten Items der "OpenWorkItemsList".</param>
    /// <exception cref="InvalidOperationException">Wird geworfen, wenn <paramref name="items"/> leer ist.</exception>
    protected static void OpenFirstOpenWorkItem(AutomationElement[] items)
    {
        if (items.Length == 0)
            throw new InvalidOperationException(
                "OpenFirstOpenWorkItem wurde mit einer leeren Aufgabenliste aufgerufen. " +
                "Aufrufer müssen zuvor sicherstellen, dass OpenWorkItemsItems mindestens ein Element liefert.");

        items[0].DoubleClickInForeground();
    }

    /// <summary>
    /// Sucht in der Aufgabenliste das ListItem mit dem angegebenen <paramref name="title"/>, öffnet es
    /// per Doppelklick und wartet auf den "Zurück"-Button (Bestätigung, dass die <c>TaskDetailView</c> geladen ist).
    /// </summary>
    protected void OpenWorkItemOutList(AutomationElement mainWindow, string title)
    {
        var listsEntry = WaitForElement(
            mainWindow,
            cf => cf.ByName(title).And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)),
            Medium);
        listsEntry.DoubleClickInForeground();
        WaitForElement(mainWindow, cf => cf.ByName("Back"), Short);
    }

    /// <summary>
    /// Ersetzt und prüft das "ProjectName"-Feld mit <paramref name="newName"/>
    /// und klickt "Speichern" (UpdateAsync-Pfad, bleibt in der Detailansicht). Der "Speichern"-Button
    /// verschwindet in diesem Pfad nicht (im Gegensatz zur Neuanlage) - als echtes Synchronisationssignal
    /// für den Abschluss von Speichern + anschließendem Reload wird stattdessen gewartet, bis das
    /// "ProjectName"-Feld den nach dem Reload aus der Datenbank zurückgebundenen (getrimmten) Namen
    /// tatsächlich anzeigt.
    /// Voraussetzung: <c>ProjectDetailView</c> im Edit-Modus sichtbar.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    /// <param name="newName">Der neue Projektname.</param>
    protected void SaveProjectNamesChangeAnd(AutomationElement mainWindow, string newName)
    {
        var nameBox = WaitForElement(mainWindow, cf => cf.ByName("ProjectName"), Short);
        FieldContentReplace(nameBox, newName);

        var saveButton = WaitForElement(mainWindow, cf => cf.ByName("Save"), Short);
        saveButton.AsButton().ClickInForeground();

        WaitForTextBoxText(mainWindow, "ProjectName", newName.Trim(), Medium);
    }

    /// <summary>
    /// Wartet, bis die per <paramref name="automationName"/> gefundene TextBox im Teilbaum von
    /// <paramref name="parent"/> exakt <paramref name="expectedText"/> anzeigt. Dient als echtes
    /// Synchronisationssignal für Abläufe, bei denen ein Button nach dem Speichern nicht verschwindet,
    /// der zugrunde liegende Wert aber nach einem Reload sichtbar aktualisiert wird.
    /// </summary>
    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="automationName">Der Automation-Name der gesuchten TextBox.</param>
    /// <param name="expectedText">Der erwartete Textinhalt.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <exception cref="TimeoutException">Wird geworfen, wenn die TextBox nicht innerhalb von <paramref name="timeout"/> den erwarteten Text anzeigt.</exception>
    private static void WaitForTextBoxText(AutomationElement parent, string automationName, string expectedText, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? currentText = null;
        while (DateTime.UtcNow < deadline)
        {
            var box = parent.FindFirstDescendant(cf => cf.ByName(automationName));
            currentText = box?.AsTextBox().Text;
            if (string.Equals(currentText, expectedText, StringComparison.Ordinal))
                return;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"TextBox '{automationName}' zeigte nicht innerhalb von {timeout.TotalSeconds}s den erwarteten Text '{expectedText}'. Aktuell: '{currentText}'.");
    }

    /// <summary>
    /// Ersetzt <paramref name="box"/> durch <paramref name="text"/> und prüft dessen vollständigen Wert.
    /// </summary>
    private static void FieldContentReplace(AutomationElement box, string text)
        => ElementWaitHelper.ReplaceTextBoxText(box, text);
}
