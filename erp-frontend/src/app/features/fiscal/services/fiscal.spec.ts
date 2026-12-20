import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { FiscalService } from './fiscal';

describe('FiscalService', () => {
  let service: FiscalService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(FiscalService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('passes the receipt query through to the request', () => {
    service.getReceipts({ provider: 1, status: 1, page: 2 }).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('fiscal/receipts'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('provider')).toBe('1');
    expect(req.request.params.get('status')).toBe('1');
    expect(req.request.params.get('page')).toBe('2');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 20 });
    http.verify();
  });

  it('sends no query params when no filters are set', () => {
    service.getReceipts().subscribe();

    const req = http.expectOne((r) => r.url.endsWith('fiscal/receipts'));
    expect(req.request.params.keys()).toHaveLength(0);
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    http.verify();
  });

  it('loads a single receipt', () => {
    service.getReceipt(7).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('fiscal/receipts/7'));
    expect(req.request.method).toBe('GET');
    req.flush({ id: 7 });
    http.verify();
  });

  it('reissues a receipt through its recorded provider', () => {
    service.reissueReceipt(7).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('fiscal/receipts/7/reissue'));
    expect(req.request.method).toBe('POST');
    req.flush({ id: 7, status: 0 });
    http.verify();
  });
});
