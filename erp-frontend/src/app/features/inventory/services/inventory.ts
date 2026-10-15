import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  AdjustStockRequest,
  CreateWarehouseRequest,
  StockRow,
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
}
