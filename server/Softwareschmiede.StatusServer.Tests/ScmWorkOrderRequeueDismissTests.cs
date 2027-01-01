using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests des Administrator-Handlungspfads für endgültig fehlgeschlagene
/// Arbeitsaufträge (W5): erneute Freigabe (Requeue) und Quittierung (Dismiss)
/// als atomare, statusgebundene Operationen des Auftragsspeichers.</summary>
public sealed class ScmWorkOrderRequeueDismissTests
{
    /// <summary>Die erneute Freigabe setzt einen endgültig fehlgeschlagenen Auftrag
    /// atomar auf Pending zurück (Versuchszähler 0, sofort fällig, Lease- und
    /// Endstatusfelder bereinigt) — er ist danach wieder regulär abholbar.</summary>
    [Fact]
    public async Task RequeueFailedResetsOrderToPendingAndMakesItAvailable()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedFailedOrderAsync(testDb, store, time, ct);

        (await store.RequeueFailedAsync(order.Id, ct)).Should().BeTrue();

        var stored = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        stored.Status.Should().Be(ScmWorkOrderStatus.Pending);
        stored.AttemptCount.Should().Be(0);
        stored.NextAttemptUtc.Should().BeNull("der Auftrag ist sofort wieder fällig");
        stored.FailedUtc.Should().BeNull();
        stored.LeaseOwner.Should().BeNull();
        stored.LeaseUntilUtc.Should().BeNull();
        // Die Fehlerdiagnose bleibt zur Nachvollziehbarkeit erhalten.
        stored.LastError.Should().Be("dauerhafter Konflikt");

        // Regulär abholbar und erneut verarbeitbar.
        (await store.ListAvailableAsync(10, ct)).Select(o => o.Id).Should().Equal(order.Id);
        // Nicht mehr in der Fehlersicht.
        (await store.CountTerminalFailedAsync(ct)).Should().Be(0);
    }

    /// <summary>Die Quittierung entfernt den endgültig fehlgeschlagenen Auftrag
    /// vollständig aus dem Bestand.</summary>
    [Fact]
    public async Task DismissFailedRemovesOrder()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedFailedOrderAsync(testDb, store, time, ct);

        (await store.DismissFailedAsync(order.Id, ct)).Should().BeTrue();
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(0);
    }

    /// <summary>Beide Operationen sind hart an den Endstatus Failed gebunden:
    /// Pending-, Running- und Completed-Aufträge sowie unbekannte Ids bleiben
    /// unverändert — kein versehentliches Zurücksetzen oder Löschen lebender Aufträge.</summary>
    [Fact]
    public async Task RequeueAndDismissAreStrictlyBoundToTerminalFailedStatus()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);

        var pending = store.CreatePendingEntity(ScmWorkOrderTestData.CreateInput(identitySeed: "status-pending"));
        testDb.Context.ScmWorkOrders.Add(pending);
        await testDb.Context.SaveChangesAsync(ct);
        testDb.Context.ChangeTracker.Clear();

        (await store.RequeueFailedAsync(pending.Id, ct)).Should().BeFalse("ein Pending-Auftrag ist nicht endgültig fehlgeschlagen");
        (await store.DismissFailedAsync(pending.Id, ct)).Should().BeFalse();
        (await store.RequeueFailedAsync(Guid.NewGuid(), ct)).Should().BeFalse("unbekannte Id");
        (await store.DismissFailedAsync(Guid.NewGuid(), ct)).Should().BeFalse();

        var stored = await testDb.Context.ScmWorkOrders.AsNoTracking().SingleAsync(ct);
        stored.Status.Should().Be(ScmWorkOrderStatus.Pending);
        stored.AttemptCount.Should().Be(0);
    }

    /// <summary>Nach der Quittierung ist eine erneute Freigabe nicht mehr möglich —
    /// die Reihenfolge der Administrator-Handlungen ist endgültig.</summary>
    [Fact]
    public async Task DismissedOrderCanNoLongerBeRequeued()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var order = await SeedFailedOrderAsync(testDb, store, time, ct);

        (await store.DismissFailedAsync(order.Id, ct)).Should().BeTrue();
        (await store.RequeueFailedAsync(order.Id, ct)).Should().BeFalse();
        (await store.DismissFailedAsync(order.Id, ct)).Should().BeFalse("doppelt quittieren ist ein No-Op");
    }

    private static async Task<ScmWorkOrder> SeedFailedOrderAsync(
        StatusServerTestDb testDb,
        ScmWorkOrderStore store,
        MutableTimeProvider time,
        CancellationToken cancellationToken)
    {
        var order = store.CreatePendingEntity(ScmWorkOrderTestData.CreateInput(identitySeed: Guid.NewGuid().ToString("N")));
        testDb.Context.ScmWorkOrders.Add(order);
        await testDb.Context.SaveChangesAsync(cancellationToken);

        // Endstatus direkt setzen (der Versuchspfad ist durch RecordFailure ausführlich belegt).
        order.Status = ScmWorkOrderStatus.Failed;
        order.AttemptCount = ScmWorkOrderStore.MaxAttempts;
        order.FailedUtc = time.GetUtcNow();
        order.LastError = "dauerhafter Konflikt";
        order.NextAttemptUtc = null;
        await testDb.Context.SaveChangesAsync(cancellationToken);
        testDb.Context.ChangeTracker.Clear();
        return order;
    }
}
