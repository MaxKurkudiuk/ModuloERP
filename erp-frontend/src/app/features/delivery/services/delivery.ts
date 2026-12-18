import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  CreateShipmentRequest,
  DeliveryProvider,
  PagedResult,
  Shipment,
  ShipmentDetails,
  ShipmentQuery,
} from '../models/delivery.models';

@Injectable({
  providedIn: 'root',
})
export class DeliveryService {
  private readonly api = inject(ApiService);

  getShipments(query?: ShipmentQuery): Observable<PagedResult<Shipment>> {
    return this.api.get<PagedResult<Shipment>>(
      'delivery/shipments',
      query as Record<string, string | number | boolean | null | undefined>,
    );
  }

  getShipment(id: number): Observable<ShipmentDetails> {
    return this.api.get<ShipmentDetails>(`delivery/shipments/${id}`);
  }

  createShipment(shipment: CreateShipmentRequest): Observable<ShipmentDetails> {
    return this.api.post<ShipmentDetails>('delivery/shipments', shipment);
  }

  // Carrier status poll for a single shipment; the backend ships the order
  // automatically when the carrier reports Delivered.
  syncTracking(id: number): Observable<ShipmentDetails> {
    return this.api.post<ShipmentDetails>(`delivery/shipments/${id}/sync`, {});
  }

  // Sweeps every shipment still waiting for a carrier answer.
  syncAll(): Observable<{ syncedCount: number }> {
    return this.api.post<{ syncedCount: number }>('delivery/sync-all', {});
  }

  // Carrier registry for the UI selects; never exposes API keys.
  getProviders(): Observable<DeliveryProvider[]> {
    return this.api.get<DeliveryProvider[]>('delivery/providers');
  }
}
