namespace Softwareschmiede.Domain.Exceptions;

/// <summary>Wird ausgelöst, wenn ein Orchestrierungs-Prompt die fachliche Größenvalidierung
/// (64 KiB UTF-8-Text) überschreitet. Der Text wird verständlich abgelehnt und niemals trunkiert.</summary>
public sealed class PromptTooLongException : InvalidOperationException
{
    /// <summary>Erstellt eine neue Instanz der <see cref="PromptTooLongException"/>.</summary>
    /// <param name="actualBytes">Tatsächliche Größe des Prompts in UTF-8-Bytes.</param>
    /// <param name="maximumBytes">Zulässige Höchstgröße in UTF-8-Bytes.</param>
    public PromptTooLongException(long actualBytes, long maximumBytes)
        : base($"Der Prompt ist mit {actualBytes:N0} Bytes zu groß: Zulässig sind höchstens {maximumBytes / 1024} KiB ({maximumBytes:N0} Bytes) UTF-8-Text. Kürzen Sie den Text — er wurde nicht gespeichert und wird grundsätzlich nicht automatisch abgeschnitten.")
    {
        ActualBytes = actualBytes;
        MaximumBytes = maximumBytes;
    }

    /// <summary>Tatsächliche Größe des Prompts in UTF-8-Bytes.</summary>
    public long ActualBytes { get; }

    /// <summary>Zulässige Höchstgröße in UTF-8-Bytes.</summary>
    public long MaximumBytes { get; }
}
