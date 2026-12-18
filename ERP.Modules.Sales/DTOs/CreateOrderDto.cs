using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Sales.DTOs;

public class CreateOrderDto
{
    /// <summary>
    /// CRM customer (crm."Customers"). Sales resolves the name/phone snapshot,
    /// the discount and the points redemption through ICustomerDirectory, so the
    /// request only carries the id - the client cannot dictate prices.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "Оберіть клієнта для замовлення.")]
    public int CustomerId { get; set; }

    /// <summary>Loyalty points the customer wants to spend on this order.</summary>
    [Range(0, int.MaxValue, ErrorMessage = "Кількість балів не може бути від'ємною.")]
    public int RedeemPoints { get; set; }

    [Required]
    [MinLength(1, ErrorMessage = "Order must contain at least one item.")]
    public List<CreateOrderItemDto> Items { get; set; } = [];

    /// <summary>
    /// Warehouse the goods ship from. Sent to Inventory via OrderCreatedEvent (Stage 10);
    /// Sales never touches stock tables directly.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "Оберіть склад для відвантаження.")]
    public int WarehouseId { get; set; }

    /// <summary>
    /// Stage 28 (Крок 5): optional delivery prefill. ShippingProviderId points
    /// at delivery."DeliveryProviders" (plain int, no cross-schema FK) and
    /// DeliveryCost is the shipping amount the manager expects to pay. The ТТН
    /// itself is created later (after Paid) through ERP.Modules.Delivery, where
    /// both values may be overwritten. The provider id is a plain memo: its
    /// existence/active state is deliberately NOT checked here (Sales must not
    /// depend on Delivery); CreateShipmentAsync re-validates the carrier.
    /// </summary>
    public int? ShippingProviderId { get; set; }

    public decimal? DeliveryCost { get; set; }
}
