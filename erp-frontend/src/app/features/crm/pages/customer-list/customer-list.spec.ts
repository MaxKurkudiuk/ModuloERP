import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';

import { AuthService } from '../../../../core/services/auth.service';
import { CustomerFormModal } from '../../components/customer-form-modal/customer-form-modal';
import {
  Customer,
  CustomerDetails,
  CustomerStatus,
  LoyaltyTier,
} from '../../models/crm.models';
import { CustomerList } from './customer-list';

describe('CustomerList', () => {
  let fixture: ComponentFixture<CustomerList>;
  let component: CustomerList;
  let http: HttpTestingController;
  let auth: AuthService;

  const row: Customer = {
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
    lastOrderAt: '2026-02-01T10:15:00Z',
    createdAt: '2026-01-01T00:00:00Z',
  };

  const details: CustomerDetails = {
    ...row,
    address: null,
    notes: null,
    pipelineAmount: 0,
    firstOrderAt: null,
    rfmScore: '345',
    updatedAt: '2026-02-01T00:00:00Z',
    loyalty: null,
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CustomerList],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    // Fake timers keep the search debounce from leaking a request between
    // tests (same setup as CustomerPicker's spec).
    vi.useFakeTimers();
    fixture = TestBed.createComponent(CustomerList);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    setRole('Admin');
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  function setRole(role: string): void {
    auth.currentUser.set({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'tester@example.com',
      role,
    });
  }

  function initialLoad(items: Customer[] = [row], totalCount = items.length): void {
    fixture.detectChanges();
    http
      .expectOne((r) => r.url.endsWith('crm/customers'))
      .flush({ items, totalCount, page: 1, pageSize: 20 });
    fixture.detectChanges();
  }

  function normalize(text: string): string {
    return text.replace(/\u00a0/g, ' ');
  }

  it('renders the customer row with Ukrainian labels', () => {
    initialLoad();

    const text = normalize(
      (fixture.nativeElement.querySelector('#table-customers') as HTMLElement).textContent ?? '',
    );
    expect(text).toContain('CUS-000007');
    expect(text).toContain('Іван Петренко');
    expect(text).toContain('+38 (067) 123-45-67');
    expect(text).toContain('Срібло');
    expect(text).toContain('Лояльний');
    expect(text).toContain('12 000 ₴');
    expect(text).toContain('Активний');
  });

  it('shows the empty state when the filter matches nothing', () => {
    initialLoad([], 0);

    expect(fixture.nativeElement.querySelector('#empty-customers')).not.toBeNull();
  });

  it('surfaces a load error', () => {
    fixture.detectChanges();
    http
      .expectOne((r) => r.url.endsWith('crm/customers'))
      .flush({}, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(
      (fixture.nativeElement.querySelector('#error-customers') as HTMLElement).textContent,
    ).toContain('Не вдалося завантажити клієнтів');
  });

  it('sends the search term and all three filters', () => {
    initialLoad();

    const search = fixture.nativeElement.querySelector('#input-customer-search') as HTMLInputElement;
    search.value = 'Іван';
    search.dispatchEvent(new Event('input'));

    component.onStatusChange({ target: { value: '0' } } as unknown as Event);
    http.expectOne((r) => r.url.endsWith('crm/customers')).flush({
      items: [row],
      totalCount: 1,
      page: 1,
      pageSize: 20,
    });

    component.onTierChange({ target: { value: '1' } } as unknown as Event);
    http.expectOne((r) => r.url.endsWith('crm/customers')).flush({
      items: [row],
      totalCount: 1,
      page: 1,
      pageSize: 20,
    });

    component.onRfmChange({ target: { value: 'Loyal' } } as unknown as Event);
    const req = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(req.request.params.get('query')).toBe('Іван');
    expect(req.request.params.get('status')).toBe('0');
    expect(req.request.params.get('tier')).toBe('1');
    expect(req.request.params.get('rfmSegment')).toBe('Loyal');
    expect(req.request.params.get('page')).toBe('1');
    req.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });
  });

  it('debounces the search before hitting the API', () => {
    initialLoad();

    const search = fixture.nativeElement.querySelector('#input-customer-search') as HTMLInputElement;
    search.value = 'Іван';
    search.dispatchEvent(new Event('input'));

    http.expectNone((r) => r.url.endsWith('crm/customers'));
    vi.advanceTimersByTime(300);

    const req = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(req.request.params.get('query')).toBe('Іван');
    req.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });
  });

  it('derives hasActiveFilters and resets every filter', () => {
    initialLoad();

    expect(component.hasActiveFilters()).toBe(false);

    component.onSearchInput({ target: { value: 'Іван' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.onStatusChange({ target: { value: '0' } } as unknown as Event);
    const statusReq = http.expectOne((r) => r.url.endsWith('crm/customers'));
    statusReq.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });

    component.resetFilters();
    const resetReq = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(resetReq.request.params.get('query')).toBeNull();
    expect(resetReq.request.params.get('status')).toBeNull();
    resetReq.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });

    expect(component.search()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('sorts on the server and flips the direction on a second click', () => {
    initialLoad();

    component.toggleSort('ltv');
    const first = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(first.request.params.get('sortBy')).toBe('ltv');
    expect(first.request.params.get('desc')).toBe('false');
    first.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });

    component.toggleSort('ltv');
    const second = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(second.request.params.get('desc')).toBe('true');
    second.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });
  });

  it('pages forward and back', () => {
    initialLoad([row], 25);

    component.nextPage();
    const next = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(next.request.params.get('page')).toBe('2');
    next.flush({ items: [row], totalCount: 25, page: 2, pageSize: 20 });

    component.previousPage();
    const previous = http.expectOne((r) => r.url.endsWith('crm/customers'));
    expect(previous.request.params.get('page')).toBe('1');
    previous.flush({ items: [row], totalCount: 25, page: 1, pageSize: 20 });
  });

  it('hides the create/edit controls from a warehouse worker', () => {
    setRole('WarehouseWorker');
    initialLoad();

    expect(fixture.nativeElement.querySelector('#btn-add-customer')).toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-customer-edit-7')).toBeNull();
  });

  it('loads the full card before opening the edit dialog', () => {
    initialLoad();

    component.openEdit(row);
    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7'));
    req.flush(details);

    expect(component.editing()?.id).toBe(7);
    expect(component.showForm()).toBe(true);
  });

  it('reloads the list after the dialog saves', () => {
    initialLoad();

    const modal = fixture.debugElement.query(By.directive(CustomerFormModal))
      .componentInstance as CustomerFormModal;
    modal.saved.emit(details);

    expect(component.showForm()).toBe(false);
    http
      .expectOne((r) => r.url.endsWith('crm/customers'))
      .flush({ items: [row], totalCount: 1, page: 1, pageSize: 20 });
  });
});
