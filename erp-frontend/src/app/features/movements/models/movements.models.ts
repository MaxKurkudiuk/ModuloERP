// Domain models for the Movements journal.
// Mirror the backend DTOs in ERP.Modules.Inventory.DTOs
// (ASP.NET Core serializes them to camelCase JSON; enums arrive as numbers).

// Mirrors StockMovementType (0 = Inbound, 1 = Outbound, 2 = Transfer).
export enum MovementType {
  Inbound = 0,
  Outbound = 1,
  Transfer = 2,
}

// Mirrors StockMovementDto (GET /api/stocks/movements).
export interface StockMovement {
  id: number;
  type: MovementType;
  quantity: number;
  createdBy: string;
  createdAt: string;
  itemId: number;
  itemCode: string;
  itemName: string;
  sourceWarehouseId: number;
  sourceWarehouseName: string;
  targetWarehouseId: number | null;
  targetWarehouseName: string | null;
  reference: string | null;
}

// Mirrors PagedResult<StockMovementDto>.
export interface PagedMovements {
  items: StockMovement[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// Journal filters: null/empty means "no filter".
export interface MovementFilters {
  warehouseId: number | null;
  type: MovementType | null;
  fromDate: string; // yyyy-MM-dd from <input type="date">
  toDate: string; // yyyy-MM-dd from <input type="date">
}

// File format accepted by GET /api/stocks/movements/export.
export type ExportFormat = 'xlsx' | 'csv';
