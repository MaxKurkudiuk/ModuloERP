import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { CatalogService } from './catalog';

describe('CatalogService', () => {
  let service: CatalogService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(CatalogService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('fetches the catalog list', () => {
    service.getItems().subscribe();

    const req = http.expectOne((r) => r.url.endsWith('items'));
    expect(req.request.method).toBe('GET');
    req.flush([]);
    http.verify();
  });

  it('posts a new item card', () => {
    service
      .createItem({ code: 'SKU-100', name: 'Test', basePrice: 10 })
      .subscribe();

    const req = http.expectOne((r) => r.url.endsWith('items'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ code: 'SKU-100', name: 'Test', basePrice: 10 });
    req.flush({ id: 100, code: 'SKU-100', name: 'Test', basePrice: 10 });
    http.verify();
  });
});
