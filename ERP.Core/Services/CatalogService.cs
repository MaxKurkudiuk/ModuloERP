using ERP.Contracts.Core;
using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using ERP.Core.Messaging;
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
    IEventPublisher publisher,
    ILogger<CatalogService> logger) : ICatalogService
{
    private readonly CoreDbContext _db = db;
    private readonly IEventPublisher _publisher = publisher;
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

        // Stage 23 + 30 Крок 6: the item is already committed, so a publish
        // failure must not turn a successful create into a 500. The contract
        // goes through IEventPublisher (decision D1: journaled in every mode);
        // the processor delivers it, and Analytics can still rebuild a lost
        // projection.
        try
        {
            await _publisher.PublishAsync(new ItemChangedIntegrationEvent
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
                "Failed to publish ItemChangedIntegrationEvent for item {ItemId}. " +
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
