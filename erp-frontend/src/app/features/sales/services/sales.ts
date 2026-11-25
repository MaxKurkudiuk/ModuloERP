import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  CatalogItem,
  CreateOrderRequest,
  CustomerOrderRow,
  OrderDetails,
  OrderStatus,
} from '../models/sales.models';

@Injectable({
  providedIn: 'root',
})
export class SalesService {
  private readonly api = inject(ApiService);

  getOrders(): Observable<OrderDetails[]> {
    return this.api.get<OrderDetails[]>('orders');
  }

  getOrder(id: number): Observable<OrderDetails> {
    return this.api.get<OrderDetails>(`orders/${id}`);
  }

  // Order history for one customer (Stage 21.7 customer card). The Sales list
  // keeps the unfiltered getOrders(); Stage 21.9 adds the same query parameter
  // there when the order models are migrated.
  getCustomerOrders(customerId: number): Observable<CustomerOrderRow[]> {
    return this.api.get<CustomerOrderRow[]>('orders', { customerId });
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
