using ERP.Modules.Sales.Entities;
using System.Text.Json.Serialization;

namespace ERP.Modules.Sales.DTOs;

public class UpdateOrderStatusDto
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OrderStatus Status { get; set; }
}
