using ERP.Contracts.Core;
using ERP.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

/// <summary>
/// In-process <see cref="ICatalogReader"/> over <c>core."Items"</c> (Stage 31
/// Крок 4). The modular monolith shares one database, so this is a plain
/// read-only query; when Core becomes a separate service (Stage 32/34) the DI
/// registration in <c>CoreExtension</c> swaps this class for an HTTP client —
/// module code never changes. Registered scoped (the DbContext is scoped).
/// </summary>
public class CoreCatalogReader(CoreDbContext coreDb) : ICatalogReader
{
    public async Task<CatalogItemSnapshot?> GetItemAsync(
        int itemId, CancellationToken cancellationToken = default)
    {
        var item = await coreDb.Items
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);

        return item is null
            ? null
            : new CatalogItemSnapshot(item.Id, item.Code, item.Name, item.BasePrice);
    }

    public async Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(
        IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await coreDb.Items
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new CatalogItemSnapshot(i.Id, i.Code, i.Name, i.BasePrice))
            .ToListAsync(cancellationToken);
    }
}