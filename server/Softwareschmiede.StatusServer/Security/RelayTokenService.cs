using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Security;

/// <summary>Verwaltung der Relay-Zugangstokens: Erzeugung (Klartext einmalig, nur
/// SHA-256-Hash persistiert), Auflistung und Widerruf.</summary>
public sealed class RelayTokenService
{
    /// <summary>Maximale Länge eines Token-Labels.</summary>
    public const int MaxLabelLength = 200;

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ScmConsumerKindWatermarkService _watermarks;

    /// <summary>Erstellt den Service.</summary>
    /// <param name="db">Der Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    /// <param name="watermarks">Der Watermark-Dienst des Backfill-Horizonts.</param>
    public RelayTokenService(StatusServerDbContext db, TimeProvider timeProvider, ScmConsumerKindWatermarkService watermarks)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(watermarks);
        _db = db;
        _timeProvider = timeProvider;
        _watermarks = watermarks;
    }

    /// <summary>Erzeugt ein neues Relay-Token. Der Klartext wird ausschließlich
    /// im Ergebnis zurückgegeben und ist danach nicht mehr abrufbar.</summary>
    /// <param name="label">Die Bezeichnung des Tokens (1–<see cref="MaxLabelLength"/> Zeichen).</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der persistierte Datensatz und der einmalig sichtbare Klartext.</returns>
    public Task<CreatedRelayToken> CreateAsync(string label, CancellationToken cancellationToken = default)
        => CreateAsync(label, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Erzeugt ein neues Relay-Token einer bestimmten Consumer-Art.</summary>
    /// <param name="label">Die Bezeichnung des Tokens (1–<see cref="MaxLabelLength"/> Zeichen).</param>
    /// <param name="consumerKind">Die serverseitig zugeordnete Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der persistierte Datensatz und der einmalig sichtbare Klartext.</returns>
    public async Task<CreatedRelayToken> CreateAsync(
        string label,
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(label);
        label = label.Trim();
        if (label.Length is 0 or > MaxLabelLength)
        {
            throw new ArgumentException(
                $"Das Label muss zwischen 1 und {MaxLabelLength} Zeichen lang sein.", nameof(label));
        }
        if (!Enum.IsDefined(consumerKind))
            throw new ArgumentOutOfRangeException(nameof(consumerKind), "Die Consumer-Art ist unbekannt.");

        var plaintext = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var entity = new RelayToken
        {
            Label = label,
            TokenHash = HashToken(plaintext),
            ConsumerKind = consumerKind,
            CreatedUtc = _timeProvider.GetUtcNow(),
        };
        _db.RelayTokens.Add(entity);
        // Generationslogik des Backfill-Horizonts vor dem Speichern: Die Zählung
        // aktiver Tokens der Art darf das neue Token nicht einschließen. Die Watermark
        // ist seit der Race-Korrektur ein atomarer SQL-Upsert, der sofort wirksam wird
        // (nicht im selben SaveChanges) — bleibt das Token-Speichern danach erfolglos,
        // steht die Watermark minimal zu früh und wird von der nächsten erfolgreichen
        // Erst-Anlage selbstheilend nachgezogen (siehe ScmConsumerKindWatermarkService).
        await _watermarks.EnsureGenerationAsync(consumerKind, cancellationToken).ConfigureAwait(false);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CreatedRelayToken(entity, plaintext);
    }

    /// <summary>Liefert den Datensatz eines Tokens anhand seiner Id.</summary>
    /// <param name="id">Die Id des Tokens.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Datensatz oder <see langword="null"/>, wenn kein Token existiert.</returns>
    public async Task<RelayToken?> FindAsync(long id, CancellationToken cancellationToken = default)
        => await _db.RelayTokens
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Widerruft ein Token (setzt <see cref="RelayToken.RevokedUtc"/>).</summary>
    /// <param name="id">Die Id des Tokens.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn das Token gefunden und widerrufen wurde.</returns>
    public async Task<bool> RevokeAsync(long id, CancellationToken cancellationToken = default)
    {
        var token = await _db.RelayTokens
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (token is null)
            return false;
        if (token.RevokedUtc is null)
        {
            token.RevokedUtc = _timeProvider.GetUtcNow();
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Ändert die Consumer-Art eines nicht widerrufenen Tokens. Die Änderung
    /// hängt die Stream-Zuordnung des Tokens sofort um: Der Server ordnet den Token
    /// ab sofort der neuen Art zu, Abrufe mit der bisherigen Art werden fail-closed
    /// abgelehnt. Beginnt mit der Umhängung die erste aktive Generation der Zielart,
    /// wird deren Backfill-Watermark auf jetzt gesetzt.</summary>
    /// <param name="id">Die Id des Tokens.</param>
    /// <param name="consumerKind">Die neue Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn das Token gefunden und geändert wurde;
    /// <see langword="false"/> für unbekannte oder widerrufene Tokens.</returns>
    public async Task<bool> ChangeConsumerKindAsync(
        long id,
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(consumerKind))
            throw new ArgumentOutOfRangeException(nameof(consumerKind), "Die Consumer-Art ist unbekannt.");

        var token = await _db.RelayTokens
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (token is null || token.RevokedUtc is not null)
            return false;
        if (token.ConsumerKind == consumerKind)
            return true;

        token.ConsumerKind = consumerKind;
        // Wie bei der Neuanlage: Die Zählung aktiver Tokens der Zielart in der
        // Datenbank schließt das umgehängte Token nicht ein (dort trägt es noch
        // die bisherige Art) — die Generationsentscheidung ist daher korrekt.
        await _watermarks.EnsureGenerationAsync(consumerKind, cancellationToken).ConfigureAwait(false);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Listet alle Tokens (neueste zuerst).</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Token-Datensätze ohne Klartext.</returns>
    public async Task<IReadOnlyList<RelayToken>> ListAsync(CancellationToken cancellationToken = default)
        => await _db.RelayTokens
            .OrderByDescending(t => t.CreatedUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Bildet den gespeicherten SHA-256-Hash (Base64) eines Token-Klartexts.</summary>
    /// <param name="plaintext">Der Token-Klartext.</param>
    /// <returns>Der Base64-kodierte SHA-256-Hash.</returns>
    public static string HashToken(string plaintext)
        => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(plaintext)));

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

/// <summary>Ergebnis der Token-Erzeugung:
/// der persistierte Datensatz plus der einmalig sichtbare Klartext.</summary>
/// <param name="Token">Der persistierte Token-Datensatz.</param>
/// <param name="Plaintext">Der Klartext (wird nur hier einmalig zurückgegeben).</param>
public sealed record CreatedRelayToken(RelayToken Token, string Plaintext);
