// Domain models for the Dashboard feature.
// Mirror the backend DTOs in ERP.Modules.Analytics.DTOs
// (ASP.NET Core serializes them to camelCase JSON).

// Mirrors AnalyticsSummaryDto (GET /api/analytics/summary).
export interface AnalyticsSummary {
  itemsCount: number;
  warehousesCount: number;
  activeOrdersThisMonth: number;
}
