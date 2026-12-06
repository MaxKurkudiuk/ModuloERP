import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { AnalyticsService } from './analytics';

describe('AnalyticsService', () => {
  let service: AnalyticsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AnalyticsService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('fetches the KPI summary', () => {
    service.getSummary().subscribe((summary) => {
      expect(summary.itemsCount).toBe(4);
    });

    const req = http.expectOne((r) => r.url.endsWith('analytics/summary'));
    expect(req.request.method).toBe('GET');
    req.flush({ itemsCount: 4, warehousesCount: 2, activeOrdersThisMonth: 7 });
    http.verify();
  });

  it('fetches the low-stock warnings', () => {
    service.getLowStock().subscribe((rows) => {
      expect(rows).toHaveLength(1);
    });

    const req = http.expectOne((r) => r.url.endsWith('analytics/low-stock'));
    expect(req.request.method).toBe('GET');
    req.flush([
      {
        itemId: 4,
        itemCode: 'SKU-001',
        itemName: 'Ноутбук',
        warehouseId: 1,
        warehouseName: 'Main',
        quantity: 2,
      },
    ]);
    http.verify();
  });

  it('fetches sales dynamics with the requested window and grouping', () => {
    service.getSalesDynamics('2019-02-01', '2019-02-28', 'month').subscribe((rows) => {
      expect(rows).toHaveLength(1);
    });

    const req = http.expectOne((r) => r.url.endsWith('analytics/sales-dynamics'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('from')).toBe('2019-02-01');
    expect(req.request.params.get('to')).toBe('2019-02-28');
    expect(req.request.params.get('groupBy')).toBe('month');
    req.flush([{ period: '2019-02', ordersCount: 3, revenue: 240 }]);
    http.verify();
  });

  it('omits empty sales-dynamics parameters', () => {
    service.getSalesDynamics().subscribe((rows) => {
      expect(rows).toEqual([]);
    });

    const req = http.expectOne((r) => r.url.endsWith('analytics/sales-dynamics'));
    expect(req.request.params.keys()).toEqual([]);
    req.flush([]);
    http.verify();
  });

  it('fetches orders by warehouse', () => {
    service.getOrdersByWarehouse('2019-02-01', '2019-02-28').subscribe((rows) => {
      expect(rows[0].warehouseName).toBe('WH-1');
    });

    const req = http.expectOne((r) => r.url.endsWith('analytics/orders-by-warehouse'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('from')).toBe('2019-02-01');
    expect(req.request.params.get('to')).toBe('2019-02-28');
    expect(req.request.params.has('groupBy')).toBe(false);
    req.flush([{ warehouseId: 1, warehouseName: 'WH-1', orderCount: 2, revenue: 300 }]);
    http.verify();
  });
});
