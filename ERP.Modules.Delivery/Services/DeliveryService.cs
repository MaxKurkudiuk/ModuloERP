using ERP.Core.Exceptions;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.DTOs;
using ERP.Modules.Delivery.Entities;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Delivery.Options;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ERP.Modules.Delivery.Services;

/// <summary>
/// Delivery module orchestration (Stage 28 step 2): talks to the carrier
/// APIs, stores shipments/status history in the <c>delivery</c> schema and
/// mirrors the result onto the order through <see cref="ISalesService"/>.
/// </summary>
public class DeliveryService(
    DeliveryDbContext deliveryDb,
    ISalesService sales,
    INovaPoshtaApiService novaPoshta,
    IUkrposhtaApiService ukrposhta,
    IOptions<DeliveryOptions> options,
    ILogger<DeliveryService> logger) : IDeliveryService
{
    private readonly DeliveryDbContext _deliveryDb = deliveryDb;
    private readonly ISalesService _sales = sales;
    private readonly INovaPoshtaApiService _novaPoshta = novaPoshta;
    private readonly IUkrposhtaApiService _ukrposhta = ukrposhta;
    private readonly DeliveryOptions _options = options.Value;
    private readonly ILogger<DeliveryService> _logger = logger;

    public async Task<ShipmentDetailsDto> CreateShipmentAsync(CreateShipmentDto dto)
    {
        // Sales owns the order: a missing one surfaces as 404 through the
        // middleware, and its customer snapshot prefills the recipient name.
        var order = await _sales.GetOrderAsync(dto.OrderId);

        var provider = await _deliveryDb.DeliveryProviders
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == dto.ProviderId && p.IsActive)
            ?? throw new InvalidOperationException(
                $"Службу доставки з Id={dto.ProviderId} не знайдено або вона неактивна.");

        // One shipment per order (unique index): a repeat click must not create
        // a second carrier document.
        if (await _deliveryDb.Shipments.AnyAsync(s => s.OrderId == dto.OrderId))
        {
            throw new DuplicateResourceException($"Для замовлення {dto.OrderId} ТТН уже створено.");
        }

        var target = ResolveTarget(provider);
        var request = new DeliveryShipmentRequest
        {
            SenderCity = dto.SenderCity,
            RecipientCity = dto.RecipientCity,
            RecipientAddress = dto.RecipientAddress,
            RecipientName = string.IsNullOrWhiteSpace(dto.RecipientName)
                ? order.CustomerName
                : dto.RecipientName,
            RecipientPhone = dto.RecipientPhone,
            WeightKg = dto.WeightKg,
            Cost = dto.Cost,
            Currency = "UAH",
            Comment = dto.Comment,
        };

        var result = provider.Code == DeliveryProviderCode.NovaPoshta
            ? await _novaPoshta.CreateShipmentAsync(request, target)
            : await _ukrposhta.CreateShipmentAsync(request, target);

        if (result.TrackingNumber is { Length: > 100 } || result.ProviderShipmentId is { Length: > 100 })
        {
            throw new DeliveryApiException(
                $"{provider.Name} повернула занадто довгий номер ТТН (максимум 100 символів).");
        }

        var now = DateTime.UtcNow;
        var shipment = new Shipment
        {
            OrderId = dto.OrderId,
            ProviderId = provider.Id,
            ProviderShipmentId = result.ProviderShipmentId,
            TrackingNumber = result.TrackingNumber,
            Status = ShipmentStatus.Created,
            Cost = dto.Cost,
            Currency = "UAH",
            CreatedAt = now,
            UpdatedAt = now,
        };

        // The carrier already holds the document, so the local rows and the
        // order update are written together: if Sales refuses, the shipment
        // rolls back instead of leaving an orphan ТТН behind. Sales saves
        // through its own connection, so the one residual window left is a
        // failure after the Sales commit (the final SaveChanges or Commit
        // here): the order stays mirrored while the shipment rolls back. That
        // case is logged below and reconcilable with the next sync/creation.
        // ShippedAt stays null - Крок 4 stamps it on the Shipped transition.
        await using var transaction = await _deliveryDb.Database.BeginTransactionAsync();
        try
        {
            _deliveryDb.Shipments.Add(shipment);
            await _deliveryDb.SaveChangesAsync();

            _deliveryDb.ShipmentTrackings.Add(new ShipmentTracking
            {
                ShipmentId = shipment.Id,
                Status = ShipmentStatus.Created,
                StatusDescription = "ТТН створено",
                OccurredAt = now,
                CreatedAt = now,
            });

            await _sales.UpdateOrderDeliveryAsync(
                order.Id, shipment.TrackingNumber, provider.Id, dto.Cost,
                DeliveryStatus.Created, null);

            await _deliveryDb.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_Shipments_OrderId",
            })
        {
            // Two concurrent requests both passed the pre-check: the loser
            // still called the carrier (its document may exist), but the DB
            // unique index turns it into the documented 409.
            await transaction.RollbackAsync();
            _deliveryDb.ChangeTracker.Clear();
            _logger.LogWarning(
                "Паралельний запит уже створив ТТН для замовлення {OrderId}; документ у перевізника міг створитися.",
                order.Id);
            throw new DuplicateResourceException($"Для замовлення {dto.OrderId} ТТН уже створено.");
        }
        catch
        {
            await transaction.RollbackAsync();
            _deliveryDb.ChangeTracker.Clear();
            _logger.LogWarning(
                "Локальні дані ТТН для замовлення {OrderId} відкачено; документ у перевізника міг створитися.",
                order.Id);
            throw;
        }

        _logger.LogInformation("ТТН {TrackingNumber} створено для замовлення {OrderId} ({Provider}).",
            shipment.TrackingNumber, order.Id, provider.Name);

        return await GetShipmentAsync(shipment.Id);
    }

    public async Task<PagedResult<ShipmentDto>> GetShipmentsAsync(ShipmentQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var shipments = _deliveryDb.Shipments
            .AsNoTracking()
            .Include(s => s.Provider)
            .AsQueryable();

        if (query.OrderId.HasValue)
        {
            shipments = shipments.Where(s => s.OrderId == query.OrderId.Value);
        }

        if (query.ProviderId.HasValue)
        {
            shipments = shipments.Where(s => s.ProviderId == query.ProviderId.Value);
        }

        if (query.Status.HasValue)
        {
            shipments = shipments.Where(s => s.Status == query.Status.Value);
        }

        var totalCount = await shipments.CountAsync();

        var items = await shipments
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<ShipmentDto>
        {
            Items = items.Select(ToListDto).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<ShipmentDetailsDto> GetShipmentAsync(int id)
    {
        var shipment = await _deliveryDb.Shipments
            .AsNoTracking()
            .Include(s => s.Provider)
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Відвантаження з Id={id} не знайдено.");

        var tracking = await _deliveryDb.ShipmentTrackings
            .AsNoTracking()
            .Where(t => t.ShipmentId == id)
            .OrderByDescending(t => t.OccurredAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync();

        var details = ToDetailsDto(shipment);
        details.Tracking = tracking.Select(ToTrackingDto).ToList();
        return details;
    }

    public async Task<ShipmentDetailsDto> SyncTrackingStatusAsync(int shipmentId)
    {
        var shipment = await _deliveryDb.Shipments
            .Include(s => s.Provider)
            .FirstOrDefaultAsync(s => s.Id == shipmentId)
            ?? throw new KeyNotFoundException($"Відвантаження з Id={shipmentId} не знайдено.");

        if (string.IsNullOrWhiteSpace(shipment.ProviderShipmentId))
        {
            throw new InvalidOperationException(
                $"Для відвантаження {shipmentId} ще немає ідентифікатора у перевізника - синхронізація неможлива.");
        }

        var provider = shipment.Provider
            ?? throw new InvalidOperationException(
                $"Для відвантаження {shipmentId} не налаштовано службу доставки.");

        var target = ResolveTarget(provider);
        var report = provider.Code == DeliveryProviderCode.NovaPoshta
            ? await _novaPoshta.GetStatusAsync(shipment.ProviderShipmentId, target)
            : await _ukrposhta.GetStatusAsync(shipment.ProviderShipmentId, target);

        var now = DateTime.UtcNow;
        // Delivered/Cancelled are terminal: a stale or repeated poll must not
        // downgrade the shipment back to Created/InTransit.
        var status = shipment.Status is ShipmentStatus.Delivered or ShipmentStatus.Cancelled
                     && report.Status != shipment.Status
            ? shipment.Status
            : report.Status;

        // Same write pattern as creation: Sales refuses -> the local tracking
        // row rolls back. A commit failure after the Sales save is the same
        // documented residual window; the sweep clears the change tracker so a
        // rolled-back row cannot leak into the next shipment's SaveChanges.
        await using var transaction = await _deliveryDb.Database.BeginTransactionAsync();
        try
        {
            shipment.Status = status;
            shipment.LastSyncedAt = now;
            shipment.UpdatedAt = now;

            _deliveryDb.ShipmentTrackings.Add(new ShipmentTracking
            {
                ShipmentId = shipment.Id,
                Status = status,
                StatusDescription = Truncate(report.StatusDescription, 500),
                City = Truncate(report.City, 100),
                Warehouse = Truncate(report.Warehouse, 200),
                OccurredAt = report.OccurredAt,
                CreatedAt = now,
            });

            await _deliveryDb.SaveChangesAsync();

            // Mirror the delivery fields onto the order. The order's own status
            // moves to Shipped after the commit below (Крок 4) and only when
            // the carrier reports Delivered.
            await _sales.UpdateOrderDeliveryAsync(
                shipment.OrderId, shipment.TrackingNumber, shipment.ProviderId,
                shipment.Cost, MapToOrderDeliveryStatus(status), null);

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            _deliveryDb.ChangeTracker.Clear();
            _logger.LogWarning(
                "Синхронізацію відвантаження {ShipmentId} відкачено; статус у замовленні міг лишитися попереднім.",
                shipmentId);
            throw;
        }

        // Stage 28 Крок 4: a Delivered report ships the order. The transition
        // goes through Sales' own AllowedTransitions guard, so a non-Paid order
        // (e.g. Pending) is simply left alone and a manager can still ship it
        // manually. A failure here must never fail the sync response, and the
        // same-status no-op in UpdateOrderStatusAsync makes stale/repeated
        // Delivered polls harmless.
        if (status == ShipmentStatus.Delivered)
        {
            try
            {
                await _sales.UpdateOrderStatusAsync(shipment.OrderId, OrderStatus.Shipped);
                _logger.LogInformation(
                    "Замовлення {OrderId} переведено у Shipped після доставки відвантаження {ShipmentId}.",
                    shipment.OrderId, shipmentId);
            }
            catch (InvalidOrderStatusTransitionException)
            {
                // Expected, not an alarm: a non-Paid order (e.g. Pending)
                // cannot ship yet. The manager can still ship it manually
                // once the payment lands, so this stays at information level.
                _logger.LogInformation(
                    "Замовлення {OrderId} не переведено у Shipped: поточний статус не дозволяє цей перехід.",
                    shipment.OrderId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex,
                    "Не вдалося перевести замовлення {OrderId} у Shipped після доставки відвантаження {ShipmentId}.",
                    shipment.OrderId, shipmentId);
            }
        }

        _logger.LogInformation("Статус відвантаження {ShipmentId} оновлено: {Status}.",
            shipmentId, status);

        return await GetShipmentAsync(shipment.Id);
    }

    public async Task<int> SyncAllPendingAsync()
    {
        var pendingIds = await _deliveryDb.Shipments
            .AsNoTracking()
            .Where(s => s.Status == ShipmentStatus.Created
                || s.Status == ShipmentStatus.InTransit
                || s.Status == ShipmentStatus.Exception)
            .Select(s => s.Id)
            .ToListAsync();

        var synced = 0;
        foreach (var shipmentId in pendingIds)
        {
            try
            {
                await SyncTrackingStatusAsync(shipmentId);
                synced++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One carrier failure must not stop the sweep; the row keeps
                // its previous status and is retried on the next call.
                _deliveryDb.ChangeTracker.Clear();
                _logger.LogWarning(ex, "Синхронізація відвантаження {ShipmentId} не вдалася.", shipmentId);
            }
        }

        return synced;
    }

    public async Task<IReadOnlyList<DeliveryProviderDto>> GetProvidersAsync()
    {
        var providers = await _deliveryDb.DeliveryProviders
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync();

        return providers.Select(p => new DeliveryProviderDto
        {
            Id = p.Id,
            Code = p.Code,
            Name = p.Name,
            ApiUrl = p.ApiUrl,
            IsActive = p.IsActive,
            HasApiKey = HasKeyFor(p),
        }).ToList();
    }

    /// <summary>
    /// Configuration is the source of truth: when
    /// <c>Delivery:&lt;Carrier&gt;:BaseUrl</c> is set the typed client's base
    /// address is used (integration tests point it at their stub server), and
    /// the per-provider <c>ApiUrl</c> row only serves as a fallback. The key
    /// works the other way round - the row overrides configuration.
    /// </summary>
    private DeliveryApiTarget ResolveTarget(DeliveryProvider provider)
    {
        var carrier = provider.Code == DeliveryProviderCode.NovaPoshta
            ? _options.NovaPoshta
            : _options.Ukrposhta;

        var apiKey = !string.IsNullOrWhiteSpace(provider.ApiKey) ? provider.ApiKey : carrier.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var section = provider.Code == DeliveryProviderCode.NovaPoshta ? "NovaPoshta" : "Ukrposhta";
            throw new DeliveryApiException(
                $"API-ключ для {provider.Name} не налаштований. " +
                $"Додайте Delivery:{section}:ApiKey через User Secrets.");
        }

        var endpointUrl = string.IsNullOrWhiteSpace(carrier.BaseUrl) && !string.IsNullOrWhiteSpace(provider.ApiUrl)
            ? provider.ApiUrl
            : null;

        return new DeliveryApiTarget(apiKey, endpointUrl);
    }

    private bool HasKeyFor(DeliveryProvider provider)
        => !string.IsNullOrWhiteSpace(provider.ApiKey)
        || !string.IsNullOrWhiteSpace(provider.Code == DeliveryProviderCode.NovaPoshta
            ? _options.NovaPoshta.ApiKey
            : _options.Ukrposhta.ApiKey);

    private static DeliveryStatus MapToOrderDeliveryStatus(ShipmentStatus status) => status switch
    {
        ShipmentStatus.Created => DeliveryStatus.Created,
        ShipmentStatus.InTransit => DeliveryStatus.InTransit,
        ShipmentStatus.Delivered => DeliveryStatus.Delivered,
        ShipmentStatus.Exception => DeliveryStatus.Exception,
        ShipmentStatus.Cancelled => DeliveryStatus.Cancelled,
        _ => DeliveryStatus.None,
    };

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];

    private ShipmentDto ToListDto(Shipment shipment) => new()
    {
        Id = shipment.Id,
        OrderId = shipment.OrderId,
        ProviderId = shipment.ProviderId,
        ProviderName = shipment.Provider?.Name ?? string.Empty,
        ProviderCode = shipment.Provider?.Code ?? DeliveryProviderCode.NovaPoshta,
        TrackingNumber = shipment.TrackingNumber,
        ProviderShipmentId = shipment.ProviderShipmentId,
        Status = shipment.Status,
        Cost = shipment.Cost,
        Currency = shipment.Currency,
        CreatedAt = shipment.CreatedAt,
        LastSyncedAt = shipment.LastSyncedAt,
    };

    private ShipmentDetailsDto ToDetailsDto(Shipment shipment) => new()
    {
        Id = shipment.Id,
        OrderId = shipment.OrderId,
        ProviderId = shipment.ProviderId,
        ProviderName = shipment.Provider?.Name ?? string.Empty,
        ProviderCode = shipment.Provider?.Code ?? DeliveryProviderCode.NovaPoshta,
        TrackingNumber = shipment.TrackingNumber,
        ProviderShipmentId = shipment.ProviderShipmentId,
        Status = shipment.Status,
        Cost = shipment.Cost,
        Currency = shipment.Currency,
        CreatedAt = shipment.CreatedAt,
        UpdatedAt = shipment.UpdatedAt,
        LastSyncedAt = shipment.LastSyncedAt,
    };

    private static ShipmentTrackingDto ToTrackingDto(ShipmentTracking tracking) => new()
    {
        Id = tracking.Id,
        Status = tracking.Status,
        StatusDescription = tracking.StatusDescription,
        City = tracking.City,
        Warehouse = tracking.Warehouse,
        OccurredAt = tracking.OccurredAt,
    };
}
