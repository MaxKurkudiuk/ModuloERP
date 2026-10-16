using ERP.Modules.Analytics.DTOs;

namespace ERP.Modules.Analytics.Services;

public interface IAnalyticsService
{
    Task<AnalyticsSummaryDto> GetSummaryAsync();
    Task<IReadOnlyList<LowStockItemDto>> GetLowStockAsync(int threshold);
}
