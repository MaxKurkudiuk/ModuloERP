import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { CatalogItem } from '../../sales/models/sales.models';
import {
  AdjustStockRequest,
  CreateWarehouseRequest,
  StockRow,
  TransferStockRequest,
  Warehouse,
} from '../models/inventory.models';

@Injectable({
  providedIn: 'root',
})
export class InventoryService {
  private readonly api = inject(ApiService);

  getWarehouses(): Observable<Warehouse[]> {
    return this.api.get<Warehouse[]>('warehouses');
  }

  createWarehouse(warehouse: CreateWarehouseRequest): Observable<Warehouse> {
    return this.api.post<Warehouse>('warehouses', warehouse);
  }

  updateWarehouse(id: number, warehouse: CreateWarehouseRequest): Observable<Warehouse> {
    return this.api.put<Warehouse>(`warehouses/${id}`, warehouse);
  }

  deleteWarehouse(id: number): Observable<void> {
    return this.api.delete<void>(`warehouses/${id}`);
  }

  getStocks(warehouseId: number): Observable<StockRow[]> {
    return this.api.get<StockRow[]>(`stocks/${warehouseId}`);
  }

  adjustStock(dto: AdjustStockRequest): Observable<StockRow> {
    return this.api.post<StockRow>('stocks/adjust', dto);
  }

  transferStock(dto: TransferStockRequest): Observable<StockRow> {
    return this.api.post<StockRow>('stocks/transfer', dto);
  }

  // Core catalog for the searchable item picker (same endpoint as the sales builder).
  getCatalogItems(): Observable<CatalogItem[]> {
    return this.api.get<CatalogItem[]>('items');
  }
}
