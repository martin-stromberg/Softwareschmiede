using System.Text.Json;
using System.Text.Json.Serialization;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Atomar aktualisierbare Steuerdatei des Orchestrierungs-Testmodus
/// (Umgebungsvariable <c>SOFTWARESCHMIEDE_TEST_ORCHESTRATION_CONTROL</c>). Die Datei wird bei
/// jeder relevanten Operation erneut gelesen, damit ein laufender WPF-Ende-zu-Ende-Test
/// Zustände deterministisch umschalten kann. Sie existiert ausschließlich im Testmodus und
/// verändert niemals Produktivverhalten; fehlerhafte Dateien sind Testsetup-Fehler und werden
/// im Aufzeichnungsprotokoll sichtbar.</summary>
public sealed class RecordingOrchestrationTestControl
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Zertifizierungssteuerung je Plugin-ID.</summary>
    [JsonPropertyName("certification")]
    public Dictionary<string, CertificationControl> Certification { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Backend-Steuerung je Plugin-ID (Ack-Modi und einmalige Fault-Controls des
    /// aufzeichnenden Orchestrierungs-Backends).</summary>
    [JsonPropertyName("backend")]
    public Dictionary<string, BackendControl> Backend { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Bekannte einmalige Fault-Control-Namen des Aufzeichnungs-Backends.</summary>
    public static readonly IReadOnlyList<string> KnownFaults = ["communication-error", "process-exit", "load-failure", "teardown-unverified"];

    /// <summary>Bekannte Ack-Modi des Aufzeichnungs-Backends.</summary>
    public static readonly IReadOnlyList<string> KnownAckModes = ["immediate", "delayed", "manual"];

    /// <summary>Steuerung einer pluginbezogenen Zertifizierungsprobe.</summary>
    public sealed class CertificationControl
    {
        /// <summary>Ergebnis: <c>success</c> oder <c>failure</c> (Vorgabe: <c>success</c>).</summary>
        [JsonPropertyName("result")]
        public string? Result { get; set; }

        /// <summary>Geheimnisfreier Ablehnungsgrund bei <c>failure</c>.</summary>
        [JsonPropertyName("reason")]
        public string? Reason { get; set; }

        /// <summary>Prüfpunkt-ID des gesteuerten Fehlschlags.</summary>
        [JsonPropertyName("checkId")]
        public string? CheckId { get; set; }

        /// <summary>Feste Verzögerung der Probe in Millisekunden (Vorgabe: 0).</summary>
        [JsonPropertyName("delayMilliseconds")]
        public int DelayMilliseconds { get; set; }

        /// <summary>Ob die Probe manuell gehalten wird, bis <see cref="Release"/> gesetzt wird.</summary>
        [JsonPropertyName("manualHold")]
        public bool ManualHold { get; set; }

        /// <summary>Freigabe einer manuell gehaltenen Probe.</summary>
        [JsonPropertyName("release")]
        public bool Release { get; set; }
    }

    /// <summary>Steuerung des aufzeichnenden Backends eines Plugins: Ack-Modus der Prompt-Turns
    /// sowie einmalig wirksame Fault-Controls. Die Verbrauchsverfolgung der Faults liegt
    /// prozessintern im geteilten Backend-Zustand — die Steuerdatei beschreibt ausschließlich
    /// die armierten Faults, nicht deren Verbrauch.</summary>
    public sealed class BackendControl
    {
        /// <summary>Ack-Modus: <c>immediate</c> (Vorgabe), <c>delayed</c> oder <c>manual</c>.</summary>
        [JsonPropertyName("ackMode")]
        public string? AckMode { get; set; }

        /// <summary>Verzögerung der Turn-Quittierung bei <c>delayed</c> in Millisekunden.</summary>
        [JsonPropertyName("ackDelayMilliseconds")]
        public int AckDelayMilliseconds { get; set; }

        /// <summary>Freigabe eines manuell gehaltenen in-flight Turns.</summary>
        [JsonPropertyName("release")]
        public bool Release { get; set; }

        /// <summary>Armierte einmalige Fault-Controls (<c>communication-error</c>,
        /// <c>process-exit</c>, <c>load-failure</c>, <c>teardown-unverified</c>). Jeder Eintrag wirkt genau einmal am
        /// jeweiligen Auslösepunkt und wird danach prozessintern verbraucht.</summary>
        [JsonPropertyName("faults")]
        public List<string> Faults { get; set; } = [];
    }

    /// <summary>Validiert die geladene Steuerdatei: unbekannte Aufzählungswerte und negative
    /// Verzögerungen sind Testsetup-Fehler und werden fail-closed benannt statt still ignoriert.</summary>
    private void Validate(string controlFilePath)
    {
        foreach (var (pluginId, certification) in Certification)
        {
            if (!string.IsNullOrEmpty(certification.Result)
                && !string.Equals(certification.Result, "success", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(certification.Result, "failure", StringComparison.OrdinalIgnoreCase))
                throw Invalid($"'{controlFilePath}': unbekanntes Zertifizierungsergebnis '{certification.Result}' für Plugin '{pluginId}' (zulässig: success/failure).");
            if (certification.DelayMilliseconds < 0)
                throw Invalid($"'{controlFilePath}': negative Zertifizierungsverzögerung für Plugin '{pluginId}'.");
        }

        foreach (var (pluginId, backend) in Backend)
        {
            if (!string.IsNullOrEmpty(backend.AckMode) && !KnownAckModes.Contains(backend.AckMode, StringComparer.Ordinal))
                throw Invalid($"'{controlFilePath}': unbekannter Ack-Modus '{backend.AckMode}' für Plugin '{pluginId}' (zulässig: {string.Join("/", KnownAckModes)}).");
            if (backend.AckDelayMilliseconds < 0)
                throw Invalid($"'{controlFilePath}': negative Ack-Verzögerung für Plugin '{pluginId}'.");
            foreach (var fault in backend.Faults)
            {
                if (!KnownFaults.Contains(fault, StringComparer.Ordinal))
                    throw Invalid($"'{controlFilePath}': unbekanntes Fault-Control '{fault}' für Plugin '{pluginId}' (zulässig: {string.Join("/", KnownFaults)}).");
            }
        }

        static InvalidOperationException Invalid(string message) => new("Die Orchestrierungs-Teststeuerdatei ist fehlerhaft: " + message);
    }

    /// <summary>Liest die Steuerdatei erneut ein. Eine fehlende Datei bedeutet die neutrale
    /// Vorgabe (sofortiger Erfolg); eine fehlerhafte Datei ist ein Testsetup-Fehler.</summary>
    public static RecordingOrchestrationTestControl Load(string controlFilePath)
    {
        if (!File.Exists(controlFilePath))
            return new RecordingOrchestrationTestControl();
        // Share-tolerantes Lesen: Der atomare Ersetzschreibvorgang benennt eine vollständig
        // geschriebene temporäre Datei um — unter Windows darf ein gleichzeitig geöffneter
        // Leser das Ersetzen sonst blockieren. ReadWrite/Delete-Teilen ist hier sicher, weil
        // Schreibzugriffe ausschließlich über das atomare Ersetzen (niemals in-place) erfolgen.
        string json;
        using (var stream = new FileStream(controlFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var streamReader = new StreamReader(stream))
        {
            json = streamReader.ReadToEnd();
        }
        if (string.IsNullOrWhiteSpace(json))
            return new RecordingOrchestrationTestControl();
        RecordingOrchestrationTestControl control;
        try
        {
            control = JsonSerializer.Deserialize<RecordingOrchestrationTestControl>(json, SerializerOptions)
                ?? new RecordingOrchestrationTestControl();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Die Orchestrierungs-Teststeuerdatei '{controlFilePath}' ist fehlerhaft: {ex.Message}", ex);
        }

        control.Validate(controlFilePath);
        return control;
    }

    /// <summary>Schreibt die Steuerdatei atomar: zuerst eine temporäre Datei im selben
    /// Verzeichnis vollständig schreiben und auf die Platte drücken, danach per atomarem
    /// Ersetzen/Move umbenennen. Ein lesender Prozess sieht dadurch niemals eine halb
    /// geschriebene Datei — nur den alten oder den neuen vollständigen Stand.</summary>
    public static void WriteAtomic(string controlFilePath, RecordingOrchestrationTestControl control)
    {
        var json = JsonSerializer.Serialize(control, new JsonSerializerOptions { WriteIndented = true });
        WriteAtomicText(controlFilePath, json);
    }

    /// <summary>Atomare Textvariante von <see cref="WriteAtomic(string, RecordingOrchestrationTestControl)"/>
    /// für Tests, die gezielt auch nicht deserialisierbare oder teilweise ungültige Stände schreiben.</summary>
    public static void WriteAtomicText(string controlFilePath, string json)
    {
        var directory = Path.GetDirectoryName(controlFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var tempPath = controlFilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var streamWriter = new StreamWriter(stream);
                streamWriter.Write(json);
                streamWriter.Flush();
                stream.Flush(flushToDisk: true);
            }

            // Unter Windows kann ein fremder, nicht teilender Kurzzeit-Leser (z. B. ein
            // Beobachtungstool, das ohne Delete-Teilen öffnet) das Ersetzen momentan verwehren.
            // Die Wiederholung ist begrenzt und ändert nichts an der Atomizität: Jeder erfolgreiche
            // Ersetzschritt ist weiterhin ganz oder gar nicht.
            const int maxMoveAttempts = 40;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, controlFilePath, overwrite: true);
                    break;
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < maxMoveAttempts)
                {
                    Thread.Sleep(25);
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
                // Reste der temporären Datei sind Testdiagnose-Nebeneffekt und werden beim
                // nächsten Schreiben erneut mit frischem Namen vermieden.
            }
        }
    }

    /// <summary>Liefert die Steuerung eines Plugins oder die neutrale Vorgabe.</summary>
    public CertificationControl ForPlugin(string pluginId)
        => Certification.TryGetValue(pluginId, out var control) ? control : new CertificationControl();

    /// <summary>Liefert die Backend-Steuerung eines Plugins oder die neutrale Vorgabe.</summary>
    public BackendControl BackendForPlugin(string pluginId)
        => Backend.TryGetValue(pluginId, out var control) ? control : new BackendControl();
}
