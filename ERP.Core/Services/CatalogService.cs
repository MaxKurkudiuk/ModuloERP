using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using ERP.Core.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Core.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<CatalogItemDto>> GetItemsAsync();
    Task<CatalogItemDto> CreateItemAsync(CreateItemDto dto);
}

public class CatalogService(
    CoreDbContext db,
    IOutbox outbox,
    ILogger<CatalogService> logger) : ICatalogService
{
    private readonly CoreDbContext _db = db;
    private readonly IOutbox _outbox = outbox;
    private readonly ILogger<CatalogService> _logger = logger;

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

        // Stage 23: the item is already committed, so an enqueue failure must
        // not turn a successful create into a 500. The processor delivers the
        // event; Analytics can still rebuild a lost projection.
        try
        {
            await _outbox.EnqueueAsync(typeof(ItemChangedEvent).FullName!, new ItemChangedEvent
            {
                ItemId = item.Id,
                Code = item.Code,
                Name = item.Name,
                BasePrice = item.BasePrice,
                ChangeType = ItemChangeType.Created,
                OccurredAt = DateTime.UtcNow,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to enqueue ItemChangedEvent for item {ItemId}. " +
                "The read model can be rebuilt later.",
                item.Id);
        }

        return new CatalogItemDto
        {
            Id = item.Id,
            Code = item.Code,
            Name = item.Name,
            BasePrice = item.BasePrice,
        };
    }
}
