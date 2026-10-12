import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { CatalogItem, CreateOrderRequest, OrderDetails } from '../models/sales.models';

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

  createOrder(order: CreateOrderRequest): Observable<OrderDetails> {
    return this.api.post<OrderDetails>('orders', order);
  }

  // Catalog for the order-builder dropdowns (id/code/name/price).
  getCatalogItems(): Observable<CatalogItem[]> {
    return this.api.get<CatalogItem[]>('items');
  }
}
