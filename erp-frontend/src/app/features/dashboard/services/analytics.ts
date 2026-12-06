import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  AnalyticsSummary,
  LowStockItem,
  OrdersByWarehouse,
  SalesDynamicsPoint,
} from '../models/dashboard.models';

@Injectable({
  providedIn: 'root',
})
export class AnalyticsService {
  private readonly api = inject(ApiService);

  getSummary(): Observable<AnalyticsSummary> {
    return this.api.get<AnalyticsSummary>('analytics/summary');
  }

  getLowStock(): Observable<LowStockItem[]> {
    return this.api.get<LowStockItem[]>('analytics/low-stock');
  }

  // Bounds are ISO strings (send "Z" for UTC); omitted values fall back to the
  // API's current-month window. `all` is a UI range value, never a grouping.
  getSalesDynamics(
    from?: string,
    to?: string,
    groupBy?: 'day' | 'month',
  ): Observable<SalesDynamicsPoint[]> {
    return this.api.get<SalesDynamicsPoint[]>('analytics/sales-dynamics', {
      from,
      to,
      groupBy,
    });
  }

  getOrdersByWarehouse(from?: string, to?: string): Observable<OrdersByWarehouse[]> {
    return this.api.get<OrdersByWarehouse[]>('analytics/orders-by-warehouse', {
      from,
      to,
    });
  }
}
