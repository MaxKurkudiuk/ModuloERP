// Domain models for the Inventory feature.
// Mirror the backend DTOs in ERP.Modules.Inventory.DTOs
// (ASP.NET Core serializes them to camelCase JSON).

// Mirrors WarehouseDto.
export interface Warehouse {
  id: number;
  name: string;
  location: string;
}

export interface CreateWarehouseRequest {
  name: string;
  location: string;
}

// Mirrors StockDto.
export interface StockRow {
  id: number;
  warehouseName: string;
  itemId: number;
  itemName: string;
  itemCode: string;
  quantity: number;
}

// Mirrors AdjustStockDto.
// Quantity is a signed delta: positive = receive, negative = write-off
// (the backend floors the resulting stock at 0).
export interface AdjustStockRequest {
  warehouseId: number;
  itemId: number;
  quantity: number;
}

// Mirrors TransferStockDto (atomic warehouse-to-warehouse move).
export interface TransferStockRequest {
  fromWarehouseId: number;
  toWarehouseId: number;
  itemId: number;
  quantity: number;
}
