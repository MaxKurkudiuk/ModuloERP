// Domain models for the Dashboard feature.
// Mirror the backend DTOs in ERP.Modules.Analytics.DTOs
// (ASP.NET Core serializes them to camelCase JSON).

// Mirrors AnalyticsSummaryDto (GET /api/analytics/summary).
export interface AnalyticsSummary {
  itemsCount: number;
  warehousesCount: number;
  activeOrdersThisMonth: number;
}

// Mirrors LowStockItemDto (GET /api/analytics/low-stock).
export interface LowStockItem {
  itemId: number;
  itemCode: string;
  itemName: string;
  warehouseId: number;
  warehouseName: string;
  quantity: number;
}

// Mirrors SalesDynamicsDto (GET /api/analytics/sales-dynamics).
// `period` is "yyyy-MM-dd" for day buckets and "yyyy-MM" for month buckets.
export interface SalesDynamicsPoint {
  period: string;
  ordersCount: number;
  revenue: number;
}

// Mirrors OrdersByWarehouseDto (GET /api/analytics/orders-by-warehouse).
export interface OrdersByWarehouse {
  warehouseId: number;
  warehouseName: string;
  orderCount: number;
  revenue: number;
}

// Bucket size for the sales-dynamics chart: the two API groupings plus the
// UI-only "all" range value, which never reaches the API as a groupBy.
export type ChartPeriod = 'day' | 'month' | 'all';
