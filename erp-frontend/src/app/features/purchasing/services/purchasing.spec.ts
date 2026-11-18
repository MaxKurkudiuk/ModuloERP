import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { PurchasingService } from './purchasing';

// The backend serves Purchasing under /api/purchasing; ApiService appends the
// endpoint to https://localhost:7001/api, so assertions match on the suffix.
describe('PurchasingService', () => {
  let service: PurchasingService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PurchasingService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function expectRequest(method: string, suffix: string) {
    const req = http.expectOne((r) => r.url.endsWith(suffix));
    expect(req.request.method).toBe(method);
    return req;
  }

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  // --- Suppliers -----------------------------------------------------------

  it('lists suppliers with filters and drops empty ones', () => {
    service.getSuppliers({ query: 'metal', active: true, page: 2, pageSize: 20 }).subscribe();
    const req = expectRequest('GET', 'purchasing/suppliers');
    expect(req.request.params.get('query')).toBe('metal');
    expect(req.request.params.get('active')).toBe('true');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('20');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 20 });

    // Unset filters never reach the URL.
    service.getSuppliers({ query: null, active: null }).subscribe();
    const bare = expectRequest('GET', 'purchasing/suppliers');
    expect(bare.request.params.keys()).toEqual([]);
    bare.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
  });

  it('keeps active=false (an inactive-suppliers filter)', () => {
    service.getSuppliers({ active: false }).subscribe();
    const req = expectRequest('GET', 'purchasing/suppliers');
    expect(req.request.params.get('active')).toBe('false');
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
  });

  it('fetches a supplier card', () => {
    service.getSupplier(5).subscribe();
    expectRequest('GET', 'purchasing/suppliers/5').flush({});
  });

  it('creates and updates suppliers', () => {
    const dto = {
      code: 'SUP-1',
      name: 'ТОВ Металоцентр',
      contactPerson: 'Іван',
      email: 'a@b.c',
      phone: '+38 (084) 342-23-12',
      address: 'Київ',
      paymentTermsDays: 14,
      deliveryTerms: 'Самовивіз',
      minOrderAmount: 1000,
      currency: 'UAH',
      leadTimeDays: 3,
      notes: '',
    };

    service.createSupplier(dto).subscribe();
    const post = expectRequest('POST', 'purchasing/suppliers');
    expect(post.request.body).toEqual(dto);
    post.flush({});

    service.updateSupplier(5, dto).subscribe();
    const put = expectRequest('PUT', 'purchasing/suppliers/5');
    expect(put.request.body).toEqual(dto);
    put.flush({});
  });

  it('deactivates a supplier (soft delete)', () => {
    service.deactivateSupplier(5).subscribe();
    expectRequest('DELETE', 'purchasing/suppliers/5').flush(null);
  });

  it('reads and upserts price-list rows', () => {
    service.getSupplierItems(5).subscribe();
    expectRequest('GET', 'purchasing/suppliers/5/items').flush([]);

    const row = { unitCost: 12.5, minOrderQuantity: 10, leadTimeDays: null };
    service.upsertSupplierItem(5, 7, row).subscribe();
    const put = expectRequest('PUT', 'purchasing/suppliers/5/items/7');
    expect(put.request.body).toEqual(row);
    put.flush({});

    service.deleteSupplierItem(5, 7).subscribe();
    expectRequest('DELETE', 'purchasing/suppliers/5/items/7').flush(null);
  });

  // --- Purchase orders -----------------------------------------------------

  it('lists purchase orders with every filter', () => {
    service
      .getOrders({
        status: 1,
        supplierId: 5,
        warehouseId: 3,
        fromDate: '2026-01-01',
        toDate: '2026-01-31',
        page: 1,
        pageSize: 50,
      })
      .subscribe();
    const req = expectRequest('GET', 'purchasing/orders');
    expect(req.request.params.get('status')).toBe('1');
    expect(req.request.params.get('supplierId')).toBe('5');
    expect(req.request.params.get('warehouseId')).toBe('3');
    expect(req.request.params.get('fromDate')).toBe('2026-01-01');
    expect(req.request.params.get('toDate')).toBe('2026-01-31');
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('pageSize')).toBe('50');
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 50 });
  });

  it('keeps status=0 (Draft) in the query string', () => {
    service.getOrders({ status: 0 }).subscribe();
    const req = expectRequest('GET', 'purchasing/orders');
    expect(req.request.params.get('status')).toBe('0');
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
  });

  it('fetches, creates and updates purchase orders', () => {
    service.getOrder(11).subscribe();
    expectRequest('GET', 'purchasing/orders/11').flush({});

    const dto = {
      supplierId: 5,
      warehouseId: 3,
      expectedDeliveryDate: '2026-02-01',
      notes: 'Терміново',
      items: [{ itemId: 7, quantity: 10, unitCost: 12.5 }],
    };

    service.createOrder(dto).subscribe();
    const post = expectRequest('POST', 'purchasing/orders');
    expect(post.request.body).toEqual(dto);
    post.flush({});

    service.updateOrder(11, dto).subscribe();
    const put = expectRequest('PUT', 'purchasing/orders/11');
    expect(put.request.body).toEqual(dto);
    put.flush({});
  });

  it('drives the status transitions with body-less POSTs', () => {
    const transitions: Array<[string, () => void]> = [
      ['purchasing/orders/11/order', () => service.markOrdered(11).subscribe()],
      ['purchasing/orders/11/cancel', () => service.cancelOrder(11).subscribe()],
      ['purchasing/orders/11/receive', () => service.receiveOrder(11).subscribe()],
      ['purchasing/orders/11/repost', () => service.repostOrder(11).subscribe()],
    ];

    for (const [suffix, call] of transitions) {
      call();
      const req = expectRequest('POST', suffix);
      expect(req.request.body).toBeNull();
      req.flush({});
    }
  });

  // --- Reorder rules -------------------------------------------------------

  it('lists reorder rules with filters', () => {
    service.getReorderRules({ active: true, warehouseId: 3, supplierId: 5 }).subscribe();
    const req = expectRequest('GET', 'purchasing/reorder-rules');
    expect(req.request.params.get('active')).toBe('true');
    expect(req.request.params.get('warehouseId')).toBe('3');
    expect(req.request.params.get('supplierId')).toBe('5');
    // A full filtered list, no paging.
    expect(req.request.params.has('page')).toBe(false);
    req.flush([]);
  });

  it('creates, updates and deactivates reorder rules', () => {
    const dto = {
      warehouseId: 3,
      itemId: 7,
      supplierId: 5,
      minQuantity: 10,
      targetQuantity: 50,
      isActive: true,
    };

    service.createReorderRule(dto).subscribe();
    const post = expectRequest('POST', 'purchasing/reorder-rules');
    expect(post.request.body).toEqual(dto);
    post.flush({});

    service.updateReorderRule(4, { ...dto, isActive: true }).subscribe();
    const put = expectRequest('PUT', 'purchasing/reorder-rules/4');
    expect(put.request.body).toEqual({ ...dto, isActive: true });
    put.flush({});

    service.deactivateReorderRule(4).subscribe();
    expectRequest('DELETE', 'purchasing/reorder-rules/4').flush(null);
  });

  it('reads suggestions and generates drafts', () => {
    service.getReorderSuggestions().subscribe();
    expectRequest('GET', 'purchasing/reorder/suggestions').flush([]);

    service.generateReorderDrafts().subscribe();
    const post = expectRequest('POST', 'purchasing/reorder/generate');
    expect(post.request.body).toBeNull();
    post.flush({});
  });
});
