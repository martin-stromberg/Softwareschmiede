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

    /// <summary>Liest die Steuerdatei erneut ein. Eine fehlende Datei bedeutet die neutrale
    /// Vorgabe (sofortiger Erfolg); eine fehlerhafte Datei ist ein Testsetup-Fehler.</summary>
    public static RecordingOrchestrationTestControl Load(string controlFilePath)
    {
        if (!File.Exists(controlFilePath))
            return new RecordingOrchestrationTestControl();
        var json = File.ReadAllText(controlFilePath);
        if (string.IsNullOrWhiteSpace(json))
            return new RecordingOrchestrationTestControl();
        try
        {
            return JsonSerializer.Deserialize<RecordingOrchestrationTestControl>(json, SerializerOptions)
                ?? new RecordingOrchestrationTestControl();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Die Orchestrierungs-Teststeuerdatei '{controlFilePath}' ist fehlerhaft: {ex.Message}", ex);
        }
    }

    /// <summary>Liefert die Steuerung eines Plugins oder die neutrale Vorgabe.</summary>
    public CertificationControl ForPlugin(string pluginId)
        => Certification.TryGetValue(pluginId, out var control) ? control : new CertificationControl();
}
