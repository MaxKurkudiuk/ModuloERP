using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Events;
using ERP.Core.Services;
using ERP.Modules.Analytics.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 5: <c>/api/core/outbox</c> is Admin-only. Covers list/filtering,
/// status counters, retry requeue, on-demand processing and archive cleanup.
/// Rows are tagged and removed in <c>finally</c> blocks because the integration
/// container is shared.
/// </summary>
[Collection("integration")]
public class OutboxAdminTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task OutboxEndpoints_WithoutToken_Return401()
    {
        using var anonymous = _fixture.Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/core/outbox")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/core/outbox/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync("/api/core/outbox/process-now", null)).StatusCode);
    }

    [Fact]
    public async Task OutboxEndpoints_AsManagerOrWorker_Return403()
    {
        var client = _fixture.Client;

        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/core/outbox")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/core/outbox/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/core/outbox/process-now", null)).StatusCode);

        await ReadModelTestSupport.LoginAsWorkerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/core/outbox")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync($"/api/core/outbox/{Guid.NewGuid()}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.DeleteAsync("/api/core/outbox/processed?olderThanDays=7")).StatusCode);
    }

    [Fact]
    public async Task List_FiltersByProcessedState()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var pendingId = Guid.NewGuid();
        var processedId = Guid.NewGuid();
        await SeedOutboxRowAsync(
            pendingId,
            $"ERP.IntegrationTests.Pending.{tag}",
            $"{{\"tag\":\"pending-{tag}\"}}");
        await SeedOutboxRowAsync(
            processedId,
            $"ERP.IntegrationTests.Processed.{tag}",
            $"{{\"tag\":\"processed-{tag}\"}}",
            processedAt: DateTime.UtcNow);

        try
        {
            var pending = await client.GetFromJsonAsync<JsonElement>(
                "/api/core/outbox?processed=false&pageSize=100");
            var pendingItems = pending.GetProperty("items").EnumerateArray().ToList();
            var pendingIds = pendingItems
                .Select(i => i.GetProperty("id").GetGuid())
                .ToList();

            Assert.Contains(pendingId, pendingIds);
            Assert.DoesNotContain(processedId, pendingIds);
            Assert.True(pending.GetProperty("totalCount").GetInt32() >= 1);
            Assert.All(pendingItems, item =>
                Assert.Equal(JsonValueKind.Null, item.GetProperty("processedAt").ValueKind));

            var processed = await client.GetFromJsonAsync<JsonElement>(
                "/api/core/outbox?processed=true&pageSize=100");
            var processedItems = processed.GetProperty("items").EnumerateArray().ToList();
            var processedIds = processedItems
                .Select(i => i.GetProperty("id").GetGuid())
                .ToList();

            Assert.Contains(processedId, processedIds);
            Assert.DoesNotContain(pendingId, processedIds);
            Assert.All(processedItems, item =>
                Assert.NotEqual(JsonValueKind.Null, item.GetProperty("processedAt").ValueKind));
        }
        finally
        {
            await DeleteRowsAsync(pendingId, processedId);
        }
    }

    [Fact]
    public async Task Status_ReportsCountersAndLastProcessed()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var pendingId = Guid.NewGuid();
        var processedId = Guid.NewGuid();
        await SeedOutboxRowAsync(
            pendingId,
            $"ERP.IntegrationTests.Pending.{tag}",
            $"{{\"tag\":\"pending-{tag}\"}}");
        await SeedOutboxRowAsync(
            processedId,
            $"ERP.IntegrationTests.Processed.{tag}",
            $"{{\"tag\":\"processed-{tag}\"}}",
            processedAt: DateTime.UtcNow);

        // A third row sits at the retry limit and counts as failed, not pending.
        var failedId = Guid.NewGuid();
        await SeedOutboxRowAsync(
            failedId,
            $"ERP.IntegrationTests.Failed.{tag}",
            $"{{\"tag\":\"failed-{tag}\"}}",
            retries: 5);

        try
        {
            var status = await client.GetFromJsonAsync<JsonElement>(
                "/api/core/outbox/status");

            Assert.True(status.GetProperty("pending").GetInt32() >= 1);
            Assert.True(status.GetProperty("failed").GetInt32() >= 1);
            Assert.True(status.GetProperty("processed").GetInt32() >= 1);
            Assert.NotEqual(JsonValueKind.Null,
                status.GetProperty("lastProcessedAt").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, status.GetProperty("checkedAt").ValueKind);
        }
        finally
        {
            await DeleteRowsAsync(pendingId, processedId, failedId);
        }
    }

    [Fact]
    public async Task Status_IncludesPerContextBusOutboxCounters()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        // Stage 30 Крок 4: the status endpoint gained a per-context list over
        // the MassTransit bus outbox tables. The shared factory runs InProcess
        // and nothing writes those tables in tests, so every context reports
        // zeros — the assertion pins the shape and the context list.
        var status = await client.GetFromJsonAsync<JsonElement>("/api/core/outbox/status");

        var contexts = status.GetProperty("contexts");
        Assert.Equal(JsonValueKind.Array, contexts.ValueKind);
        Assert.Equal(5, contexts.GetArrayLength());

        var expected = new[] { "core", "sales", "inventory", "finance", "purchasing" };
        var actual = contexts.EnumerateArray()
            .Select(c => c.GetProperty("context").GetString())
            .ToArray();
        Assert.Equal(expected, actual);

        foreach (var context in contexts.EnumerateArray())
        {
            Assert.True(context.GetProperty("pending").GetInt32() >= 0);
            Assert.True(context.GetProperty("failed").GetInt32() >= 0);
            // lastProcessedAt is null until a delivery service run leaves an
            // OutboxState behind; both shapes must deserialize.
            Assert.True(context.TryGetProperty("lastProcessedAt", out _));
        }
    }

    [Fact]
    public async Task Retry_RequeuesFailedRowAndProcessorDeliversIt()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        int itemId;
        Guid rowId;

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-OB-RT-{tag}",
                Name = $"Товар {tag}",
                BasePrice = 5m,
            };
            db.Items.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;

            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(typeof(ItemChangedEvent).FullName!, new ItemChangedEvent
            {
                ItemId = item.Id,
                Code = item.Code,
                Name = item.Name,
                BasePrice = item.BasePrice,
                ChangeType = ItemChangeType.Created,
                OccurredAt = DateTime.UtcNow,
            });

            var row = await db.OutboxMessages.SingleAsync(m => m.Payload.Contains(tag));
            row.Retries = row.MaxRetries;
            row.Error = "boom";
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        try
        {
            var response = await client.PostAsync($"/api/core/outbox/{rowId}/retry", null);
            response.EnsureSuccessStatusCode();

            // The response shows the row before delivery; the test HTTP client
            // drains a cycle right after the write, so the row is delivered by now.
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Pending", body.GetProperty("status").GetString());
            Assert.Equal(0, body.GetProperty("retries").GetInt32());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("error").ValueKind);

            using var scope = _fixture.Factory.Services.CreateScope();
            var row = await scope.ServiceProvider.GetRequiredService<CoreDbContext>()
                .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == rowId);
            Assert.NotNull(row.ProcessedAt);
            Assert.Null(row.Error);
            Assert.Equal(0, row.Retries);
        }
        finally
        {
            await DeleteItemRowsAsync(itemId, tag);
        }
    }

    [Fact]
    public async Task Retry_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var response = await client.PostAsync(
            $"/api/core/outbox/{Guid.NewGuid()}/retry", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ProcessNow_PublishesPendingRows()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        int itemId;
        Guid rowId;

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-OB-NOW-{tag}",
                Name = $"Товар {tag}",
                BasePrice = 7m,
            };
            db.Items.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;

            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(typeof(ItemChangedEvent).FullName!, new ItemChangedEvent
            {
                ItemId = item.Id,
                Code = item.Code,
                Name = item.Name,
                BasePrice = item.BasePrice,
                ChangeType = ItemChangeType.Created,
                OccurredAt = DateTime.UtcNow,
            });

            rowId = await db.OutboxMessages
                .Where(m => m.Payload.Contains(tag))
                .Select(m => m.Id)
                .SingleAsync();
        }

        try
        {
            var response = await client.PostAsync("/api/core/outbox/process-now", null);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("attempted").GetInt32() >= 1);

            using var scope = _fixture.Factory.Services.CreateScope();
            var row = await scope.ServiceProvider.GetRequiredService<CoreDbContext>()
                .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == rowId);
            Assert.NotNull(row.ProcessedAt);
        }
        finally
        {
            await DeleteItemRowsAsync(itemId, tag);
        }
    }

    [Fact]
    public async Task DeleteProcessed_RemovesOnlyOldProcessedRows()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var oldId = Guid.NewGuid();
        var freshId = Guid.NewGuid();

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            db.OutboxMessages.AddRange(
                new OutboxMessage
                {
                    Id = oldId,
                    Type = $"ERP.IntegrationTests.CleanupOld.{tag}",
                    Payload = $"{{\"tag\":\"old-{tag}\"}}",
                    ProcessedAt = DateTime.UtcNow.AddDays(-30),
                },
                new OutboxMessage
                {
                    Id = freshId,
                    Type = $"ERP.IntegrationTests.CleanupFresh.{tag}",
                    Payload = $"{{\"tag\":\"fresh-{tag}\"}}",
                    ProcessedAt = DateTime.UtcNow,
                });
            await db.SaveChangesAsync();
        }

        try
        {
            var response = await client.DeleteAsync(
                "/api/core/outbox/processed?olderThanDays=7");
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("deleted").GetInt32() >= 1);

            using var scope = _fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            Assert.False(await db.OutboxMessages.AnyAsync(m => m.Id == oldId));
            Assert.True(await db.OutboxMessages.AnyAsync(m => m.Id == freshId));
        }
        finally
        {
            await DeleteRowsAsync(oldId, freshId);
        }
    }

    [Fact]
    public async Task DeleteProcessed_NegativeDays_Returns400()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var response = await client.DeleteAsync(
            "/api/core/outbox/processed?olderThanDays=-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task SeedOutboxRowAsync(
        Guid id,
        string type,
        string payload,
        DateTime? processedAt = null,
        int retries = 0)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = id,
            Type = type,
            Payload = payload,
            ProcessedAt = processedAt,
            Retries = retries,
            MaxRetries = 5,
        });

        await db.SaveChangesAsync();
    }

    private async Task DeleteRowsAsync(params Guid[] ids)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await db.OutboxMessages.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync();
    }

    private async Task DeleteItemRowsAsync(int itemId, string tag)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        await services.GetRequiredService<CoreDbContext>().OutboxMessages
            .Where(m => m.Payload.Contains(tag))
            .ExecuteDeleteAsync();
        await services.GetRequiredService<AnalyticsDbContext>().ItemReadModels
            .Where(i => i.ItemId == itemId)
            .ExecuteDeleteAsync();
        await services.GetRequiredService<CoreDbContext>().Items
            .Where(i => i.Id == itemId)
            .ExecuteDeleteAsync();
    }
}
