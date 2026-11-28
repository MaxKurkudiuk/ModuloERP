import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { AuthService } from '../../../../core/services/auth.service';
import {
  Customer,
  CustomerDetails,
  CustomerStatus,
  LoyaltyTier,
  LoyaltyTierInfo,
} from '../../models/crm.models';
import { CustomerPicker } from './customer-picker';

describe('CustomerPicker', () => {
  let fixture: ComponentFixture<CustomerPicker>;
  let component: CustomerPicker;
  let http: HttpTestingController;
  let auth: AuthService;

  const tiers: LoyaltyTierInfo[] = [
    { tier: LoyaltyTier.Bronze, name: 'Бронза', minLifetimeValue: 0, discountPercent: 0 },
    { tier: LoyaltyTier.Silver, name: 'Срібло', minLifetimeValue: 10000, discountPercent: 3 },
  ];

  const listCustomer: Customer = {
    id: 7,
    code: 'CUS-000007',
    name: 'Іван Петренко',
    phone: '+380671234567',
    email: null,
    status: CustomerStatus.Active,
    tier: LoyaltyTier.Silver,
    rfmSegment: 'Loyal',
    ordersCount: 4,
    totalSpent: 12000,
    lastOrderAt: null,
    createdAt: '2026-01-01T00:00:00Z',
  };

  const details: CustomerDetails = {
    id: 7,
    code: 'CUS-000007',
    name: 'Іван Петренко',
    phone: '+380671234567',
    email: null,
    address: null,
    notes: null,
    status: CustomerStatus.Active,
    ordersCount: 4,
    totalSpent: 12000,
    pipelineAmount: 0,
    firstOrderAt: null,
    lastOrderAt: null,
    rfmScore: '345',
    rfmSegment: 'Loyal',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-02-01T00:00:00Z',
    loyalty: {
      pointsBalance: 1250,
      tier: LoyaltyTier.Silver,
      totalEarned: 1250,
      totalRedeemed: 0,
      updatedAt: '2026-02-01T00:00:00Z',
    },
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CustomerPicker],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    vi.useFakeTimers();
    fixture = TestBed.createComponent(CustomerPicker);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  function flushTiers(): void {
    http
      .expectOne((r) => r.url.endsWith('crm/loyalty/tiers'))
      .flush(tiers);
  }

  function setRole(role: string): void {
    auth.currentUser.set({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'tester@example.com',
      role,
    });
  }

  it('loads the tier catalog on init', () => {
    fixture.detectChanges();
    flushTiers();

    expect(component.tiers()).toEqual(tiers);
  });

  it('debounces the search and renders matching customers', () => {
    fixture.detectChanges();
    flushTiers();

    const input = fixture.nativeElement.querySelector(
      '#customer-picker-search',
    ) as HTMLInputElement;
    input.value = 'Іван';
    input.dispatchEvent(new Event('input'));

    // No request before the debounce window elapses.
    http.expectNone((r) => r.url.endsWith('crm/customers'));
    vi.advanceTimersByTime(300);

    const req = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('query')).toBe('Іван');
    expect(req.request.params.get('pageSize')).toBe('10');
    req.flush({ items: [listCustomer], totalCount: 1, page: 1, pageSize: 10 });

    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('#customer-picker-option-7'),
    ).not.toBeNull();
  });

  it('selects a customer, loads the card and emits it', () => {
    fixture.detectChanges();
    flushTiers();

    let emitted: CustomerDetails | null | undefined;
    component.customerSelected.subscribe((value) => (emitted = value));

    component.select(listCustomer);
    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7'));
    req.flush(details);

    expect(component.control.value).toBe(7);
    expect(component.selected()?.id).toBe(7);
    expect(emitted?.id).toBe(7);

    fixture.detectChanges();
    const panel = fixture.nativeElement.querySelector('#customer-picker-selected');
    expect(panel).not.toBeNull();
    // uk-UA grouping uses a non-breaking space — normalize before comparing.
    const text = (panel.textContent as string).replace(/\u00a0/g, ' ');
    expect(text).toContain('Іван Петренко');
    expect(text).toContain('Срібло');
    expect(text).toContain('3%');
    expect(text).toContain('1 250');
  });

  it('loads a preselected customer from the bound control', () => {
    component.control.setValue(7);
    fixture.detectChanges();
    flushTiers();

    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7'));
    req.flush(details);

    expect(component.selected()?.id).toBe(7);
  });

  it('clears the selection and emits null', () => {
    fixture.detectChanges();
    flushTiers();
    component.select(listCustomer);
    http.expectOne((r) => r.url.endsWith('crm/customers/7')).flush(details);

    let emitted: CustomerDetails | null | undefined = details;
    component.customerSelected.subscribe((value) => (emitted = value));

    component.clearSelection();

    expect(component.control.value).toBeNull();
    expect(component.selected()).toBeNull();
    expect(emitted).toBeNull();
  });

  it('offers quick-create only to Admin and Manager', () => {
    fixture.detectChanges();
    flushTiers();

    setRole('WarehouseWorker');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#customer-picker-create')).toBeNull();

    setRole('Manager');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#customer-picker-create')).not.toBeNull();
  });

  it('explains a duplicate phone/email with a 409', () => {
    fixture.detectChanges();
    flushTiers();
    setRole('Admin');
    fixture.detectChanges();

    component.openCreate();
    component.createForm.setValue({
      name: 'Новий Клієнт',
      phone: '+38 (067) 123-45-67',
      email: '',
    });
    component.saveCustomer();

    const req = http.expectOne(
      (r) => r.url.endsWith('crm/customers') && r.method === 'POST',
    );
    expect(req.request.body).toEqual({
      name: 'Новий Клієнт',
      phone: '+38 (067) 123-45-67',
      email: null,
      address: null,
      notes: null,
    });
    req.flush(
      { message: 'Клієнт з таким телефоном уже існує.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(component.createError()).toContain('уже існує');
    expect(component.showCreate()).toBe(true);
  });

  it('selects the newly created customer', () => {
    fixture.detectChanges();
    flushTiers();
    setRole('Admin');
    fixture.detectChanges();

    component.openCreate();
    component.createForm.setValue({
      name: 'Новий Клієнт',
      phone: '+38 (067) 123-45-67',
      email: '',
    });
    component.saveCustomer();

    const created: CustomerDetails = { ...details, id: 8, code: 'CUS-000008', name: 'Новий Клієнт' };
    http
      .expectOne((r) => r.url.endsWith('crm/customers') && r.method === 'POST')
      .flush(created);

    expect(component.showCreate()).toBe(false);
    expect(component.control.value).toBe(8);
    expect(component.selected()?.id).toBe(8);
  });
});
