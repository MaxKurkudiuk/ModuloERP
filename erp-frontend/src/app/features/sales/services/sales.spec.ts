import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { OrderStatus } from '../models/sales.models';
import { SalesService } from './sales';

describe('SalesService', () => {
  let service: SalesService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(SalesService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('patches the order status as a numeric enum', () => {
    service.updateOrderStatus(7, OrderStatus.Paid).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('orders/7/status'));
    expect(req.request.method).toBe('PATCH');
    expect(req.request.body).toEqual({ status: OrderStatus.Paid });
    req.flush({ id: 7, status: OrderStatus.Paid });
    http.verify();
  });

  it('filters the order history by customer when an id is passed', () => {
    service.getOrders(7).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('orders'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('customerId')).toBe('7');
    req.flush([]);
    http.verify();
  });

  it('lists every order when no customer filter is passed', () => {
    service.getOrders().subscribe();

    const req = http.expectOne((r) => r.url.endsWith('orders'));
    expect(req.request.params.has('customerId')).toBe(false);
    req.flush([]);
    http.verify();
  });
});
