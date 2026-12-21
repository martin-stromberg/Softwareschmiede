using System.Net;

namespace Softwareschmiede.Application.Services;

/// <summary>Die Fehlerklasse eines fehlgeschlagenen Abrufs der SCM-Arbeitsauftrags-Pull-API.
/// Die Klassifizierung trennt die zwei projektregelrelevanten Fälle: transiente Störungen
/// (Server nicht erreichbar — automatische Wiederholung im regulären Takt) und permanente
/// Ablehnungen (Server lehnt dauerhaft ab — Heilung ausschließlich durch eine Konfigurations-
/// oder Token-Korrektur, daher eskalierte statt minütlicher Wiederholung).</summary>
public enum ScmWorkOrderPullErrorKind
{
    /// <summary>Transiente Störung: Netzwerkfehler, Timeout/Abbruch der Anfrage oder serverseitiger
    /// temporärer Fehler (5xx und sonstige nicht permanente Antworten). Eine Wiederholung im
    /// regulären Takt ist sinnvoll und erwünscht.</summary>
    Transient,

    /// <summary>Permanente Ablehnung: Der Server war erreichbar und hat die Anfrage fail-closed
    /// fachlich abgelehnt (HTTP 400/401/403 — z. B. Consumer-Art-Konflikt des Tokens oder
    /// ungültiges/widerrufenes Token). Ohne Konfigurations-/Token-Korrektur schlägt jeder
    /// weitere Versuch identisch fehl.</summary>
    Permanent,
}

/// <summary>Zentrale Klassifizierung der Pull-Fehler der SCM-Arbeitsauftrags-API. Die Regeln
/// folgen der verbindlichen serverseitigen Ablehnungssemantik (fail-closed seit Server-Schritt 2):
/// HTTP 400/401/403 sind permanente Ablehnungen; Netzwerk-/Transportfehler und 5xx sind transient.
/// HTTP 404 ist auf den Einzelauftrags-Endpunkten (Claim/Release/Completion) ein normaler
/// Fachfall und wird von den Aufrufern vorab separat behandelt; auf dem Pending-Endpunkt selbst
/// ist 404 dagegen eine strukturell permanente Konstellation (die Schnittstelle existiert dort
/// nicht — falsche URL/alter Server) und wird von den Aufrufern des Pending-Abrufs wie eine
/// permanente Ablehnung behandelt. HTTP 429 (Rate-Limiting) ist im serverseitigen Vertrag nicht
/// vorgesehen und fällt unter die sonstigen transienten Antworten; eine Retry-After-Auswertung
/// existiert bewusst nicht, weil der moderate Minutentakt des Clients ohnehin unter jeder
/// üblichen Rate-Limit-Schwelle liegt.</summary>
public static class ScmWorkOrderPullErrorClassification
{
    /// <summary>Bestimmt die Fehlerklasse einer beim Pull aufgetretenen Ausnahme.</summary>
    /// <param name="ex">Die aufgetretene Ausnahme (niemals der eigene Abbruch — der wird vorab gefiltert).</param>
    /// <returns>Die Fehlerklasse. Alles, was nicht eindeutig permanent ist, gilt als transient:
    /// Eine eskalierte Behandlung darf niemals auf einer Vermutung beruhen, die reguläre
    /// Wiederholung ist der sichere Standard.</returns>
    public static ScmWorkOrderPullErrorKind Classify(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        if (ex is ScmWorkOrderPullApiException apiException)
        {
            return apiException.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? ScmWorkOrderPullErrorKind.Permanent
                : ScmWorkOrderPullErrorKind.Transient;
        }
        // HttpRequestException (Netzwerk/DNS/Verbindungsabbruch) und TaskCanceledException
        // (Timeout/Abbruch der Anfrage) sind die regulären transienten Transportfehler.
        return ScmWorkOrderPullErrorKind.Transient;
    }

    /// <summary>Ob die Ausnahme eine permanente serverseitige Ablehnung darstellt.</summary>
    public static bool IsPermanentRejection(Exception ex)
        => Classify(ex) == ScmWorkOrderPullErrorKind.Permanent;

    /// <summary>Ob die Ausnahme ein Kommunikationsfehler ist, der den Pull-Zyklus unterbricht
    /// (transient oder permanent) — fachliche Auftragsfehler wie HTTP 404 werden vom Aufrufer
    /// vorab separat behandelt und fallen nicht unter diese Frage.</summary>
    public static bool IsPullCommunicationError(Exception ex)
        => ex is HttpRequestException or ScmWorkOrderPullApiException or TaskCanceledException;
}
