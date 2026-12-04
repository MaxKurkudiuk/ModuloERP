using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Events;
using ERP.Core.Services;
using ERP.Modules.Analytics.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 2: the polling publisher. The hosted loop is disabled in the
/// fixture (<c>Outbox:Enabled=false</c>); these tests call
/// <see cref="OutboxProcessor.RunOnceAsync"/> explicitly so each cycle is
/// deterministic.
/// </summary>
[Collection("integration")]
public class OutboxProcessorTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task RunOnceAsync_PublishesPendingRowAndMarksProcessed()
    {
        var (itemId, tag) = await SeedItemAndEnqueueAsync();

        var processor = _fixture.Factory.Services.GetRequiredService<OutboxProcessor>();
        var attempted = await processor.RunOnceAsync();

        Assert.True(attempted >= 1);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await db.OutboxMessages
            .AsNoTracking()
            .SingleAsync(m =>
                m.Type == typeof(ItemChangedEvent).FullName && m.Payload.Contains(tag));

        Assert.NotNull(row.ProcessedAt);
        Assert.Null(row.Error);
        Assert.Equal(0, row.Retries);

        // The Analytics handler ran inline (Analytics:ProjectionMode=Inline),
        // proving the message was actually published through MediatR.
        var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var read = await analytics.ItemReadModels
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.ItemId == itemId);

        Assert.NotNull(read);
        Assert.Equal($"Товар {tag}", read!.Name);

        await db.OutboxMessages.Where(m => m.Payload.Contains(tag)).ExecuteDeleteAsync();
        await analytics.ItemReadModels.Where(i => i.ItemId == itemId).ExecuteDeleteAsync();
        await db.Items.Where(i => i.Id == itemId).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task RunOnceAsync_UnknownType_IncrementsRetriesAndKeepsRow()
    {
        var tag = Guid.NewGuid().ToString("N");
        const string unknownType = "ERP.IntegrationTests.DoesNotExist";

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(unknownType, new { Tag = tag });
        }

        var processor = _fixture.Factory.Services.GetRequiredService<OutboxProcessor>();
        await processor.RunOnceAsync();

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var row = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(m => m.Type == unknownType && m.Payload.Contains(tag));

            Assert.Null(row.ProcessedAt);
            Assert.Equal(1, row.Retries);
            Assert.NotNull(row.Error);
            Assert.Contains("Не вдалося знайти тип", row.Error);

            await db.OutboxMessages.Where(m => m.Id == row.Id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task RunOnceAsync_ExhaustedRow_DoesNotBlockOtherRows()
    {
        var exhaustedTag = Guid.NewGuid().ToString("N");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            db.OutboxMessages.Add(new OutboxMessage
            {
                Id = Guid.NewGuid(),
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
                Type = "ERP.IntegrationTests.DoesNotExist",
                Payload = $"{{\"tag\":\"{exhaustedTag}\"}}",
                Retries = 5,
                MaxRetries = 5,
            });
            await db.SaveChangesAsync();
        }

        var (itemId, tag) = await SeedItemAndEnqueueAsync();

        var processor = _fixture.Factory.Services.GetRequiredService<OutboxProcessor>();
        await processor.RunOnceAsync();

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var exhausted = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(m => m.Payload.Contains(exhaustedTag));

            Assert.Null(exhausted.ProcessedAt);
            Assert.Equal(5, exhausted.Retries);

            var valid = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(m =>
                    m.Type == typeof(ItemChangedEvent).FullName && m.Payload.Contains(tag));

            Assert.NotNull(valid.ProcessedAt);

            await db.OutboxMessages
                .Where(m => m.Payload.Contains(exhaustedTag) || m.Payload.Contains(tag))
                .ExecuteDeleteAsync();
            await scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>()
                .ItemReadModels.Where(i => i.ItemId == itemId).ExecuteDeleteAsync();
            await db.Items.Where(i => i.Id == itemId).ExecuteDeleteAsync();
        }
    }

    private async Task<(int ItemId, string Tag)> SeedItemAndEnqueueAsync()
    {
        var tag = Guid.NewGuid().ToString("N");

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var item = new CoreItem
        {
            Code = $"SKU-OB-{tag}",
            Name = $"Товар {tag}",
            BasePrice = 12m,
        };
        db.Items.Add(item);
        await db.SaveChangesAsync();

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

        return (item.Id, tag);
    }
}
