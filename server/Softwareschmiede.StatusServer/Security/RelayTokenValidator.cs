using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Security;

/// <summary>Validiert das Relay-Zugangstoken einer eingehenden Hub-Verbindung
/// gegen die gehasht in der Datenbank gespeicherten, nicht widerrufenen Tokens.</summary>
public sealed class RelayTokenValidator
{
    private readonly StatusServerDbContext _db;

    /// <summary>Erstellt den Validator.</summary>
    /// <param name="db">Der Datenbankkontext.</param>
    public RelayTokenValidator(StatusServerDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    /// <summary>Prüft, ob das übergebene Token für den Relay-Zugriff berechtigt ist.</summary>
    /// <param name="token">Das vom Client übergebene Token (Query-Parameter <c>access_token</c>
    /// oder Bearer-Header).</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Zugriff erlaubt ist.</returns>
    public async Task<bool> IsValidAsync(string? token, CancellationToken cancellationToken = default)
        => (await ValidateAsync(token, cancellationToken).ConfigureAwait(false)) is not null;

    /// <summary>Prüft das Token und liefert die Token-Identität inklusive der authoritative
    /// serverseitigen Consumer-Art.</summary>
    /// <param name="token">Das vom Client übergebene Token.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die validierte Token-Identität oder <see langword="null"/> bei ungültigem Zugriff.</returns>
    public async Task<RelayTokenIdentity?> ValidateAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var hash = RelayTokenService.HashToken(token);
        var entity = await _db.RelayTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken)
            .ConfigureAwait(false);
        if (entity is null
            || entity.RevokedUtc is not null
            || !SecretComparer.FixedTimeEquals(entity.TokenHash, hash))
        {
            return null;
        }
        return new RelayTokenIdentity(entity.Id, entity.ConsumerKind);
    }
}

/// <summary>Die validierte Identität eines Relay-Tokens. Die Consumer-Art stammt
/// ausschließlich aus der persistenten Token-Registrierung und darf nicht clientseitig
/// überschrieben werden.</summary>
/// <param name="TokenId">Die technische Token-ID.</param>
/// <param name="ConsumerKind">Die authoritative Consumer-Art.</param>
public sealed record RelayTokenIdentity(long TokenId, ScmWorkOrderConsumerKind ConsumerKind);
