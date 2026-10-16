import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { MovementType } from '../models/movements.models';
import { MovementsService } from './movements';

describe('MovementsService', () => {
  let service: MovementsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(MovementsService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('requests a page with filters as query params', () => {
    service
      .getMovements(2, 20, {
        warehouseId: 3,
        type: MovementType.Transfer,
        fromDate: '2026-10-01',
        toDate: '2026-10-16',
      })
      .subscribe();

    const req = http.expectOne((r) => r.url.endsWith('stocks/movements'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('20');
    expect(req.request.params.get('warehouseId')).toBe('3');
    expect(req.request.params.get('type')).toBe('2');
    expect(req.request.params.get('fromDate')).toBe(
      new Date('2026-10-01T00:00:00').toISOString(),
    );
    expect(req.request.params.get('toDate')).toBe(
      new Date('2026-10-16T23:59:59').toISOString(),
    );
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 20 });
    http.verify();
  });

  it('omits empty filters from the query', () => {
    service
      .getMovements(1, 20, { warehouseId: null, type: null, fromDate: '', toDate: '' })
      .subscribe();

    const req = http.expectOne((r) => r.url.endsWith('stocks/movements'));
    expect(req.request.params.has('warehouseId')).toBe(false);
    expect(req.request.params.has('type')).toBe(false);
    expect(req.request.params.has('fromDate')).toBe(false);
    expect(req.request.params.has('toDate')).toBe(false);
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    http.verify();
  });
});
