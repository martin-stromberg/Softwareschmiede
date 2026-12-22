using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Security;

/// <summary>Tests für <see cref="RelayTokenService"/> (Erzeugung, Hash-Speicherung, Widerruf).</summary>
public sealed class RelayTokenServiceTests
{
    /// <summary>Ein neues Token wird ausschließlich als SHA-256-Hash persistiert;
    /// der Klartext ist hoch entropisch (32 Byte, Base64Url) und taucht nicht in der DB auf.</summary>
    [Fact]
    public async Task Create_StoresHash_PlaintextNotPersisted()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var time = new TestTimeProvider();
        var sut = new RelayTokenService(db.Context, time, new ScmConsumerKindWatermarkService(db.Context, time));

        var created = await sut.CreateAsync("Instanz-A", ct);

        created.Plaintext.Should().NotBeNullOrEmpty();
        created.Plaintext.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        created.Token.TokenHash.Should().Be(RelayTokenService.HashToken(created.Plaintext));
        created.Token.TokenHash.Should().NotBe(created.Plaintext);
        created.Token.CreatedUtc.Should().Be(time.GetUtcNow());

        var persisted = await db.Context.RelayTokens.SingleAsync(ct);
        persisted.TokenHash.Should().Be(created.Token.TokenHash);
        persisted.Label.Should().Be("Instanz-A");
    }

    /// <summary>Labels außerhalb der erlaubten Länge (leer oder &gt; 200 Zeichen)
    /// werden mit einer ArgumentException abgelehnt.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyLabel_Throws(string label)
    {
        using var db = new StatusServerTestDb();
        var sut = new RelayTokenService(db.Context, new TestTimeProvider(), new ScmConsumerKindWatermarkService(db.Context, new TestTimeProvider()));
        var act = () => sut.CreateAsync(label, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    /// <summary>Ein Label mit mehr als 200 Zeichen wird abgelehnt.</summary>
    [Fact]
    public async Task Create_TooLongLabel_Throws()
    {
        using var db = new StatusServerTestDb();
        var sut = new RelayTokenService(db.Context, new TestTimeProvider(), new ScmConsumerKindWatermarkService(db.Context, new TestTimeProvider()));
        var act = () => sut.CreateAsync(
            new string('x', RelayTokenService.MaxLabelLength + 1),
            TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    /// <summary>Widerruf setzt den Zeitstempel (idempotent bei erneutem Aufruf);
    /// unbekannte Ids liefern <see langword="false"/>.</summary>
    [Fact]
    public async Task Revoke_SetsTimestamp_UnknownIdReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var time = new TestTimeProvider();
        var sut = new RelayTokenService(db.Context, time, new ScmConsumerKindWatermarkService(db.Context, time));
        var created = await sut.CreateAsync("Instanz-A", ct);

        (await sut.RevokeAsync(created.Token.Id, ct)).Should().BeTrue();
        created.Token.RevokedUtc.Should().Be(time.GetUtcNow());

        // Erneuter Widerruf bleibt erfolgreich und verändert nichts.
        time.Advance(TimeSpan.FromHours(1));
        (await sut.RevokeAsync(created.Token.Id, ct)).Should().BeTrue();
        created.Token.RevokedUtc.Should().NotBe(time.GetUtcNow());

        (await sut.RevokeAsync(999_999, ct)).Should().BeFalse();
    }

    /// <summary>Die Liste liefert alle Tokens neueste zuerst ohne Klartext.</summary>
    [Fact]
    public async Task List_ReturnsNewestFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var time = new TestTimeProvider();
        var sut = new RelayTokenService(db.Context, time, new ScmConsumerKindWatermarkService(db.Context, time));
        var first = await sut.CreateAsync("alt", ct);
        time.Advance(TimeSpan.FromMinutes(5));
        var second = await sut.CreateAsync("neu", ct);

        var list = await sut.ListAsync(ct);
        list.Should().HaveCount(2);
        list[0].Id.Should().Be(second.Token.Id);
        list[1].Id.Should().Be(first.Token.Id);
    }

    /// <summary>M3: Zwei gleichzeitige Erst-Tokenanlagen derselben Consumer-Art in
    /// getrennten Scopes schlagen nicht mehr mit einer ungefangenen
    /// Schlüsselverletzung der Watermark fehl — die atomare Upsert-Fortschreibung
    /// macht die Rennbedingung unschädlich; beide Tokens werden angelegt.</summary>
    [Fact]
    public async Task ConcurrentFirstTokenCreationOfSameKindSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"relay-token-race-{Guid.NewGuid():N}.db");
        try
        {
            await using (var setup = CreateFileContext(path))
                await setup.Database.EnsureCreatedAsync(ct);

            var results = await Task.WhenAll(
                CreateTokenInOwnScopeAsync(path, "parallel-1", ct),
                CreateTokenInOwnScopeAsync(path, "parallel-2", ct));

            results.Should().OnlyContain(r => r, "beide parallelen Erstanlagen müssen ohne HTTP-500-Race gelingen");

            await using var verification = CreateFileContext(path);
            (await verification.RelayTokens.CountAsync(ct)).Should().Be(2);
            (await verification.ScmConsumerKindWatermarks.CountAsync(ct)).Should().Be(1,
                "die Watermark der Art existiert genau einmal");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }

        static async Task<bool> CreateTokenInOwnScopeAsync(string databasePath, string label, CancellationToken cancellationToken)
        {
            try
            {
                await using var context = CreateFileContext(databasePath);
                var time = new TestTimeProvider();
                var service = new RelayTokenService(context, time, new ScmConsumerKindWatermarkService(context, time));
                await service.CreateAsync(label, Softwareschmiede.StatusContracts.ScmWorkOrderConsumerKind.SmartOrchestration, cancellationToken);
                return true;
            }
            catch (DbUpdateException)
            {
                return false;
            }
        }

        static Softwareschmiede.StatusServer.Data.StatusServerDbContext CreateFileContext(string databasePath)
            => new(new DbContextOptionsBuilder<Softwareschmiede.StatusServer.Data.StatusServerDbContext>()
                .UseSqlite($"Data Source={databasePath}")
                .Options);
    }
}
