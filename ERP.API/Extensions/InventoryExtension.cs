using ERP.Modules.Inventory;

namespace ERP.API.Extensions;

/// <summary>
/// Host-level Inventory wiring. Since Stage 32 Крок 2 the actual service/
/// validator registrations live in <see cref="InventoryServiceCollectionExtensions.AddInventoryModule"/>
/// (ERP.Modules.Inventory) so the monolith and the extracted
/// <c>ERP.Services.Inventory</c> share one composition point.
/// </summary>
public static class InventoryExtension
{
    public static void ConfigureInventory(this WebApplicationBuilder builder)
        => builder.Services.AddInventoryModule();
}