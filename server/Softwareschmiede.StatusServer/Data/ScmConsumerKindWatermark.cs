namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistierte Erstregistrierungs-Watermark einer Consumer-Art.
/// Sie markiert den Generationsbeginn der Art (erstes aktives Token nach einer
/// tokenlosen Zeit) und begrenzt zusammen mit dem Bereitstellungs-Watermark des
/// nachrüstungsfähigen Serverstands den Horizont der Fanout-Nachrüstung:
/// Ereignisse vor dem effektiven Watermark werden niemals nachgerüstet
/// (verbindliche Nutzerentscheidung „nur Ereignisse ab Bereitstellung").</summary>
public sealed class ScmConsumerKindWatermark
{
    /// <summary>Die Consumer-Art (string-konvertiert, Primärschlüssel).</summary>
    public string ConsumerKind { get; set; } = string.Empty;

    /// <summary>Registrierungszeitpunkt des ersten Tokens der aktuellen Generation
    /// dieser Consumer-Art (UTC).</summary>
    public DateTimeOffset FirstRegisteredUtc { get; set; }

    /// <summary>Zeitpunkt der letzten Aktualisierung des Datensatzes (UTC).</summary>
    public DateTimeOffset UpdatedUtc { get; set; }
}
