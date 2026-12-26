using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Services;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.5 + Stage 31 Крок 4: POST /api/crm/customers/reconcile repairs the
// CustomerOrders projection by replaying the Stage 23 integration journal
// (core."OutboxMessages") through IIntegrationEventJournal — CRM no longer
// reads sales."Orders" (the module reference is gone). It must never write
// loyalty rows - differences are reported for a manual points/adjust.
// The fold scans the WHOLE shared-container journal (other tests' real order
// facts ride it too), so every suite-level assert stays delta-based and each
// test seeds its own journal rows and removes them - together with the
// projections reconcile creates or touches for them - in finally.
// The status guard (Medium-2): an existing row's Status is only rewritten
// when the journal carried a transition fact for that order - the last two
// tests pin both sides of that rule.
[Collection("integration")]
public class CrmReconciliationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the journal seed: CustomerOrder.OrderId is a plain
    // int (no FK to sales); the high range never collides with real data or
    // the other suites' synthetic ranges (740M read-model rebuild, 760M CRM
    // consumer / finance decoupling, 770M delivery consumer, 780M+ mirror
    // tests, 900M+ fixture-seeded projections).
    private static int _journalOrderCounter = 750_000_000;

    [Fact]
    public async Task Reconcile_CreatesMissingProjection_AndRecalculatesMetrics()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Пропущено {Guid.NewGuid():N}");
        var orderId = Interlocked.Increment(ref _journalOrderCounter);

        // A Paid order CRM never saw: no projection, no metrics. The facts
        // live only in the journal now (Stage 31 Крок 4) — the committed row
        // plus the Paid transition the live Sales path journals. Without the
        // transition the fold stays Pending and no revenue is counted.
        var seedRows = new List<OutboxMessage>
        {
            await SeedCommittedFactAsync(
                orderId, customerId, 12_000m, 0, DateTime.UtcNow.AddDays(-5)),
            await SeedPaidTransitionAsync(
                orderId, customerId, 12_000m, 0, DateTime.UtcNow.AddDays(-4)),
        };

        try
        {
            var before = await GetCardAsync(client, customerId);
            Assert.Equal(0m, before.GetProperty("totalSpent").GetDecimal());
            Assert.Equal(0, before.GetProperty("ordersCount").GetInt32());

            var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            // Delta-based: the shared container's journal also carries other
            // tests' order facts into the same fold.
            Assert.True(result.GetProperty("scanned").GetInt32() >= 1);
            Assert.True(result.GetProperty("created").GetInt32() >= 1);

            var after = await GetCardAsync(client, customerId);
            Assert.Equal(12_000m, after.GetProperty("totalSpent").GetDecimal());
            Assert.Equal(1, after.GetProperty("ordersCount").GetInt32());
            Assert.Equal(1, after.GetProperty("loyalty").GetProperty("tier").GetInt32()); // Silver
        }
        finally
        {
            await CleanupAsync(orderId, seedRows);
        }
    }

    [Fact]
    public async Task Reconcile_ReportsPointsDiscrepancy_WithoutTouchingLedger()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Розбіжність {Guid.NewGuid():N}");
        var orderId = Interlocked.Increment(ref _journalOrderCounter);

        // The journal says 10 points were spent, but no Redeem row exists in
        // the ledger (the Paid transition keeps the fact pair realistic).
        var seedRows = new List<OutboxMessage>
        {
            await SeedCommittedFactAsync(
                orderId, customerId, 500m, 10, DateTime.UtcNow.AddDays(-2)),
            await SeedPaidTransitionAsync(
                orderId, customerId, 500m, 10, DateTime.UtcNow.AddDays(-1)),
        };

        try
        {
            var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            // Delta-based: the whole shared journal is folded, so foreign
            // facts may add discrepancies of their own.
            Assert.True(result.GetProperty("discrepancies").GetInt32() >= 1);

            using var scope = _fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var ledgerRows = await db.LoyaltyTransactions.AsNoTracking()
                .CountAsync(t => t.CustomerId == customerId);

            Assert.Equal(0, ledgerRows);
        }
        finally
        {
            await CleanupAsync(orderId, seedRows);
        }
    }

    [Fact]
    public async Task Reconcile_CommittedOnlyFact_DoesNotRollBackPaidProjection()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Guard {Guid.NewGuid():N}");

        // A live-applied Paid projection — the status-event publish-gap
        // scenario: the committed fact made it into the journal, the
        // transition did not (Sales swallows a failed status publish).
        var orderId = await _fixture.SeedCustomerOrderAsync(
            customerId, 500m, CustomerOrderStatus.Paid);

        // Capture the revenue stamp before the run — the guard must not
        // touch a Paid row's dates.
        DateTime? revenueBefore;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var projection = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            revenueBefore = projection.RevenueAt;
            Assert.NotNull(revenueBefore);
        }

        // Only the committed fact in the journal — no transition row.
        var seedRows = new List<OutboxMessage>
        {
            await SeedCommittedFactAsync(
                orderId, customerId, 500m, 0, DateTime.UtcNow.AddDays(-3)),
        };

        try
        {
            var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
                var projection = await db.CustomerOrders.AsNoTracking()
                    .SingleAsync(o => o.OrderId == orderId);

                // The status guard: a committed-only fold must NOT roll a
                // live-applied Paid projection back to Pending — absence of
                // a fact is absence of information, not information of
                // absence. The revenue stamp survives untouched.
                Assert.Equal(CustomerOrderStatus.Paid, projection.Status);
                Assert.Equal(revenueBefore, projection.RevenueAt);
            }

            // Metrics do not degrade: the Paid order still counts.
            var card = await GetCardAsync(client, customerId);
            Assert.Equal(500m, card.GetProperty("totalSpent").GetDecimal());
            Assert.Equal(1, card.GetProperty("ordersCount").GetInt32());
        }
        finally
        {
            await CleanupAsync(orderId, seedRows);
        }
    }

    [Fact]
    public async Task Reconcile_TransitionFact_CorrectsStaleProjection()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Guard {Guid.NewGuid():N}");

        // A stale Pending projection the journal knows better than.
        var orderId = await _fixture.SeedCustomerOrderAsync(
            customerId, 500m, CustomerOrderStatus.Pending);

        var seedRows = new List<OutboxMessage>
        {
            await SeedCommittedFactAsync(
                orderId, customerId, 500m, 0, DateTime.UtcNow.AddDays(-3)),
            await SeedPaidTransitionAsync(
                orderId, customerId, 500m, 0, DateTime.UtcNow.AddDays(-2)),
        };

        try
        {
            var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
                var projection = await db.CustomerOrders.AsNoTracking()
                    .SingleAsync(o => o.OrderId == orderId);

                // The journal carried a transition fact — the guard allows
                // the rewrite: the stale Pending projection corrects to
                // Paid and the revenue date gets stamped.
                Assert.Equal(CustomerOrderStatus.Paid, projection.Status);
                Assert.NotNull(projection.RevenueAt);
            }

            var card = await GetCardAsync(client, customerId);
            Assert.Equal(500m, card.GetProperty("totalSpent").GetDecimal());
            Assert.Equal(1, card.GetProperty("ordersCount").GetInt32());
        }
        finally
        {
            await CleanupAsync(orderId, seedRows);
        }
    }

    [Fact]
    public async Task Reconcile_AsManager_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Journals one committed fact row — the base of the fold (exactly what
    /// the live Sales path leaves behind; Stage 31 Крок 4: reconcile replays
    /// the journal, never sales."Orders"). Recipe shared with
    /// ReadModelRebuildTests.
    /// </summary>
    private async Task<OutboxMessage> SeedCommittedFactAsync(
        int orderId,
        int customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime commitMoment)
    {
        var payload = new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = customerId,
            TotalAmount = totalAmount,
            PointsRedeemed = pointsRedeemed,
            OccurredAt = commitMoment,
        };
        return await SeedRowAsync(payload, commitMoment);
    }

    /// <summary>
    /// Journals one Paid status-transition row — the fact that lets the fold
    /// rewrite an existing projection's status (the Medium-2 guard) and
    /// stamps the revenue date.
    /// </summary>
    private async Task<OutboxMessage> SeedPaidTransitionAsync(
        int orderId,
        int customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime transitionMoment)
    {
        var payload = new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = customerId,
            OldStatus = "Pending",
            NewStatus = "Paid",
            TotalAmount = totalAmount,
            PointsRedeemed = pointsRedeemed,
            OccurredAt = transitionMoment,
        };
        return await SeedRowAsync(payload, transitionMoment);
    }

    /// <summary>
    /// Writes one journal row the way the live publisher does. ProcessedAt is
    /// set so the HTTP drain must not redispatch the seeded row — reconcile
    /// reads it through the journal contract. The entity initializer assigns
    /// the Guid id, so it is known before SaveChanges.
    /// </summary>
    private async Task<OutboxMessage> SeedRowAsync<T>(T payload, DateTime moment)
    {
        var row = new OutboxMessage
        {
            // The journal filter matches the contract CLR full name.
            Type = typeof(T).FullName!,
            Payload = JsonSerializer.Serialize(payload, OutboxJson.Options),
            OccurredAt = moment,
            ProcessedAt = moment,
        };

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        db.OutboxMessages.Add(row);
        await db.SaveChangesAsync();
        return row;
    }

    /// <summary>
    /// Leaves the shared container clean: the seeded journal rows and every
    /// CustomerOrder projection carrying the seeded OrderId (the seeded one
    /// and anything reconcile created or touched for that order).
    /// </summary>
    private async Task CleanupAsync(int orderId, List<OutboxMessage> seedRows)
    {
        var seedIds = seedRows.Select(r => r.Id).ToList();
        using var scope = _fixture.Factory.Services.CreateScope();

        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await core.OutboxMessages
            .Where(m => seedIds.Contains(m.Id))
            .ExecuteDeleteAsync();

        var crm = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        await crm.CustomerOrders
            .Where(o => o.OrderId == orderId)
            .ExecuteDeleteAsync();
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> GetCardAsync(HttpClient client, int customerId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{customerId}");
}
