using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Analytics.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: GET /api/analytics/read-models/status reports per-projection
// counts and checkpoint flags; a recorded projection error makes the projection
// unhealthy without hiding its rows. Since Stage 31 Крок 3 the payload also
// carries the journal delivery backlog (pending/failed rows) read through
// IIntegrationEventJournal - there is no source-schema lag counter anymore.
[Collection("integration")]
public class ReadModelStatusTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Status_AfterRebuild_ReportsCountsAndHealthyCheckpoints()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 2);

        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");

        var status = await client.GetFromJsonAsync<JsonElement>(
            "/api/analytics/read-models/status");

        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("checkedAt").ValueKind);

        var projections = status.GetProperty("projections").EnumerateArray().ToList();
        Assert.Equal(
            new[] { "Items", "Warehouses", "StockLevels", "StockMovements", "Orders" },
            projections.Select(p => p.GetProperty("name").GetString()).ToArray());

        Assert.All(projections, projection =>
        {
            Assert.True(projection.GetProperty("isInitialized").GetBoolean());
            Assert.True(projection.GetProperty("isHealthy").GetBoolean());
            Assert.NotEqual(
                JsonValueKind.Null, projection.GetProperty("lastSuccessAt").ValueKind);
            Assert.Equal(JsonValueKind.Null, projection.GetProperty("lastError").ValueKind);
        });

        // The rebuilt read models mirror the journal: the test's own rows are
        // back. (The counts themselves are journal-scoped, not source-table
        // counts - the shared journal carries superseded facts and rows whose
        // only history predates the contract era.)
        using var scope = _fixture.Factory.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

        Assert.True(await analytics.ItemReadModels.AnyAsync(i => i.ItemId == itemId));
        Assert.True(await analytics.StockLevelReadModels
            .AnyAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId));
        Assert.True(CountOf(projections, "StockLevels") > 0);
    }

    [Fact]
    public async Task Status_WithRecordedError_IsUnhealthyButStillReportsRows()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            var checkpoint = await db.ProjectionCheckpoints.SingleAsync(c => c.Name == "Items");
            checkpoint.LastError = "boom";
            await db.SaveChangesAsync();
        });

        try
        {
            var status = await client.GetFromJsonAsync<JsonElement>(
                "/api/analytics/read-models/status");
            var items = status.GetProperty("projections").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "Items");

            Assert.True(items.GetProperty("isInitialized").GetBoolean());
            Assert.False(items.GetProperty("isHealthy").GetBoolean());
            Assert.Equal("boom", items.GetProperty("lastError").GetString());
            Assert.True(items.GetProperty("count").GetInt32() > 0);
        }
        finally
        {
            // Leave the shared checkpoints healthy for the next test.
            await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
            {
                var checkpoint = await db.ProjectionCheckpoints.SingleAsync(c => c.Name == "Items");
                checkpoint.LastError = null;
                await db.SaveChangesAsync();
            });
        }
    }

    private static int CountOf(IReadOnlyList<JsonElement> projections, string name)
        => projections.Single(p => p.GetProperty("name").GetString() == name)
            .GetProperty("count").GetInt32();

    [Fact]
    public async Task Status_ReportsOutboxBacklog()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var pendingPayload = $"{{\"tag\":\"pending-{tag}\"}}";
        var failedPayload = $"{{\"tag\":\"failed-{tag}\"}}";

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            db.OutboxMessages.Add(new OutboxMessage
            {
                Type = "ERP.IntegrationTests.DoesNotExist",
                Payload = pendingPayload,
                MaxRetries = 5,
            });
            db.OutboxMessages.Add(new OutboxMessage
            {
                Type = "ERP.IntegrationTests.DoesNotExist",
                Payload = failedPayload,
                Retries = 5,
                MaxRetries = 5,
            });
            await db.SaveChangesAsync();
        }

        try
        {
            var status = await client.GetFromJsonAsync<JsonElement>(
                "/api/analytics/read-models/status");

            var outbox = status.GetProperty("outbox");
            Assert.True(outbox.GetProperty("pending").GetInt32() >= 1);
            Assert.True(outbox.GetProperty("failed").GetInt32() >= 1);
        }
        finally
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            await db.OutboxMessages
                .Where(m => m.Payload == pendingPayload || m.Payload == failedPayload)
                .ExecuteDeleteAsync();
        }
    }
}
