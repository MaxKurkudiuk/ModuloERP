using ERP.Core.Data;
using ERP.Core.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<CatalogItemDto>> GetItemsAsync();
}

public class CatalogService(CoreDbContext db) : ICatalogService
{
    private readonly CoreDbContext _db = db;

    public async Task<IReadOnlyList<CatalogItemDto>> GetItemsAsync()
        => await _db.Items.AsNoTracking()
            .OrderBy(i => i.Name)
            .Select(i => new CatalogItemDto
            {
                Id = i.Id,
                Code = i.Code,
                Name = i.Name,
                BasePrice = i.BasePrice,
            })
            .ToListAsync();
}
