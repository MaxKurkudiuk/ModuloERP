using ERP.Core.Data;
using ERP.Modules.Purchasing.Constants;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Purchasing.Services;

/// <summary>
/// Supplier directory and price lists (Stage 20).
/// Core is read-only here: catalog codes/names are joined for display and item
/// ids are validated, but nothing is ever written to core."Items".
/// </summary>
public class SupplierService(PurchasingDbContext purchasingDb, CoreDbContext coreDb) : ISupplierService
{
    private readonly PurchasingDbContext _purchasingDb = purchasingDb;
    private readonly CoreDbContext _coreDb = coreDb;

    public async Task<PagedResult<SupplierDto>> GetSuppliersAsync(SupplierQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _purchasingDb.Suppliers.AsNoTracking();

        if (query.Active.HasValue)
        {
            filtered = filtered.Where(s => s.IsActive == query.Active.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Query))
        {
            var term = $"%{query.Query.Trim()}%";
            filtered = filtered.Where(s =>
                EF.Functions.ILike(s.Name, term) ||
                EF.Functions.ILike(s.Code, term) ||
                EF.Functions.ILike(s.Email, term));
        }

        var total = await filtered.CountAsync();
        var items = await filtered
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new SupplierDto
            {
                Id = s.Id,
                Code = s.Code,
                Name = s.Name,
                ContactPerson = s.ContactPerson,
                Email = s.Email,
                Phone = s.Phone,
                PaymentTermsDays = s.PaymentTermsDays,
                Currency = s.Currency,
                LeadTimeDays = s.LeadTimeDays,
                MinOrderAmount = s.MinOrderAmount,
                IsActive = s.IsActive,
                UpdatedAt = s.UpdatedAt,
            })
            .ToListAsync();

        return new PagedResult<SupplierDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<SupplierDetailsDto?> GetSupplierAsync(int id)
    {
        var supplier = await _purchasingDb.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id);

        if (supplier is null)
        {
            return null;
        }

        var rows = await _purchasingDb.SupplierItems
            .AsNoTracking()
            .Where(i => i.SupplierId == id)
            .OrderByDescending(i => i.IsActive)
            .ThenBy(i => i.ItemId)
            .ToListAsync();

        return new SupplierDetailsDto
        {
            Id = supplier.Id,
            Code = supplier.Code,
            Name = supplier.Name,
            ContactPerson = supplier.ContactPerson,
            Email = supplier.Email,
            Phone = supplier.Phone,
            Address = supplier.Address,
            PaymentTermsDays = supplier.PaymentTermsDays,
            DeliveryTerms = supplier.DeliveryTerms,
            MinOrderAmount = supplier.MinOrderAmount,
            Currency = supplier.Currency,
            LeadTimeDays = supplier.LeadTimeDays,
            IsActive = supplier.IsActive,
            Notes = supplier.Notes,
            CreatedAt = supplier.CreatedAt,
            UpdatedAt = supplier.UpdatedAt,
            Items = await BuildItemDtosAsync(rows),
        };
    }

    public async Task<SupplierDto> CreateSupplierAsync(SaveSupplierDto dto)
    {
        var code = NormalizeCode(dto.Code);

        if (await _purchasingDb.Suppliers.AnyAsync(s => s.Code == code))
        {
            throw new InvalidOperationException("Постачальник з таким кодом уже існує.");
        }

        var supplier = new Supplier
        {
            Code = code,
            Name = dto.Name.Trim(),
            ContactPerson = dto.ContactPerson.Trim(),
            Email = dto.Email.Trim(),
            Phone = dto.Phone.Trim(),
            Address = dto.Address.Trim(),
            PaymentTermsDays = dto.PaymentTermsDays,
            DeliveryTerms = dto.DeliveryTerms.Trim(),
            MinOrderAmount = dto.MinOrderAmount,
            Currency = SupportedCurrencies.Normalize(dto.Currency),
            LeadTimeDays = dto.LeadTimeDays,
            Notes = dto.Notes.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        _purchasingDb.Suppliers.Add(supplier);
        await _purchasingDb.SaveChangesAsync();

        return ToDto(supplier);
    }

    public async Task<SupplierDto> UpdateSupplierAsync(int id, SaveSupplierDto dto)
    {
        var supplier = await _purchasingDb.Suppliers
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Постачальника з Id={id} не знайдено.");

        var code = NormalizeCode(dto.Code);
        if (await _purchasingDb.Suppliers.AnyAsync(s => s.Code == code && s.Id != id))
        {
            throw new InvalidOperationException("Постачальник з таким кодом уже існує.");
        }

        var currency = SupportedCurrencies.Normalize(dto.Currency);
        var currencyChanged = !string.Equals(supplier.Currency, currency, StringComparison.Ordinal);

        supplier.Code = code;
        supplier.Name = dto.Name.Trim();
        supplier.ContactPerson = dto.ContactPerson.Trim();
        supplier.Email = dto.Email.Trim();
        supplier.Phone = dto.Phone.Trim();
        supplier.Address = dto.Address.Trim();
        supplier.PaymentTermsDays = dto.PaymentTermsDays;
        supplier.DeliveryTerms = dto.DeliveryTerms.Trim();
        supplier.MinOrderAmount = dto.MinOrderAmount;
        supplier.Currency = currency;
        supplier.LeadTimeDays = dto.LeadTimeDays;
        supplier.Notes = dto.Notes.Trim();
        supplier.UpdatedAt = DateTime.UtcNow;

        // Price rows inherit the supplier currency; keep the invariant on edit.
        if (currencyChanged)
        {
            var priceRows = await _purchasingDb.SupplierItems
                .Where(i => i.SupplierId == id)
                .ToListAsync();
            foreach (var row in priceRows)
            {
                row.Currency = currency;
            }
        }

        await _purchasingDb.SaveChangesAsync();

        return ToDto(supplier);
    }

    public async Task DeactivateSupplierAsync(int id)
    {
        var supplier = await _purchasingDb.Suppliers
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Постачальника з Id={id} не знайдено.");

        // History wins over deletion: the row stays, orders keep their snapshots.
        // Deactivating the supplier also retires its prices so reorder cannot use them.
        var now = DateTime.UtcNow;
        supplier.IsActive = false;
        supplier.UpdatedAt = now;

        var priceRows = await _purchasingDb.SupplierItems
            .Where(i => i.SupplierId == id && i.IsActive)
            .ToListAsync();
        foreach (var row in priceRows)
        {
            row.IsActive = false;
            row.UpdatedAt = now;
        }

        await _purchasingDb.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<SupplierItemDto>> GetSupplierItemsAsync(int supplierId)
    {
        await EnsureSupplierExistsAsync(supplierId);

        var rows = await _purchasingDb.SupplierItems
            .AsNoTracking()
            .Where(i => i.SupplierId == supplierId)
            .OrderByDescending(i => i.IsActive)
            .ThenBy(i => i.ItemId)
            .ToListAsync();

        return await BuildItemDtosAsync(rows);
    }

    public async Task<SupplierItemDto> UpsertSupplierItemAsync(int supplierId, int itemId, UpsertSupplierItemDto dto)
    {
        var supplier = await _purchasingDb.Suppliers
            .FirstOrDefaultAsync(s => s.Id == supplierId)
            ?? throw new KeyNotFoundException($"Постачальника з Id={supplierId} не знайдено.");

        // ItemId is a logical reference to core."Items"; validate it exists.
        var itemExists = await _coreDb.Items.AnyAsync(i => i.Id == itemId);
        if (!itemExists)
        {
            throw new KeyNotFoundException($"Товар з Id={itemId} не знайдено в каталозі.");
        }

        var row = await _purchasingDb.SupplierItems
            .FirstOrDefaultAsync(i => i.SupplierId == supplierId && i.ItemId == itemId);

        if (row is null)
        {
            row = new SupplierItem
            {
                SupplierId = supplierId,
                ItemId = itemId,
            };
            _purchasingDb.SupplierItems.Add(row);
        }

        row.UnitCost = dto.UnitCost;
        row.MinOrderQuantity = dto.MinOrderQuantity;
        row.LeadTimeDays = dto.LeadTimeDays;
        row.Currency = supplier.Currency; // One currency per supplier in Stage 20.
        row.IsActive = true;
        row.UpdatedAt = DateTime.UtcNow;

        await _purchasingDb.SaveChangesAsync();

        return (await BuildItemDtosAsync([row])).Single();
    }

    public async Task DeactivateSupplierItemAsync(int supplierId, int itemId)
    {
        var row = await _purchasingDb.SupplierItems
            .FirstOrDefaultAsync(i => i.SupplierId == supplierId && i.ItemId == itemId)
            ?? throw new KeyNotFoundException("Позицію прайс-листа не знайдено.");

        row.IsActive = false;
        row.UpdatedAt = DateTime.UtcNow;
        await _purchasingDb.SaveChangesAsync();
    }

    private async Task EnsureSupplierExistsAsync(int supplierId)
    {
        var exists = await _purchasingDb.Suppliers.AnyAsync(s => s.Id == supplierId);
        if (!exists)
        {
            throw new KeyNotFoundException($"Постачальника з Id={supplierId} не знайдено.");
        }
    }

    private async Task<List<SupplierItemDto>> BuildItemDtosAsync(IEnumerable<SupplierItem> rows)
    {
        var list = rows.ToList();
        var itemIds = list.Select(r => r.ItemId).Distinct().ToList();

        Dictionary<int, (string Code, string Name)> catalog;
        if (itemIds.Count == 0)
        {
            catalog = new();
        }
        else
        {
            catalog = await _coreDb.Items
                .AsNoTracking()
                .Where(i => itemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.Code, i.Name })
                .ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name));
        }

        return list.Select(row =>
        {
            var found = catalog.TryGetValue(row.ItemId, out var info);
            return new SupplierItemDto
            {
                ItemId = row.ItemId,
                ItemCode = found ? info.Code : "—",
                ItemName = found ? info.Name : "—",
                UnitCost = row.UnitCost,
                Currency = row.Currency,
                MinOrderQuantity = row.MinOrderQuantity,
                LeadTimeDays = row.LeadTimeDays,
                IsActive = row.IsActive,
                UpdatedAt = row.UpdatedAt,
            };
        }).ToList();
    }

    private static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    private static SupplierDto ToDto(Supplier supplier) => new()
    {
        Id = supplier.Id,
        Code = supplier.Code,
        Name = supplier.Name,
        ContactPerson = supplier.ContactPerson,
        Email = supplier.Email,
        Phone = supplier.Phone,
        PaymentTermsDays = supplier.PaymentTermsDays,
        Currency = supplier.Currency,
        LeadTimeDays = supplier.LeadTimeDays,
        MinOrderAmount = supplier.MinOrderAmount,
        IsActive = supplier.IsActive,
        UpdatedAt = supplier.UpdatedAt,
    };
}
