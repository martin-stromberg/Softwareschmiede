namespace Softwareschmiede.Infrastructure.Terminal;

/// <summary>Argumente fuer Aenderungen des CLI-Laufzeitstatus.</summary>
public sealed class CliRuntimeStatusChangedEventArgs : EventArgs
{
    /// <summary>Neuer Laufzeitstatus.</summary>
    public CliRuntimeStatus Status { get; }

    /// <summary>Erstellt neue Ereignisargumente.</summary>
    /// <param name="status">Neuer Laufzeitstatus.</param>
    public CliRuntimeStatusChangedEventArgs(CliRuntimeStatus status)
    {
        Status = status;
    }
}
