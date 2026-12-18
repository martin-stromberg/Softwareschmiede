namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Manuell steuerbare <see cref="TimeProvider"/>-Implementierung für
/// zeitabhängige Retry-, Lease- und Retention-Tests.</summary>
public sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    /// <summary>Erstellt die Zeitquelle mit einem festen UTC-Ausgangszeitpunkt.</summary>
    /// <param name="utcNow">Der anfängliche UTC-Zeitpunkt.</param>
    public MutableTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

    /// <summary>Der aktuelle steuerbare UTC-Zeitpunkt.</summary>
    public DateTimeOffset UtcNow
    {
        get => _utcNow;
        set => _utcNow = value;
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => _utcNow;

    /// <summary>Verschiebt den Zeitpunkt vorwärts.</summary>
    /// <param name="duration">Die Zeitspanne.</param>
    public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
}
