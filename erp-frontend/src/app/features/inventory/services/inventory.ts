import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';

// Mirrors ERP.Modules.Inventory.DTOs.WarehouseDto (ASP.NET serializes to camelCase).
export interface Warehouse {
  id: number;
  name: string;
  location: string;
}

export interface CreateWarehouseRequest {
  name: string;
  location: string;
}

// Mirrors ERP.Modules.Inventory.DTOs.StockDto.
export interface StockRow {
  id: number;
  warehouseName: string;
  itemId: number;
  itemName: string;
  itemCode: string;
  quantity: number;
}

// Mirrors ERP.Modules.Inventory.DTOs.AdjustStockDto.
// Quantity is a signed delta: positive = receive, negative = write-off
// (backend floors the resulting stock at 0).
export interface AdjustStockRequest {
  warehouseId: number;
  itemId: number;
  quantity: number;
}

@Injectable({
  providedIn: 'root',
})
export class InventoryService {
  constructor(private api: ApiService) {}

  getWarehouses(): Observable<Warehouse[]> {
    return this.api.get<Warehouse[]>('warehouses');
  }

  createWarehouse(warehouse: CreateWarehouseRequest): Observable<Warehouse> {
    return this.api.post<Warehouse>('warehouses', warehouse);
  }

  getStocks(warehouseId: number): Observable<StockRow[]> {
    return this.api.get<StockRow[]>(`stocks/${warehouseId}`);
  }

  adjustStock(dto: AdjustStockRequest): Observable<StockRow> {
    return this.api.post<StockRow>('stocks/adjust', dto);
  }
}
