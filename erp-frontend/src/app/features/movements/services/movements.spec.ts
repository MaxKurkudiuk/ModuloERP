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

  it('exports movements as a blob with filters and format', () => {
    service
      .exportMovements(
        {
          warehouseId: 3,
          type: MovementType.Transfer,
          fromDate: '2026-10-01',
          toDate: '2026-10-16',
        },
        'xlsx',
      )
      .subscribe();

    const req = http.expectOne((r) => r.url.endsWith('stocks/movements/export'));
    expect(req.request.method).toBe('GET');
    expect(req.request.responseType).toBe('blob');
    expect(req.request.params.get('format')).toBe('xlsx');
    expect(req.request.params.get('warehouseId')).toBe('3');
    expect(req.request.params.get('type')).toBe('2');
    expect(req.request.params.get('fromDate')).toBe(
      new Date('2026-10-01T00:00:00').toISOString(),
    );
    expect(req.request.params.get('toDate')).toBe(
      new Date('2026-10-16T23:59:59').toISOString(),
    );
    // Paging is irrelevant for exports — the file holds the full filtered set.
    expect(req.request.params.has('page')).toBe(false);
    expect(req.request.params.has('pageSize')).toBe(false);
    req.flush(new Blob(['x']));
    http.verify();
  });

  it('omits empty filters from the export query', () => {
    service
      .exportMovements({ warehouseId: null, type: null, fromDate: '', toDate: '' }, 'csv')
      .subscribe();

    const req = http.expectOne((r) => r.url.endsWith('stocks/movements/export'));
    expect(req.request.params.get('format')).toBe('csv');
    expect(req.request.params.has('warehouseId')).toBe(false);
    expect(req.request.params.has('type')).toBe(false);
    expect(req.request.params.has('fromDate')).toBe(false);
    expect(req.request.params.has('toDate')).toBe(false);
    req.flush(new Blob(['x']));
    http.verify();
  });
});
