using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<CatalogItemDto>> GetItemsAsync();
    Task<CatalogItemDto> CreateItemAsync(CreateItemDto dto);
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
    public async Task<CatalogItemDto> CreateItemAsync(CreateItemDto dto)
    {
        var code = dto.Code.Trim();
        var exists = await _db.Items.AnyAsync(i => i.Code.ToLower() == code.ToLower());
        if (exists)
        {
            throw new InvalidOperationException("Товар з таким артикулом уже існує.");
        }

        var item = new CoreItem
        {
            Code = code,
            Name = dto.Name.Trim(),
            BasePrice = dto.BasePrice,
        };
        _db.Items.Add(item);
        await _db.SaveChangesAsync();

        return new CatalogItemDto
        {
            Id = item.Id,
            Code = item.Code,
            Name = item.Name,
            BasePrice = item.BasePrice,
        };
    }
}
