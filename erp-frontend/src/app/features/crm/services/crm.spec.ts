import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { CrmService } from './crm';

// ApiService appends the endpoint to https://localhost:7001/api, so assertions
// match on the suffix.
describe('CrmService', () => {
  let service: CrmService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(CrmService);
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

  // --- Customers -----------------------------------------------------------

  it('lists customers with filters and drops empty ones', () => {
    service
      .getCustomers({
        query: 'Іван',
        status: 0,
        tier: 1,
        rfmSegment: 'Champions',
        sortBy: 'ltv',
        desc: true,
        page: 2,
        pageSize: 10,
      })
      .subscribe();
    const req = expectRequest('GET', 'crm/customers');
    expect(req.request.params.get('query')).toBe('Іван');
    expect(req.request.params.get('status')).toBe('0');
    expect(req.request.params.get('tier')).toBe('1');
    expect(req.request.params.get('rfmSegment')).toBe('Champions');
    expect(req.request.params.get('sortBy')).toBe('ltv');
    expect(req.request.params.get('desc')).toBe('true');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('10');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 10 });

    service.getCustomers({ query: null, status: null }).subscribe();
    const bare = expectRequest('GET', 'crm/customers');
    expect(bare.request.params.keys()).toEqual([]);
    bare.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
  });

  it('fetches a customer card', () => {
    service.getCustomer(5).subscribe();
    expectRequest('GET', 'crm/customers/5').flush({});
  });

  it('creates and updates customers', () => {
    const dto = {
      name: 'Іван Петренко',
      phone: '+38 (067) 123-45-67',
      email: 'ivan@example.com',
      address: 'Київ',
      notes: null,
    };

    service.createCustomer(dto).subscribe();
    const post = expectRequest('POST', 'crm/customers');
    expect(post.request.body).toEqual(dto);
    post.flush({});

    service.updateCustomer(5, dto).subscribe();
    const put = expectRequest('PUT', 'crm/customers/5');
    expect(put.request.body).toEqual(dto);
    put.flush({});
  });

  it('patches the customer status', () => {
    service.updateStatus(5, { status: 2 }).subscribe();
    const req = expectRequest('PATCH', 'crm/customers/5/status');
    expect(req.request.body).toEqual({ status: 2 });
    req.flush({});
  });

  // --- Interactions --------------------------------------------------------

  it('reads and appends interactions', () => {
    service.getInteractions(5).subscribe();
    expectRequest('GET', 'crm/customers/5/interactions').flush([]);

    const dto = {
      type: 0,
      subject: 'Дзвінок щодо доставки',
      notes: null,
      occurredAt: null,
    };
    service.addInteraction(5, dto).subscribe();
    const post = expectRequest('POST', 'crm/customers/5/interactions');
    expect(post.request.body).toEqual(dto);
    post.flush({});
  });

  // --- Loyalty -------------------------------------------------------------

  it('reads the loyalty ledger and the tier catalog', () => {
    service.getLoyalty(5).subscribe();
    expectRequest('GET', 'crm/customers/5/loyalty').flush({});

    service.getLoyaltyTiers().subscribe();
    expectRequest('GET', 'crm/loyalty/tiers').flush([]);
  });

  it('adjusts points with a signed delta and a reason', () => {
    service.adjustPoints(5, { points: -150, reason: 'Ручна корекція' }).subscribe();
    const req = expectRequest('POST', 'crm/customers/5/points/adjust');
    expect(req.request.body).toEqual({ points: -150, reason: 'Ручна корекція' });
    req.flush({});
  });

  // --- Quote ---------------------------------------------------------------

  it('requests a live quote', () => {
    service.getQuote(5, { subtotal: 1200, redeemPoints: 100 }).subscribe();
    const req = expectRequest('POST', 'crm/customers/5/quote');
    expect(req.request.body).toEqual({ subtotal: 1200, redeemPoints: 100 });
    req.flush({});
  });

  // --- Discount rules ------------------------------------------------------

  it('lists, creates, updates and deactivates discount rules', () => {
    service.getDiscountRules().subscribe();
    expectRequest('GET', 'crm/discount-rules').flush([]);

    const dto = {
      name: 'Літня знижка',
      type: 0,
      value: 10,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: 500,
      validFrom: null,
      validTo: null,
      priority: 1,
      isActive: true,
    };

    service.createDiscountRule(dto).subscribe();
    const post = expectRequest('POST', 'crm/discount-rules');
    expect(post.request.body).toEqual(dto);
    post.flush({});

    service.updateDiscountRule(7, dto).subscribe();
    const put = expectRequest('PUT', 'crm/discount-rules/7');
    expect(put.request.body).toEqual(dto);
    put.flush({});

    service.deactivateDiscountRule(7).subscribe();
    expectRequest('DELETE', 'crm/discount-rules/7').flush(null);
  });

  // --- Maintenance ---------------------------------------------------------

  it('recalculates metrics for all customers and for one customer', () => {
    service.recalculateMetrics().subscribe();
    const all = expectRequest('POST', 'crm/customers/recalculate-metrics');
    expect(all.request.body).toEqual({});
    all.flush({ customersUpdated: 12 });

    service.recalculateCustomerMetrics(5).subscribe();
    const one = expectRequest('POST', 'crm/customers/5/recalculate-metrics');
    expect(one.request.body).toEqual({});
    one.flush(null);
  });

  it('reconciles the projection', () => {
    service.reconcile().subscribe();
    const req = expectRequest('POST', 'crm/customers/reconcile');
    expect(req.request.body).toEqual({});
    req.flush({ scanned: 0, created: 0, updated: 0, discrepancies: 0, messages: [] });
  });
});
