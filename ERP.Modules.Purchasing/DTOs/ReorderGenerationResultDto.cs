namespace ERP.Modules.Purchasing.DTOs;

// Result of POST /api/purchasing/reorder/generate: the Draft orders that were
// created plus every triggered rule that was skipped, with its reason.
public class ReorderGenerationResultDto
{
    public DateTime GeneratedAt { get; set; }
    public List<ReorderGeneratedOrderDto> CreatedOrders { get; set; } = new();
    public List<ReorderSkippedItemDto> SkippedItems { get; set; } = new();
}
