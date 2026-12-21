import { TestBed } from '@angular/core/testing';
import {
  HttpClientTestingModule,
  HttpTestingController,
} from '@angular/common/http/testing';

import { ApiService } from './api.service';

// The runtime-config global (public/config.js, rewritten at container start
// from ERP_API_URL — Stage 29 Крок 4) is read when ApiService is constructed.
// Without it (host dev workflow, these specs) the dev default applies.
describe('ApiService base URL', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    delete (globalThis as { __ERP_API_URL__?: string }).__ERP_API_URL__;
  });

  it('falls back to the dev default when no runtime config is present', () => {
    const service = TestBed.inject(ApiService);

    service.get('orders').subscribe();

    const request = httpMock.expectOne(
      (req) => req.url === 'https://localhost:7001/api/orders',
    );
    request.flush([]);
  });

  it('prefers the runtime config injected by the container', () => {
    (globalThis as { __ERP_API_URL__?: string }).__ERP_API_URL__ = '/api';
    const service = TestBed.inject(ApiService);

    service.get('orders').subscribe();

    const request = httpMock.expectOne((req) => req.url === '/api/orders');
    request.flush([]);
  });
});
