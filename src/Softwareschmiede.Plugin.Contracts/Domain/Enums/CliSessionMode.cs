namespace Softwareschmiede.Domain.Enums;

/// <summary>Hosting-Modus einer interaktiven KI-CLI-Session einer Aufgabe.</summary>
public enum CliSessionMode
{
    /// <summary>Konsolen-Session über <c>ITerminalSession</c> (PTY/Pipe). Sicherer Standard.</summary>
    Konsole = 0,

    /// <summary>ACP-Session: Die CLI wird als Agent-Client-Protocol-Server über stdio gehostet.</summary>
    Acp = 1,
}
