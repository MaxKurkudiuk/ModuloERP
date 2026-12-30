using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.CRM.Data;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Finance.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.API.Extensions;

public static class DbContextExtension
{
    public static void ConfigureDbContext(this WebApplicationBuilder builder)
    {
        // Compose the connection string: base template from appsettings.json
        // + password from User Secrets ("DatabaseSettings:Password").
        var dbPassword = builder.Configuration["DatabaseSettings:Password"];
        if (string.IsNullOrEmpty(dbPassword))
        {
            throw new InvalidOperationException(
                "Database password is not configured. Set 'DatabaseSettings:Password' via User Secrets.");
        }

        var connectionString = new NpgsqlConnectionStringBuilder(
            builder.Configuration.GetConnectionString("DefaultConnection"))
        {
            Password = dbPassword
        }.ConnectionString;

        // Stage 32 Крок 3: the monolith's InventoryDbContext points at the
        // dedicated erp_inventory database (the same one ERP.Services.Inventory
        // owns) — both processes share one DB/schema; no two databases. The
        // registration itself is removed after Stage 33/38, when the monolith
        // stops serving Inventory. IsNullOrWhiteSpace (not ?? throw): a
        // present-but-empty value would otherwise reach NpgsqlConnectionStringBuilder,
        // which silently yields defaults instead of failing.
        var inventoryTemplate = builder.Configuration.GetConnectionString("Inventory");
        if (string.IsNullOrWhiteSpace(inventoryTemplate))
        {
            throw new InvalidOperationException(
                "'ConnectionStrings:Inventory' is not configured.");
        }

        var inventoryConnectionString = new NpgsqlConnectionStringBuilder(inventoryTemplate)
        {
            Password = dbPassword
        }.ConnectionString;

        builder.Services.AddDbContext<CoreDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(inventoryConnectionString));
        builder.Services.AddDbContext<SalesDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<CrmDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<FinanceDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<PurchasingDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<DeliveryDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<AnalyticsDbContext>(options => options.UseNpgsql(connectionString));
    }
}
