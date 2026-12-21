using ERP.Modules.Sales.Data;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30, Крок 4: a rolled-back business transaction must not leave
/// messages in the MassTransit bus outbox. The test builds a minimal
/// bus-configured host (the shared InProcess factory registers no bus) on the
/// shared container: publish inside a <see cref="SalesDbContext"/> transaction,
/// commit the outbox row into the transaction, roll back, and assert the row
/// is gone. The in-transaction count doubles as the positive control — if the
/// outbox interception never fired, the assertion would fail rather than pass
/// vacuously. No broker is needed: interception writes to the database only;
/// delivery (which requires a healthy bus) is out of scope until Крок 7.
/// <para>
/// The test registers <c>UseBusOutbox</c> locally because the host wiring
/// defers bus-level interception to Крок 6 (MassTransit 8.5.13 allows a single
/// <c>IScopedBusContextProvider</c> per bus — per-context interception needs
/// an architectural decision there). This test pins the interception
/// semantics Крок 6 will build on.
/// </para>
/// </summary>
[Collection("integration")]
public class OutboxBusRollbackTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    /// <summary>Probe payload; its id makes the outbox row identifiable.</summary>
    private sealed record OutboxProbeMessage(Guid ProbeId);

    private ServiceProvider BuildBusProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SalesDbContext>(options =>
            options.UseNpgsql(_fixture.ConnectionString));
        services.AddMassTransit(bus =>
        {
            // In-memory transport: the test only exercises the outbox
            // interception (database writes); no broker is involved and the
            // delivery service never runs (no host to start it).
            bus.UsingInMemory();
            bus.AddEntityFrameworkOutbox<SalesDbContext>(outbox =>
            {
                outbox.UsePostgres(false);
                outbox.UseBusOutbox();
            });
        });

        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task RolledBackTransaction_LeavesNoBusOutboxMessage()
    {
        await using var provider = BuildBusProvider();
        await using var scope = provider.CreateAsyncScope();

        // The scoped bus context and the DbContext must come from the same
        // scope: the EF outbox intercepts publishes through the scope's
        // SalesDbContext.
        var db = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
        var publishEndpoint = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        var probeId = Guid.NewGuid();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await publishEndpoint.Publish(new OutboxProbeMessage(probeId));
            await db.SaveChangesAsync();

            var withinTransaction = await db.Set<OutboxMessage>()
                .CountAsync(m => m.Body.Contains(probeId.ToString()));
            Assert.Equal(1, withinTransaction);

            await transaction.RollbackAsync();
        }

        // Fresh scope: the rolled-back row must not be visible anymore.
        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SalesDbContext>();

        var afterRollback = await verifyDb.Set<OutboxMessage>()
            .CountAsync(m => m.Body.Contains(probeId.ToString()));
        Assert.Equal(0, afterRollback);
    }
}
