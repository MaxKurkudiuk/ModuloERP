import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { DeliveryService } from './delivery';

describe('DeliveryService', () => {
  let service: DeliveryService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(DeliveryService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('passes the shipment query through to the request', () => {
    service.getShipments({ providerId: 1, status: 2, page: 2 }).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/shipments'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('providerId')).toBe('1');
    expect(req.request.params.get('status')).toBe('2');
    expect(req.request.params.get('page')).toBe('2');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 20 });
    http.verify();
  });

  it('sends no query params when no filters are set', () => {
    service.getShipments().subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/shipments'));
    expect(req.request.params.keys()).toHaveLength(0);
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    http.verify();
  });

  it('loads a single shipment with its tracking history', () => {
    service.getShipment(3).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/shipments/3'));
    expect(req.request.method).toBe('GET');
    req.flush({ id: 3, tracking: [] });
    http.verify();
  });

  it('posts a new shipment and returns its details', () => {
    const body = {
      orderId: 7,
      providerId: 1,
      senderCity: 'Львів',
      recipientCity: 'Київ',
      recipientAddress: 'Хрещатик, 1',
      recipientPhone: '0843422312',
      weightKg: 1.5,
      cost: 150,
    };
    service.createShipment(body).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/shipments'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(body);
    req.flush({ id: 3, orderId: 7 });
    http.verify();
  });

  it('syncs the tracking status of a single shipment', () => {
    service.syncTracking(3).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/shipments/3/sync'));
    expect(req.request.method).toBe('POST');
    req.flush({ id: 3 });
    http.verify();
  });

  it('sweeps all pending shipments', () => {
    service.syncAll().subscribe((result) => expect(result.syncedCount).toBe(4));

    const req = http.expectOne((r) => r.url.endsWith('delivery/sync-all'));
    expect(req.request.method).toBe('POST');
    req.flush({ syncedCount: 4 });
    http.verify();
  });

  it('loads the carrier registry', () => {
    service.getProviders().subscribe();

    const req = http.expectOne((r) => r.url.endsWith('delivery/providers'));
    expect(req.request.method).toBe('GET');
    req.flush([]);
    http.verify();
  });
});
