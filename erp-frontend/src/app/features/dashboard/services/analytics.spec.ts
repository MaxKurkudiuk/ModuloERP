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
});
