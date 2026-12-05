using ERP.Core.Data;
using ERP.Core.Events;
using ERP.Core.Services;
using ERP.Modules.Analytics.Data;
using ERP.Modules.CRM.Data;
using ERP.Modules.Finance.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 6: a pending outbox row is the durable source of a side effect
/// whose in-memory publish never happened (crash/restart between the business
/// commit and MediatR). The processor must still project it into Finance, CRM
/// and the Stage 22 read models.
/// </summary>
[Collection("integration")]
public class OutboxDurabilityTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task PendingCommittedEvent_IsProjectedAfterRestart()
    {
        var tag = Guid.NewGuid().ToString("N");
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        var orderId = await _fixture.SeedSalesOrderAsync(customerId, totalAmount: 240m);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await outbox.EnqueueAsync(typeof(OrderCommittedEvent).FullName!, new OrderCommittedEvent
            {
                OrderId = orderId,
                UserId = 1,
                CustomerId = customerId,
                CustomerName = $"Клієнт {tag}",
                CustomerPhone = "+380000000000",
                CustomerInfo = $"{{\"name\":\"Клієнт {tag}\",\"phone\":\"+380000000000\"}}",
                Subtotal = 240m,
                TotalAmount = 240m,
                CreatedAt = DateTime.UtcNow,
                Items = [],
            });
        }

        try
        {
            var attempted = await _fixture.Factory.Services
                .GetRequiredService<OutboxProcessor>()
                .RunOnceAsync();
            Assert.True(attempted >= 1);

            using var scope = _fixture.Factory.Services.CreateScope();
            var services = scope.ServiceProvider;

            Assert.True(await services.GetRequiredService<FinanceDbContext>()
                .Invoices.AnyAsync(i => i.OrderId == orderId));
            Assert.True(await services.GetRequiredService<CrmDbContext>()
                .CustomerOrders.AnyAsync(o => o.OrderId == orderId));
            Assert.True(await services.GetRequiredService<AnalyticsDbContext>()
                .OrderReadModels.AnyAsync(o => o.OrderId == orderId));
        }
        finally
        {
            await CleanupAsync(orderId, customerId);
        }
    }

    private async Task CleanupAsync(int orderId, int customerId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        await services.GetRequiredService<CoreDbContext>().OutboxMessages
            .Where(m => m.Payload.Contains($"\"orderId\":{orderId},"))
            .ExecuteDeleteAsync();

        var finance = services.GetRequiredService<FinanceDbContext>();
        var invoiceIds = await finance.Invoices
            .Where(i => i.OrderId == orderId)
            .Select(i => i.Id)
            .ToListAsync();
        await finance.InvoiceItems
            .Where(ii => invoiceIds.Contains(ii.InvoiceId))
            .ExecuteDeleteAsync();
        await finance.Invoices.Where(i => i.OrderId == orderId).ExecuteDeleteAsync();

        await services.GetRequiredService<AnalyticsDbContext>().OrderReadModels
            .Where(o => o.OrderId == orderId)
            .ExecuteDeleteAsync();
        await services.GetRequiredService<CrmDbContext>().CustomerOrders
            .Where(o => o.OrderId == orderId)
            .ExecuteDeleteAsync();
        await services.GetRequiredService<SalesDbContext>().Orders
            .Where(o => o.Id == orderId)
            .ExecuteDeleteAsync();
        await services.GetRequiredService<CrmDbContext>().Customers
            .Where(c => c.Id == customerId)
            .ExecuteDeleteAsync();
    }
}
