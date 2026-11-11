using ERP.Modules.Finance.Enums;
using System.Text.Json.Serialization;

namespace ERP.Modules.Finance.DTOs;

public class InvoiceDto
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int OrderId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerInfo { get; set; } = string.Empty;
    public string Currency { get; set; } = "UAH";
    public decimal ExchangeRate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TotalAmount { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public InvoiceStatus Status { get; set; }
    public DateTime IssuedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
