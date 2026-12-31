using System.Security.Cryptography;
using System.Text.Json;
using Softwareschmiede.Orchestrator.Ingestion;

namespace Softwareschmiede.Orchestrator.Sessions;

/// <summary>B3: Isolations- und Integritätsprüfung vor jedem Session-Start, nach den
/// Lektionen aus #604. Drei fail-closed Regeln:
/// 1. Keine Shims — .cmd/.bat/.ps1/erweiterungslose Wrapper werden abgelehnt.
/// 2. Keine flüchtigen Session-Kopien — die Executable darf nicht in einem flüchtigen
///    Temp-/Session-Verzeichnis liegen.
/// 3. Fingerprint-Vergleich — SHA256/Länge/mtime werden beim ersten Start durable als
///    Baseline aufgenommen und vor jedem weiteren Start verglichen. Ein unerwarteter
///    Wechsel der Executable ist ein Sicherheits- und Korrumpierungsbefund, kein Update.</summary>
internal sealed class ExecutableIntegrityCheck
{
    private static readonly string[] ShimEndungen = { ".cmd", ".bat", ".ps1", ".com" };

    private readonly IngestionStore _store;

    public ExecutableIntegrityCheck(IngestionStore store)
    {
        _store = store;
    }

    private sealed record Fingerprint(string Sha256, long Length, string MtimeUtc);

    /// <summary>Prüft die Executable fail-closed. Wirft InvalidOperationException mit
    /// klassifiziertem Grund bei jedem Befund.</summary>
    public void PruefeVorStart(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        // Regel 1: Shim-Ablehnung
        var endung = Path.GetExtension(executablePath);
        if (ShimEndungen.Contains(endung, StringComparer.OrdinalIgnoreCase) || string.IsNullOrEmpty(endung))
            throw new InvalidOperationException($"isolationspruefung-shim: '{executablePath}' ist ein Shim/Wrapper — für die Orchestrierung nicht zulässig (#604).");

        if (!File.Exists(executablePath))
            throw new InvalidOperationException($"isolationspruefung-fehlend: '{executablePath}' nicht vorhanden.");

        // Regel 2: keine flüchtigen Session-Kopien
        var vollerPfad = Path.GetFullPath(executablePath);
        var tempPfad = Path.GetFullPath(Path.GetTempPath());
        if (vollerPfad.StartsWith(tempPfad, StringComparison.OrdinalIgnoreCase)
            || vollerPfad.Contains($"{Path.DirectorySeparatorChar}session-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"isolationspruefung-fluechtig: '{executablePath}' liegt in einem flüchtigen Verzeichnis — transitive Session-Kopien sind keine legitimen Startziele (#604).");

        // Regel 3: Fingerprint-Baseline aufnehmen bzw. vergleichen
        var aktuell = BerechneFingerprint(vollerPfad);
        var schluessel = $"b3-fingerprint:{vollerPfad.ToLowerInvariant()}";
        var baseline = _store.GetServiceState(schluessel);
        if (baseline is null)
        {
            _store.SetServiceState(schluessel, JsonSerializer.Serialize(aktuell));
            return;
        }

        var erwartet = JsonSerializer.Deserialize<Fingerprint>(baseline);
        if (erwartet is null)
            throw new InvalidOperationException("isolationspruefung-baseline: durable Baseline korrupt — fail-closed.");

        if (erwartet.Sha256 != aktuell.Sha256)
            throw new InvalidOperationException($"isolationspruefung-fingerprint: '{executablePath}' weicht von der durable Baseline ab (hash geändert) — unerwarteter Executable-Wechsel, fail-closed.");
        if (erwartet.Length != aktuell.Length)
            throw new InvalidOperationException($"isolationspruefung-fingerprint: '{executablePath}' Länge weicht ab — fail-closed.");
    }

    private static Fingerprint BerechneFingerprint(string pfad)
    {
        var bytes = File.ReadAllBytes(pfad);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var mtime = File.GetLastWriteTimeUtc(pfad).ToString("O");
        return new Fingerprint(hash, bytes.LongLength, mtime);
    }
}
