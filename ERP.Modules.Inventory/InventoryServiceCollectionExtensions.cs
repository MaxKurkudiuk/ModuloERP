using ERP.Contracts.Inventory;
using ERP.Modules.Inventory.Services;
using ERP.Modules.Inventory.Validators;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.Modules.Inventory;

/// <summary>
/// Shared DI registration for the Inventory module (Stage 32 Крок 2): one
/// composition point used by both the monolith host (<c>ERP.API</c>) and the
/// extracted <c>ERP.Services.Inventory</c> process, so the two hosts cannot
/// drift in which services/validators are registered.
/// </summary>
public static class InventoryServiceCollectionExtensions
{
    public static IServiceCollection AddInventoryModule(this IServiceCollection services)
    {
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IStockMovementExportService, StockMovementExportService>();
        // Stage 31 Крок 4: warehouse/stock reads behind a contract. Purchasing
        // injects IInventoryReader instead of InventoryDbContext; the
        // in-process implementation becomes an HTTP client at Stage 32/34.
        services.AddScoped<IInventoryReader, InventoryReader>();
        // Stage 30 (Крок 5): stock write services shared by the legacy MediatR
        // handlers and the integration consumers.
        services.AddScoped<IStockReceiptService, StockReceiptService>();
        services.AddScoped<IStockReturnService, StockReturnService>();
        // Stage 31 Крок 3: one publish pattern for the Analytics read-model
        // facts (stock-level absolutes + movement records) shared by every
        // Inventory write path, plus the post-commit order-driven cascade.
        services.AddScoped<IStockFactPublisher, StockFactPublisher>();
        services.AddScoped<IOrderStockFactsPublisher, OrderStockFactsPublisher>();
        services.AddValidatorsFromAssemblyContaining<CreateWarehouseValidator>();
        return services;
    }
}