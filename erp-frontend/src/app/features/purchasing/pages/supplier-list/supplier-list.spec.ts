import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import {
  PagedResult,
  SaveSupplierRequest,
  Supplier,
  SupplierDetails,
  SupplierQuery,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';
import { SupplierList } from './supplier-list';

const SAMPLE_SUPPLIER: Supplier = {
  id: 5,
  code: 'SUP-001',
  name: 'ТОВ Металоцентр',
  contactPerson: 'Іван Петренко',
  email: 'supplier@example.com',
  phone: '+38 (044) 123-45-67',
  paymentTermsDays: 14,
  currency: 'UAH',
  leadTimeDays: 3,
  minOrderAmount: 1000,
  isActive: true,
  updatedAt: '2026-11-01T10:00:00Z',
};

const SAMPLE_DETAILS: SupplierDetails = {
  ...SAMPLE_SUPPLIER,
  address: 'м. Київ, вул. Хрещатик 1',
  deliveryTerms: 'Самовивіз',
  notes: 'Працюємо за попереднім замовленням',
  createdAt: '2026-10-01T10:00:00Z',
  items: [],
};

function paged(items: Supplier[]): PagedResult<Supplier> {
  return { items, totalCount: items.length, page: 1, pageSize: 20 };
}

describe('SupplierList', () => {
  let component: SupplierList;
  let fixture: ComponentFixture<SupplierList>;

  let lastQuery: SupplierQuery | null = null;
  let lastCreate: SaveSupplierRequest | null = null;
  let lastUpdate: { id: number; body: SaveSupplierRequest } | null = null;
  let deletedId: number | null = null;
  let loadCount = 0;

  let suppliersStub: {
    getSuppliers: (query?: SupplierQuery) => Observable<PagedResult<Supplier>>;
    getSupplier: (id: number) => Observable<SupplierDetails>;
    createSupplier: (request: SaveSupplierRequest) => Observable<Supplier>;
    updateSupplier: (id: number, request: SaveSupplierRequest) => Observable<Supplier>;
    deactivateSupplier: (id: number) => Observable<void>;
  };

  beforeEach(async () => {
    lastQuery = null;
    lastCreate = null;
    lastUpdate = null;
    deletedId = null;
    loadCount = 0;

    suppliersStub = {
      getSuppliers: (query: SupplierQuery = {}) => {
        loadCount += 1;
        lastQuery = query;
        return of(paged([SAMPLE_SUPPLIER]));
      },
      getSupplier: () => of(SAMPLE_DETAILS),
      createSupplier: (request) => {
        lastCreate = request;
        return of({ ...SAMPLE_SUPPLIER, id: 99 });
      },
      updateSupplier: (id, request) => {
        lastUpdate = { id, body: request };
        return of({ ...SAMPLE_SUPPLIER, id });
      },
      deactivateSupplier: (id) => {
        deletedId = id;
        return of(undefined);
      },
    };

    await TestBed.configureTestingModule({
      imports: [SupplierList],
      providers: [
        { provide: PurchasingService, useValue: suppliersStub },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SupplierList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  function fillValidForm(): void {
    component.form.setValue({
      code: '  SUP-002  ',
      name: '  ТОВ Новий  ',
      contactPerson: ' Петро ',
      email: ' new@example.com ',
      phone: '+38 (044) 000-11-22',
      address: ' Львів ',
      paymentTermsDays: 7,
      deliveryTerms: ' Курʼєр ',
      minOrderAmount: 500,
      currency: 'USD',
      leadTimeDays: 5,
      notes: ' нотатка ',
    });
  }

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the first page with no filters on init', () => {
    expect(component.rows()).toHaveLength(1);
    expect(component.totalCount()).toBe(1);
    expect(lastQuery).toEqual({ query: null, active: null, page: 1, pageSize: 20 });
  });

  it('sends the trimmed search and resets paging', () => {
    component.page.set(3);
    component.onSearchInput({ target: { value: '  metal  ' } } as unknown as Event);
    component.applyFilters();

    expect(component.page()).toBe(1);
    expect(lastQuery?.query).toBe('metal');
  });

  it('maps the status filter to the active flag', () => {
    component.onActiveChange({ target: { value: 'inactive' } } as unknown as Event);
    expect(lastQuery?.active).toBe(false);

    component.onActiveChange({ target: { value: 'active' } } as unknown as Event);
    expect(lastQuery?.active).toBe(true);

    component.onActiveChange({ target: { value: 'all' } } as unknown as Event);
    expect(lastQuery?.active).toBeNull();
  });

  it('debounces the search before hitting the API', () => {
    vi.useFakeTimers();
    try {
      component.onSearchInput({ target: { value: '  metal  ' } } as unknown as Event);
      expect(lastQuery?.query).toBeNull();

      vi.advanceTimersByTime(300);
      expect(lastQuery?.query).toBe('metal');
      expect(component.page()).toBe(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('cancels a pending search when an instant control takes over', () => {
    vi.useFakeTimers();
    try {
      component.onSearchInput({ target: { value: 'metal' } } as unknown as Event);
      const before = loadCount;

      component.onActiveChange({ target: { value: 'inactive' } } as unknown as Event);
      expect(loadCount).toBe(before + 1);
      expect(lastQuery).toEqual({ query: 'metal', active: false, page: 1, pageSize: 20 });

      vi.advanceTimersByTime(300);
      expect(loadCount).toBe(before + 1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('derives hasActiveFilters and resets every filter', () => {
    vi.useFakeTimers();
    try {
      expect(component.hasActiveFilters()).toBe(false);

      component.onSearchInput({ target: { value: 'metal' } } as unknown as Event);
      expect(component.hasActiveFilters()).toBe(true);

      component.onActiveChange({ target: { value: 'inactive' } } as unknown as Event);
      component.resetFilters();

      expect(component.search()).toBe('');
      expect(component.activeFilter()).toBe('all');
      expect(component.hasActiveFilters()).toBe(false);
      expect(lastQuery).toEqual({ query: null, active: null, page: 1, pageSize: 20 });
    } finally {
      vi.useRealTimers();
    }
  });

  it('pages forward and back within bounds', () => {
    suppliersStub.getSuppliers = (query: SupplierQuery = {}) => {
      lastQuery = query;
      return of({
        items: [SAMPLE_SUPPLIER],
        totalCount: 45,
        page: query.page ?? 1,
        pageSize: 20,
      });
    };
    component.load();

    component.nextPage();
    expect(component.page()).toBe(2);
    expect(lastQuery?.page).toBe(2);

    component.nextPage();
    component.nextPage();
    expect(component.page()).toBe(3);

    component.previousPage();
    expect(component.page()).toBe(2);
    expect(component.rangeLabel()).toBe('21–40 з 45');
  });

  it('creates a supplier with trimmed fields', () => {
    component.openCreate();
    expect(component.showModal()).toBe(true);

    fillValidForm();
    component.save();

    expect(lastCreate).toEqual({
      code: 'SUP-002',
      name: 'ТОВ Новий',
      contactPerson: 'Петро',
      email: 'new@example.com',
      phone: '+38 (044) 000-11-22',
      address: 'Львів',
      paymentTermsDays: 7,
      deliveryTerms: 'Курʼєр',
      minOrderAmount: 500,
      currency: 'USD',
      leadTimeDays: 5,
      notes: 'нотатка',
    });
    expect(component.showModal()).toBe(false);
    expect(lastUpdate).toBeNull();
  });

  it('edits the full card fetched by id', () => {
    component.openEdit(SAMPLE_SUPPLIER);

    expect(component.editingId()).toBe(5);
    expect(component.form.controls.address.value).toBe(SAMPLE_DETAILS.address);
    expect(component.form.controls.notes.value).toBe(SAMPLE_DETAILS.notes);

    component.save();
    expect(lastUpdate?.id).toBe(5);
    expect(lastUpdate?.body.code).toBe('SUP-001');
    expect(lastCreate).toBeNull();
  });

  it('blocks an invalid form before calling the API', () => {
    component.openCreate();
    component.form.controls.code.setValue('');
    component.form.controls.currency.setValue('GBP');

    component.save();

    expect(lastCreate).toBeNull();
    expect(component.form.controls.code.touched).toBe(true);
  });

  it('rejects a non-Ukrainian email and a malformed phone', () => {
    component.openCreate();
    component.form.controls.email.setValue('not-an-email');
    component.form.controls.phone.setValue('abc');

    expect(component.form.controls.email.valid).toBe(false);
    expect(component.form.controls.phone.valid).toBe(false);

    // Empty optional fields stay valid (mirrors the backend's When(...) guards).
    component.form.controls.email.setValue('');
    component.form.controls.phone.setValue('');
    expect(component.form.controls.email.valid).toBe(true);
    expect(component.form.controls.phone.valid).toBe(true);
  });

  it('deactivates after confirmation and reloads', () => {
    component.askDelete(SAMPLE_SUPPLIER);
    expect(component.showDeleteModal()).toBe(true);

    component.confirmDelete();

    expect(deletedId).toBe(5);
    expect(component.showDeleteModal()).toBe(false);
    expect(lastQuery).not.toBeNull();
  });

  it('shows a load error banner instead of the table', async () => {
    suppliersStub.getSuppliers = () => throwError(() => new Error('offline'));
    component.load();
    fixture.detectChanges();

    expect(component.loadError()).toBe('Не вдалося завантажити постачальників.');
    const banner = fixture.nativeElement.querySelector('#error-suppliers') as HTMLElement | null;
    expect(banner?.textContent).toContain('Не вдалося завантажити постачальників.');
  });

  it('surfaces the backend validation message in the modal', () => {
    suppliersStub.createSupplier = () =>
      throwError(() => ({
        error: {
          errors: { Code: ['Постачальник з таким кодом уже існує.'] },
        },
      }));

    component.openCreate();
    fillValidForm();
    component.save();

    expect(component.saveError()).toBe('Постачальник з таким кодом уже існує.');
    expect(component.showModal()).toBe(true);
  });

  it('renders an empty state when the page has no rows', () => {
    component.rows.set([]);
    fixture.detectChanges();

    const empty = fixture.nativeElement.querySelector('#empty-suppliers') as HTMLElement | null;
    expect(empty?.textContent).toContain('Немає даних для відображення');
  });

  it('hides row actions for an inactive supplier', () => {
    component.rows.set([{ ...SAMPLE_SUPPLIER, isActive: false }]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#btn-supplier-edit-5')).toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-supplier-delete-5')).toBeNull();
    expect(
      (fixture.nativeElement.querySelector('#status-supplier-5') as HTMLElement).textContent,
    ).toContain('Неактивний');
  });
});
