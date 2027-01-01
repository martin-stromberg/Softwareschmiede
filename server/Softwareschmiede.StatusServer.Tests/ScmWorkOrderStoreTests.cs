using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Unit- und nebenläufige Datenbanktests des SCM-neutralen Arbeitsauftragspeichers.</summary>
public sealed class ScmWorkOrderStoreTests
{
    /// <summary>Die Auftragsfabrik übernimmt Identität, generisches Ereignis, groben Anfangsstatus
    /// und den installationsbezogenen Deduplizierungsschlüssel vollständig.</summary>
    [Fact]
    public void CreatePendingEntityCopiesGenericIdentityAndDeduplicationKey()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        using var testDb = new StatusServerTestDb();
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var input = CreateInput();

        var order = store.CreatePendingEntity(input);

        order.Status.Should().Be(ScmWorkOrderStatus.Pending);
        order.AttemptCount.Should().Be(0);
        order.CreatedUtc.Should().Be(time.GetUtcNow());
        order.UpdatedUtc.Should().Be(time.GetUtcNow());
        order.ScmType.Should().Be("neutralscm");
        order.ProviderInstallationKey.Should().Be("installation-1");
        order.RepositoryId.Should().Be("repository-node");
        order.NumericRepositoryId.Should().Be("123");
        order.ReferenceKind.Should().Be("Issue");
        order.ReferenceNumber.Should().Be(7);
        order.EventType.Should().Be("issue.opened");
        order.EventKey.Should().Be(input.Observation.EventKey);
        order.EventTimestampUtc.Should().Be(input.Observation.CreatedAt);
        order.EventJson.Should().Contain("repository-node");
        order.DeduplicationKey.Should().Be("installation-1/" + input.Observation.EventKey);
    }

    /// <summary>Eine Reservierung ist owner-gebunden, erneuerbar und nach Ablauf übernehmbar;
    /// Completion ist nur mit dem reservierenden Owner möglich.</summary>
    [Fact]
    public async Task TryReserveIsOwnerBoundRenewableAndExpiring()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(6));
        (await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();

        (await store.MarkCompletedAsync(order.Id, "app-a", ct)).Should().BeFalse();
        (await store.MarkCompletedAsync(order.Id, "app-b", ct)).Should().BeTrue();
        testDb.Context.ChangeTracker.Clear();
        var completed = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        completed.Status.Should().Be(ScmWorkOrderStatus.Completed);
        completed.CompletedUtc.Should().Be(time.GetUtcNow());
    }

    /// <summary>Gleichzeitige Reservierungen verschiedener Besitzer auf demselben Auftrag
    /// werden durch das einzelne atomare UPDATE auf genau einen Gewinner begrenzt.</summary>
    [Fact]
    public async Task ConcurrentReservationsHaveExactlyOneWinner()
    {
        var path = Path.Combine(Path.GetTempPath(), $"scm-order-reservation-{Guid.NewGuid():N}.db");
        try
        {
            Guid orderId;
            await using (var setup = CreateFileContext(path))
            {
                await setup.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
                var store = new ScmWorkOrderStore(setup, TimeProvider.System);
                var order = store.CreatePendingEntity(CreateInput());
                setup.ScmWorkOrders.Add(order);
                await setup.SaveChangesAsync(TestContext.Current.CancellationToken);
                orderId = order.Id;
            }

            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
            {
                await using var context = CreateFileContext(path);
                var store = new ScmWorkOrderStore(context, TimeProvider.System);
                return await store.TryReserveAsync(orderId, $"owner-{i}", TimeSpan.FromMinutes(5));
            }));

            results.Count(x => x).Should().Be(1);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    /// <summary>Fehlschläge werden owner-gebunden gezählt, nach 30 s/2 min/10 min/30 min
    /// erneut fällig und nach der Maximalversuchszahl dauerhaft mit Diagnose als Failed markiert.</summary>
    [Fact]
    public async Task RecordFailureRetriesWithScheduleThenPermanentlyFailsWithDiagnosis()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);
        var expectedDelays = new[]
        {
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(30),
        };

        for (var attempt = 1; attempt <= ScmWorkOrderStore.MaxAttempts; attempt++)
        {
            testDb.Context.ChangeTracker.Clear();
            (await store.TryReserveAsync(order.Id, "app", TimeSpan.FromMinutes(1), ct)).Should().BeTrue();
            testDb.Context.ChangeTracker.Clear();
            var diagnosis = new string('x', ScmWorkOrderStore.MaxErrorLength + 20);
            (await store.RecordFailureAsync(order.Id, "app", diagnosis, ct)).Should().BeTrue();
            testDb.Context.ChangeTracker.Clear();
            var stored = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
            stored.AttemptCount.Should().Be(attempt);
            stored.LastError.Should().HaveLength(ScmWorkOrderStore.MaxErrorLength);
            if (attempt < ScmWorkOrderStore.MaxAttempts)
            {
                stored.Status.Should().Be(ScmWorkOrderStatus.Pending);
                var minimumDelay = expectedDelays[Math.Min(attempt - 1, expectedDelays.Length - 1)];
                var delay = stored.NextAttemptUtc!.Value - time.GetUtcNow();
                delay.Should().BeGreaterThanOrEqualTo(minimumDelay);
                delay.Should().BeLessThan(minimumDelay.Add(TimeSpan.FromSeconds(3)));

                if (attempt == 1)
                {
                    (await store.TryReserveAsync(order.Id, "other", TimeSpan.FromMinutes(1), ct)).Should().BeFalse();
                }
                time.Advance(delay + TimeSpan.FromMilliseconds(1));
            }
            else
            {
                stored.Status.Should().Be(ScmWorkOrderStatus.Failed);
                stored.FailedUtc.Should().Be(time.GetUtcNow());
                stored.NextAttemptUtc.Should().BeNull();
                (await store.TryReserveAsync(order.Id, "other", TimeSpan.FromMinutes(1), ct)).Should().BeFalse();
            }
        }
    }

    /// <summary>Endstatus-Aufträge bleiben 30 Tage erhalten und werden erst danach
    /// physikalisch entfernt; offene Aufträge sind von der Retention niemals betroffen.</summary>
    [Fact]
    public async Task CleanupRetainedRemovesOnlyTerminalOrdersOlderThanThirtyDays()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);
        (await store.TryReserveAsync(order.Id, "app", TimeSpan.FromMinutes(1), ct)).Should().BeTrue();
        (await store.MarkCompletedAsync(order.Id, "app", ct)).Should().BeTrue();

        time.Advance(TimeSpan.FromDays(29));
        (await store.CleanupRetainedAsync(ct)).Should().Be(0);
        time.Advance(TimeSpan.FromDays(1).Add(TimeSpan.FromSeconds(1)));
        (await store.CleanupRetainedAsync(ct)).Should().Be(1);
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(0);

        var pending = store.CreatePendingEntity(CreateInput());
        testDb.Context.ScmWorkOrders.Add(pending);
        await testDb.Context.SaveChangesAsync(ct);
        time.Advance(TimeSpan.FromDays(100));
        (await store.CleanupRetainedAsync(ct)).Should().Be(0);
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(1);

        // T6 (AK5): Endgültig fehlgeschlagene Aufträge werden niemals automatisch
        // gelöscht — sie sind ein dauerhafter, in der Administration sichtbarer
        // Fehlerzustand (kein lautloses Verschwinden nach 30 Tagen).
        // Eigener Installations-Strom, damit die ServerSequence-Zuordnung des Hauptstroms unberührt bleibt.
        var failedInput = CreateInput("retention-failed") with { ProviderInstallationKey = "installation-retention-failed" };
        var failedOrder = store.CreatePendingEntity(failedInput);
        testDb.Context.ScmWorkOrders.Add(failedOrder);
        await testDb.Context.SaveChangesAsync(ct);
        testDb.Context.ChangeTracker.Clear();
        testDb.Context.ChangeTracker.Clear();
        (await store.TryReserveAsync(failedOrder.Id, "app", TimeSpan.FromMinutes(1), ct)).Should().BeTrue();
        testDb.Context.ChangeTracker.Clear();
        (await store.RecordFailureAsync(failedOrder.Id, "app", "dauerhafter Konflikt", ct)).Should().BeTrue();
        var failedEntity = await testDb.Context.ScmWorkOrders
            .SingleAsync(o => o.Id == failedOrder.Id, ct);
        failedEntity.Status = ScmWorkOrderStatus.Failed;
        failedEntity.FailedUtc = time.GetUtcNow();
        failedEntity.AttemptCount = ScmWorkOrderStore.MaxAttempts;
        failedEntity.NextAttemptUtc = null;
        await testDb.Context.SaveChangesAsync(ct);
        testDb.Context.ChangeTracker.Clear();

        time.Advance(TimeSpan.FromDays(100));
        (await store.CleanupRetainedAsync(ct)).Should().Be(0);
        var remaining = await testDb.Context.ScmWorkOrders.AsNoTracking().ToListAsync(ct);
        remaining.Should().HaveCount(2);
        remaining.Should().Contain(o => o.Id == failedOrder.Id && o.Status == ScmWorkOrderStatus.Failed);

        // Die Fehlersicht-Zählungen liefern den dauerhaften Fehlerzustand.
        (await store.CountTerminalFailedAsync(ct)).Should().Be(1);
        var failedList = await store.ListTerminalFailedAsync(200, ct);
        failedList.Should().ContainSingle();
        failedList[0].Id.Should().Be(failedOrder.Id);
    }

    /// <summary>Konkurrierende Endmeldungen desselben Lease-Besitzers werden durch die
    /// atomaren owner-gebundenen Updates auf genau eine akzeptierte Rückmeldung begrenzt.</summary>
    [Fact]
    public async Task ConcurrentCompletionAndFailureHaveExactlyOneAcceptedFeedback()
    {
        var path = Path.Combine(Path.GetTempPath(), $"scm-order-feedback-{Guid.NewGuid():N}.db");
        try
        {
            Guid orderId;
            await using (var setup = CreateFileContext(path))
            {
                await setup.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
                var store = new ScmWorkOrderStore(setup, TimeProvider.System);
                var order = store.CreatePendingEntity(CreateInput());
                setup.ScmWorkOrders.Add(order);
                await setup.SaveChangesAsync(TestContext.Current.CancellationToken);
                orderId = order.Id;
                (await store.TryReserveAsync(orderId, "app", TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken)).Should().BeTrue();
            }

            var results = await Task.WhenAll(
                ExecuteFeedbackAsync(path, orderId, complete: true),
                ExecuteFeedbackAsync(path, orderId, complete: false));

            results.Count(x => x).Should().Be(1);
            await using var verification = CreateFileContext(path);
            var stored = await verification.ScmWorkOrders.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
            stored.Status.Should().BeOneOf(ScmWorkOrderStatus.Completed, ScmWorkOrderStatus.Pending, ScmWorkOrderStatus.Failed);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }

        static async Task<bool> ExecuteFeedbackAsync(string databasePath, Guid id, bool complete)
        {
            await using var context = CreateFileContext(databasePath);
            var store = new ScmWorkOrderStore(context, TimeProvider.System);
            return complete
                ? await store.MarkCompletedAsync(id, "app", TestContext.Current.CancellationToken)
                : await store.RecordFailureAsync(id, "app", "parallel fehlgeschlagen", TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Die Abholliste enthält fällige Pending- und abgelaufene Running-Aufträge,
    /// aber keine aktiv reservierten oder noch zurückgestellten Aufträge.</summary>
    [Fact]
    public async Task ListAvailableReturnsOnlyDueUnclaimedOrExpiredOrders()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        (await store.ListAvailableAsync(10, ct)).Select(o => o.Id).Should().Equal(order.Id);

        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ListAvailableAsync(10, ct)).Should().BeEmpty();

        time.Advance(TimeSpan.FromMinutes(6));
        (await store.ListAvailableAsync(10, ct)).Select(o => o.Id).Should().Equal(order.Id);
    }

    /// <summary>Die Lease-Freigabe ist owner-gebunden, zählt Nichtzuständigkeit als Zustellversuch
    /// und endet nach MaxAttempts sichtbar terminal. Dieselbe Instanz ist nach einer Freigabe
    /// jedoch gesperrt (gestaffelte Dämpfung): Sie kann die Versuche nicht ohne Zeitverlauf selbst
    /// verbrauchen; andere Instanzen bleiben sofort abholberechtigt.</summary>
    [Fact]
    public async Task ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();

        (await store.ReleaseAsync(order.Id, "app-b", ct)).Should().BeFalse();
        (await store.ReleaseAsync(order.Id, "app-a", ct)).Should().BeTrue();

        testDb.Context.ChangeTracker.Clear();
        var stored = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        stored.Status.Should().Be(ScmWorkOrderStatus.Pending);
        stored.AttemptCount.Should().Be(1);
        // Nichtterminale Freigaben überlagern keine (frühere oder künftige) konkrete Fehlerursache.
        stored.LastError.Should().BeNull();
        stored.LeaseOwner.Should().BeNull();
        stored.NextAttemptUtc.Should().BeNull();
        var backoffA = await testDb.Context.ScmWorkOrderReleaseBackoffs.AsNoTracking()
            .SingleAsync(b => b.WorkOrderId == order.Id && b.Owner == "app-a", ct);
        backoffA.ReleaseCount.Should().Be(1);
        // Mindestens die erste Retry-Stufe (30 s) Sperrzeit für denselben Verbraucher.
        (backoffA.BackoffUntilUtc - time.GetUtcNow()).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(30));
        // Für alle anderen Instanzen ist der Auftrag dagegen sofort wieder abholbar.
        (await store.ListAvailableAsync(10, ct)).Select(o => o.Id).Should().Equal(order.Id);

        // Der Schnellloop ist unterbunden: Dieselbe Instanz kann nicht sofort erneut reservieren,
        // wohl aber eine andere Instanz ohne jede Zeitprogression.
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        (await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ReleaseAsync(order.Id, "app-b", ct)).Should().BeTrue();

        // Nach Ablauf der Sperrfrist darf dieselbe Instanz wieder; die Staffel wächst dabei an.
        time.Advance(TimeSpan.FromMinutes(31));
        for (var attempt = 3; attempt <= ScmWorkOrderStore.MaxAttempts; attempt++)
        {
            testDb.Context.ChangeTracker.Clear();
            (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
            testDb.Context.ChangeTracker.Clear();
            (await store.ReleaseAsync(order.Id, "app-a", ct)).Should().BeTrue();
            if (attempt < ScmWorkOrderStore.MaxAttempts)
            {
                // Ohne Zeitverlauf ist der erneute Eigenzugriff weiterhin gesperrt.
                (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
                time.Advance(TimeSpan.FromMinutes(31));
            }
        }

        testDb.Context.ChangeTracker.Clear();
        var terminal = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        terminal.AttemptCount.Should().Be(ScmWorkOrderStore.MaxAttempts);
        terminal.Status.Should().Be(ScmWorkOrderStatus.Failed);
        terminal.FailedUtc.Should().Be(time.GetUtcNow());
        terminal.NextAttemptUtc.Should().BeNull();
        terminal.LastError.Should().Contain("zuständig");
        terminal.LastError.Should().Contain("erneut frei");
        (await store.ListAvailableAsync(10, ct)).Should().BeEmpty();
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(1), ct)).Should().BeFalse();
    }

    /// <summary>Eine nichtterminale Release-Zeile überlagert nicht die konkrete Ursache eines
    /// früheren echten Verarbeitungsfehlers.</summary>
    [Fact]
    public async Task NonTerminalReleaseDoesNotOverwriteConcreteFailureDiagnosis()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.RecordFailureAsync(order.Id, "app-a", "konkreter Verarbeitungsfehler", ct)).Should().BeTrue();
        time.Advance(TimeSpan.FromMinutes(1));
        (await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ReleaseAsync(order.Id, "app-b", ct)).Should().BeTrue();

        testDb.Context.ChangeTracker.Clear();
        var stored = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        stored.AttemptCount.Should().Be(2);
        stored.Status.Should().Be(ScmWorkOrderStatus.Pending);
        stored.LastError.Should().Be("konkreter Verarbeitungsfehler");
    }

    /// <summary>Lease-Übernahmen nach Ablauf zählen als verlorene Zustellversuche und machen
    /// ein Crash-Muster endlich: Nach der maximalen Versuchszahl wird eine erneute Übernahme
    /// nicht mehr zugestellt, sondern der Auftrag terminal. Gültige eigene Verlängerungen zählen nicht.</summary>
    [Fact]
    public async Task LeaseTakeoverCountsLostDeliveriesAndTerminatesCrashLoop()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        // Frische Zustellung aus Pending zählt noch nicht; die gültige eigene Verlängerung ebenfalls nicht.
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.TryReserveAsync(order.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        testDb.Context.ChangeTracker.Clear();
        (await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct)).AttemptCount.Should().Be(0);

        // Crash-Muster: Die Lease läuft ohne Endmeldung ab, eine Instanz übernimmt — jede Übernahme
        // zählt die zuvor verlorene Zustellung. Insgesamt darf es wie im Failure-Pfad höchstens
        // MaxAttempts Zustellungen geben: die erste frische plus MaxAttempts - 1 Übernahmen.
        for (var takeover = 1; takeover < ScmWorkOrderStore.MaxAttempts; takeover++)
        {
            time.Advance(TimeSpan.FromMinutes(6));
            var claimed = await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct);
            claimed.Should().BeTrue("Übernahme {0} ist noch im Zustellbudget", takeover);
            testDb.Context.ChangeTracker.Clear();
            (await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct)).AttemptCount.Should().Be(takeover);
        }

        // Die achte Zustellung geht erneut verloren: Die nächste Übernahme darf nicht mehr
        // zugestellt werden, sondern zählt den Verlust und terminalisiert den Auftrag.
        time.Advance(TimeSpan.FromMinutes(6));
        (await store.TryReserveAsync(order.Id, "app-b", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();

        testDb.Context.ChangeTracker.Clear();
        var terminal = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        terminal.AttemptCount.Should().Be(ScmWorkOrderStore.MaxAttempts);
        terminal.Status.Should().Be(ScmWorkOrderStatus.Failed);
        terminal.LastError.Should().Contain("ohne Endmeldung verloren");
        terminal.LeaseOwner.Should().BeNull();
        terminal.NextAttemptUtc.Should().BeNull();
        (await store.ListAvailableAsync(10, ct)).Should().BeEmpty();
    }

    /// <summary>Die endliche Zustellversuchs-Zählung gilt consumerübergreifend gleichermaßen für
    /// klassische und smarte Auftragsbestände; die Bestände selbst bleiben strikt getrennt.</summary>
    [Fact]
    public async Task ReleaseCountingAppliesEquallyToClassicAndSmartOrders()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);

        var smartInput = CreateInput("smart") with { ConsumerKind = ScmWorkOrderConsumerKind.SmartOrchestration };
        var smartOrder = store.CreatePendingEntity(smartInput);
        testDb.Context.ScmWorkOrders.Add(smartOrder);
        await testDb.Context.SaveChangesAsync(ct);
        testDb.Context.ChangeTracker.Clear();

        // Die Consumer-Trennung bleibt wirksam: Der smarte Auftrag erscheint nicht im klassischen Strom.
        (await store.ListAvailableAsync(10, ScmWorkOrderConsumerKind.Classic, ct)).Should().BeEmpty();
        (await store.ListAvailableAsync(10, ScmWorkOrderConsumerKind.SmartOrchestration, ct)).Select(o => o.Id).Should().Equal(smartOrder.Id);

        // Dieselbe endliche Release-Mechanik wie im klassischen Strom inklusive Eigenbedämpfung.
        (await store.TryReserveAsync(smartOrder.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ReleaseAsync(smartOrder.Id, "app-a", ct)).Should().BeTrue();
        (await store.TryReserveAsync(smartOrder.Id, "app-a", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        (await store.TryReserveAsync(smartOrder.Id, "app-c", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
    }

    /// <summary>Round-Robin zweier falscher Instanzen: Die individuell persistierten Sperrfristen
    /// bestehen nebeneinander — die Freigabe durch die eine Instanz löscht die Frist der anderen nicht.
    /// Ohne Zeitverlauf ist der Versuchsverbrauch nach jeweils einer Freigabe je Instanz erschöpft,
    /// während die zuständige Instanz (die nie freigibt) jederzeit ungedämpft zugreifen und abschließen kann.</summary>
    [Fact]
    public async Task RoundRobinOfWrongInstancesCannotBurnBudgetAndCompetentInstanceCanClaimAnytime()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        // Zwei falsche Instanzen im Wechsel — ohne jede Zeitprogression.
        (await store.TryReserveAsync(order.Id, "falsch-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ReleaseAsync(order.Id, "falsch-a", ct)).Should().BeTrue();
        (await store.TryReserveAsync(order.Id, "falsch-b", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.ReleaseAsync(order.Id, "falsch-b", ct)).Should().BeTrue();

        // Die Freigabe durch falsch-b hat die Sperrfrist von falsch-a nicht gelöscht:
        // Ohne Zeitverlauf ist keine der beiden falschen Instanzen erneut zuzustellen.
        // Genau hier scheiterte die Ein-Besitzer-Dämpfung (N1): Der Round-Robin konnte
        // das gesamte Zustellbudget ohne Zeitverlauf verbrauchen.
        (await store.TryReserveAsync(order.Id, "falsch-a", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        (await store.TryReserveAsync(order.Id, "falsch-b", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        testDb.Context.ChangeTracker.Clear();
        (await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct)).AttemptCount.Should().Be(2);

        // Die zuständige Instanz erscheint niemals in der Sperrfristen-Menge: Sie kann den Auftrag
        // jederzeit — auch mitten im Round-Robin der falschen Instanzen und ohne Zeitverlauf —
        // abholen und erfolgreich abschließen.
        (await store.TryReserveAsync(order.Id, "zustaendig", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
        (await store.MarkCompletedAsync(order.Id, "zustaendig", ct)).Should().BeTrue();
        testDb.Context.ChangeTracker.Clear();
        var completed = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        completed.Status.Should().Be(ScmWorkOrderStatus.Completed);
        completed.AttemptCount.Should().Be(2);
    }

    /// <summary>Budget-Endlichkeit im Round-Robin: Auch mit individuellen Besitzer-Sperrfristen
    /// bleibt die Zustellung garantiert endlich — mit Zeitprogression erreicht der Wechsel zweier
    /// falscher Instanzen den terminalen Endstatus nach exakt MaxAttempts Zustellungen, und die
    /// Sperrfristen verzögern dabei jede falsche Instanz zunehmend (Eskalation je Besitzer).</summary>
    [Fact]
    public async Task RoundRobinRemainsFiniteWithTimeProgressionAndEscalatesPerOwner()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);
        var owners = new[] { "falsch-a", "falsch-b" };

        var deliveries = 0;
        var releasedByRoundRobin = 0;
        while (releasedByRoundRobin < ScmWorkOrderStore.MaxAttempts)
        {
            // Pro Runde maximal ein Versuch je Instanz; die Cap-Stufe von 30 min erzwingt
            // spätestens ab der vierten eigenen Freigabe eine halbe Stunde Zeitverlauf.
            time.Advance(TimeSpan.FromMinutes(31));
            var progressed = false;
            foreach (var owner in owners)
            {
                testDb.Context.ChangeTracker.Clear();
                if (!await store.TryReserveAsync(order.Id, owner, TimeSpan.FromMinutes(5), ct))
                    continue;
                deliveries++;
                (await store.ReleaseAsync(order.Id, owner, ct)).Should().BeTrue();
                releasedByRoundRobin++;
                progressed = true;
                testDb.Context.ChangeTracker.Clear();
                var status = (await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct)).Status;
                if (status == ScmWorkOrderStatus.Failed)
                    break;
            }

            if (!progressed)
                break; // Keine der falschen Instanzen war ohne weiteren Zeitverlauf zustellfähig.
        }

        testDb.Context.ChangeTracker.Clear();
        var terminal = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        terminal.Status.Should().Be(ScmWorkOrderStatus.Failed);
        terminal.AttemptCount.Should().Be(ScmWorkOrderStore.MaxAttempts);
        deliveries.Should().Be(ScmWorkOrderStore.MaxAttempts);

        // Die Eskalation ist je Besitzer akkumuliert: Jede falsche Instanz hat etwa die Hälfte
        // der Zustellungen freigegeben und ihre eigene Staffel durchlaufen (Cap-Stufe erreicht).
        var backoffs = await testDb.Context.ScmWorkOrderReleaseBackoffs.AsNoTracking()
            .Where(b => b.WorkOrderId == order.Id)
            .ToListAsync(ct);
        backoffs.Should().HaveCount(2);
        backoffs.Should().OnlyContain(b => b.ReleaseCount >= 3);
        backoffs.Sum(b => b.ReleaseCount).Should().Be(ScmWorkOrderStore.MaxAttempts);

        // Terminal ist endgültig: keine erneute Zustellung an irgendeine Instanz.
        time.Advance(TimeSpan.FromHours(2));
        (await store.TryReserveAsync(order.Id, "falsch-a", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
        (await store.TryReserveAsync(order.Id, "zustaendig", TimeSpan.FromMinutes(5), ct)).Should().BeFalse();
    }

    /// <summary>Der administrative Requeue setzt neben dem Versuchszähler auch die akkumulierten
    /// Besitzer-Sperrfristen zurück: Eine zuvor falsche, inzwischen korrigierte Instanz ist nach
    /// der erneuten Freigabe nicht weiter gedämpft.</summary>
    [Fact]
    public async Task RequeueFailedResetsOwnerBackoffs()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedOrderAsync(testDb, store, ct);

        for (var attempt = 1; attempt <= ScmWorkOrderStore.MaxAttempts; attempt++)
        {
            testDb.Context.ChangeTracker.Clear();
            (await store.TryReserveAsync(order.Id, "falsch-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
            testDb.Context.ChangeTracker.Clear();
            (await store.ReleaseAsync(order.Id, "falsch-a", ct)).Should().BeTrue();
            time.Advance(TimeSpan.FromMinutes(31));
        }

        testDb.Context.ChangeTracker.Clear();
        (await testDb.Context.ScmWorkOrderReleaseBackoffs.AsNoTracking().CountAsync(b => b.WorkOrderId == order.Id, ct)).Should().Be(1);
        (await store.RequeueFailedAsync(order.Id, ct)).Should().BeTrue();
        testDb.Context.ChangeTracker.Clear();
        (await testDb.Context.ScmWorkOrderReleaseBackoffs.AsNoTracking().CountAsync(b => b.WorkOrderId == order.Id, ct)).Should().Be(0);

        // Ohne Zeitverlauf ist dieselbe Instanz nach dem Requeue sofort wieder zustellfähig.
        (await store.TryReserveAsync(order.Id, "falsch-a", TimeSpan.FromMinutes(5), ct)).Should().BeTrue();
    }

    private static async Task<ScmWorkOrder> SeedOrderAsync(
        StatusServerTestDb testDb,
        ScmWorkOrderStore store,
        CancellationToken cancellationToken,
        string? identitySeed = null)
    {
        var order = store.CreatePendingEntity(CreateInput(identitySeed));
        testDb.Context.ScmWorkOrders.Add(order);
        await testDb.Context.SaveChangesAsync(cancellationToken);
        testDb.Context.ChangeTracker.Clear();
        return order;
    }

    private static ScmWorkOrderInput CreateInput(string? identitySeed = null)
    {
        var suffix = identitySeed is null ? string.Empty : "-" + identitySeed;
        var repository = new ScmEventRepository(
            "neutralscm",
            "scm.example",
            "repository-node",
            "owner",
            "repo",
            "owner-node",
            "viewer-node",
            "viewer",
            CanWrite: false,
            NumericRepositoryId: "123");
        var reference = new ScmEventReference(repository, ScmReferenceKind.Issue, 7);
        var created = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var observation = new ScmEventObservation(
            reference,
            ScmContentKind.Description,
            "content-node" + suffix,
            null,
            created,
            created,
            null,
            "author-node",
            "author",
            null,
            null,
            "exakter Text",
            "https://scm.example/owner/repo/issues/7",
            created.AddMinutes(1));
        return new ScmWorkOrderInput("installation-1", "issue.opened", "content-node" + suffix, observation, "delivery-1" + suffix);
    }

    private static StatusServerDbContext CreateFileContext(string path)
        => new(new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite($"Data Source={path}")
            .Options);
}
