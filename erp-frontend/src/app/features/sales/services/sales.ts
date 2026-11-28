import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  CatalogItem,
  CreateOrderRequest,
  OrderDetails,
  OrderStatus,
} from '../models/sales.models';

@Injectable({
  providedIn: 'root',
})
export class SalesService {
  private readonly api = inject(ApiService);

  // Stage 21.9: the Sales list loads every order; the CRM customer card passes
  // the customer id to narrow the history server-side.
  getOrders(customerId?: number): Observable<OrderDetails[]> {
    return this.api.get<OrderDetails[]>('orders', { customerId });
  }

  getOrder(id: number): Observable<OrderDetails> {
    return this.api.get<OrderDetails>(`orders/${id}`);
  }

  createOrder(order: CreateOrderRequest): Observable<OrderDetails> {
    return this.api.post<OrderDetails>('orders', order);
  }

  updateOrderStatus(id: number, status: OrderStatus): Observable<OrderDetails> {
    return this.api.patch<OrderDetails>(`orders/${id}/status`, { status });
  }

  // Catalog for the order-builder dropdowns (id/code/name/price).
  getCatalogItems(): Observable<CatalogItem[]> {
    return this.api.get<CatalogItem[]>('items');
  }
}
