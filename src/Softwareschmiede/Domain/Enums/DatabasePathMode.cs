namespace Softwareschmiede.Domain.Enums;

/// <summary>Bestimmt, wie der wirksame Datenbankpfad aufgelöst wird.</summary>
public enum DatabasePathMode
{
    /// <summary>Automatische Trennung nach Release-Art (bisheriges Verhalten, Default).</summary>
    Automatic = 0,

    /// <summary>Explizit konfigurierter Datenbankpfad.</summary>
    Custom = 1
}
