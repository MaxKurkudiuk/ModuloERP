using ERP.Core.Data;
using ERP.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 1: the outbox table and the scoped <see cref="IOutbox"/>
/// writer. These tests exercise the infrastructure directly; the write-path
/// wiring is covered by <c>OutboxEnqueueTests</c> in Step 3.
/// </summary>
[Collection("integration")]
public class OutboxInfrastructureTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private sealed record TestPayload(int OrderId, string Tag);

    [Fact]
    public async Task EnqueueAsync_PersistsPendingSerializedRow()
    {
        var tag = Guid.NewGuid().ToString("N");
        var type = typeof(TestPayload).FullName!;

        using var scope = _fixture.Factory.Services.CreateScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        await outbox.EnqueueAsync(type, new TestPayload(424242, tag));

        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await db.OutboxMessages
            .AsNoTracking()
            .SingleAsync(m => m.Type == type && m.Payload.Contains(tag));

        Assert.Null(row.ProcessedAt);
        Assert.Null(row.Error);
        Assert.Equal(0, row.Retries);
        Assert.Equal(5, row.MaxRetries);
        Assert.Contains("424242", row.Payload);
        Assert.True(row.OccurredAt <= DateTime.UtcNow.AddMinutes(1));

        // Keep the shared container clean: the processor tests must not pick
        // up this test-only payload type.
        await db.OutboxMessages.Where(m => m.Id == row.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task EnqueueAsync_RolledBackTransaction_LeavesNoRow()
    {
        var tag = Guid.NewGuid().ToString("N");

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await outbox.EnqueueAsync(
                typeof(TestPayload).FullName!, new TestPayload(1, tag));
            await transaction.RollbackAsync();
        }

        Assert.False(await db.OutboxMessages
            .AsNoTracking()
            .AnyAsync(m => m.Payload.Contains(tag)));
    }
}
