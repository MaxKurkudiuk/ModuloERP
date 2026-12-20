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

        builder.Services.AddDbContext<CoreDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<SalesDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<CrmDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<FinanceDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<PurchasingDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<DeliveryDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddDbContext<AnalyticsDbContext>(options => options.UseNpgsql(connectionString));
    }
}
