import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import {
  SupplierDetails as SupplierDetailsModel,
  SupplierItem,
  UpsertSupplierItemRequest,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';
import { SupplierDetails } from './supplier-details';

const ACTIVE_ROW: SupplierItem = {
  itemId: 7,
  itemCode: 'SKU-007',
  itemName: 'Ноутбук',
  unitCost: 12999.5,
  currency: 'UAH',
  minOrderQuantity: 1,
  leadTimeDays: 3,
  isActive: true,
  updatedAt: '2026-11-01T10:00:00Z',
};

const INACTIVE_ROW: SupplierItem = {
  itemId: 8,
  itemCode: 'SKU-008',
  itemName: 'Мишка',
  unitCost: 250,
  currency: 'UAH',
  minOrderQuantity: 10,
  leadTimeDays: null,
  isActive: false,
  updatedAt: '2026-11-02T10:00:00Z',
};

const SAMPLE_DETAILS: SupplierDetailsModel = {
  id: 5,
  code: 'SUP-001',
  name: 'ТОВ Металоцентр',
  contactPerson: 'Іван Петренко',
  email: 'supplier@example.com',
  phone: '+38 (044) 123-45-67',
  address: 'м. Київ, вул. Хрещатик 1',
  paymentTermsDays: 14,
  deliveryTerms: 'Самовивіз',
  minOrderAmount: 1000,
  currency: 'UAH',
  leadTimeDays: 3,
  isActive: true,
  notes: 'Працюємо за попереднім замовленням',
  createdAt: '2026-10-01T10:00:00Z',
  updatedAt: '2026-11-01T10:00:00Z',
  items: [ACTIVE_ROW, INACTIVE_ROW],
};

const CATALOG: CatalogItem[] = [
  { id: 7, code: 'SKU-007', name: 'Ноутбук', basePrice: 15000 },
  { id: 9, code: 'SKU-009', name: 'Клавіатура', basePrice: 900 },
  { id: 10, code: 'SKU-010', name: 'Монітор', basePrice: 7000 },
];

describe('SupplierDetails', () => {
  let component: SupplierDetails;
  let fixture: ComponentFixture<SupplierDetails>;

  let requestedId: number | null = null;
  let lastUpsert:
    | { supplierId: number; itemId: number; body: UpsertSupplierItemRequest }
    | null = null;
  let lastDelete: { supplierId: number; itemId: number } | null = null;

  let purchasingStub: {
    getSupplier: (id: number) => Observable<SupplierDetailsModel>;
    upsertSupplierItem: (
      supplierId: number,
      itemId: number,
      request: UpsertSupplierItemRequest,
    ) => Observable<SupplierItem>;
    deleteSupplierItem: (supplierId: number, itemId: number) => Observable<void>;
  };

  beforeEach(async () => {
    requestedId = null;
    lastUpsert = null;
    lastDelete = null;

    purchasingStub = {
      getSupplier: (id) => {
        requestedId = id;
        return of(SAMPLE_DETAILS);
      },
      upsertSupplierItem: (supplierId, itemId, body) => {
        lastUpsert = { supplierId, itemId, body };
        return of({ ...ACTIVE_ROW, itemId, ...body });
      },
      deleteSupplierItem: (supplierId, itemId) => {
        lastDelete = { supplierId, itemId };
        return of(undefined);
      },
    };

    const catalogStub = {
      getItems: () => of(CATALOG),
    };

    const routeStub = {
      snapshot: {
        paramMap: {
          get: (key: string) => (key === 'id' ? '5' : null),
        },
      },
    };

    await TestBed.configureTestingModule({
      imports: [SupplierDetails],
      providers: [
        { provide: PurchasingService, useValue: purchasingStub },
        { provide: CatalogService, useValue: catalogStub },
        provideRouter([]),
        // Last on purpose: provideRouter registers its own ActivatedRoute, and
        // the later provider wins the token.
        { provide: ActivatedRoute, useValue: routeStub },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SupplierDetails);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the supplier from the route id', () => {
    expect(requestedId).toBe(5);
    expect(component.supplier()?.name).toBe('ТОВ Металоцентр');
    expect(component.loadError()).toBeNull();
  });

  it('renders the terms and every price row (active and retired)', () => {
    fixture.detectChanges();

    const rows = fixture.nativeElement.querySelectorAll(
      '#table-supplier-prices tbody tr',
    ) as NodeListOf<HTMLElement>;
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('SKU-007');
    expect(
      (fixture.nativeElement.querySelector('#status-price-8') as HTMLElement).textContent,
    ).toContain('Неактивна');
    expect(
      (fixture.nativeElement.querySelector('#section-supplier-terms') as HTMLElement).textContent,
    ).toContain('Самовивіз');
  });

  it('offers no actions on a retired price row', () => {
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#btn-price-edit-7')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-price-delete-7')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-price-edit-8')).toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-price-delete-8')).toBeNull();
  });

  it('excludes already-priced items from the picker and filters by search', () => {
    component.openAddItem();

    expect(component.catalogItems()).toHaveLength(3);
    expect(component.availableItems().map((i) => i.id)).toEqual([9, 10]);

    component.onItemSearchInput({ target: { value: 'sku-010' } } as unknown as Event);
    expect(component.availableItems().map((i) => i.id)).toEqual([10]);
  });

  it('requires a picked item before saving', () => {
    component.openAddItem();
    component.itemForm.setValue({ unitCost: 100, minOrderQuantity: 1, leadTimeDays: null });

    component.saveItem();

    expect(component.itemError()).toBe('Оберіть товар зі списку.');
    expect(lastUpsert).toBeNull();
  });

  it('upserts a price row with only the three editable fields', () => {
    component.openAddItem();
    component.onItemSelect({ target: { value: '9' } } as unknown as Event);
    component.itemForm.setValue({ unitCost: 125.5, minOrderQuantity: 5, leadTimeDays: 2 });

    component.saveItem();

    expect(lastUpsert).toEqual({
      supplierId: 5,
      itemId: 9,
      body: { unitCost: 125.5, minOrderQuantity: 5, leadTimeDays: 2 },
    });
    expect(component.showItemModal()).toBe(false);
  });

  it('sends null when the lead time is left empty', () => {
    component.openAddItem();
    component.onItemSelect({ target: { value: '10' } } as unknown as Event);
    component.itemForm.setValue({ unitCost: 50, minOrderQuantity: 1, leadTimeDays: null });

    component.saveItem();

    expect(lastUpsert?.body.leadTimeDays).toBeNull();
  });

  it('blocks a non-positive unit cost', () => {
    component.openAddItem();
    component.onItemSelect({ target: { value: '9' } } as unknown as Event);
    component.itemForm.setValue({ unitCost: 0, minOrderQuantity: 1, leadTimeDays: null });

    component.saveItem();

    expect(component.itemForm.controls.unitCost.valid).toBe(false);
    expect(lastUpsert).toBeNull();
  });

  it('retires a price row after confirmation and reloads', () => {
    component.askDeleteItem(ACTIVE_ROW);
    expect(component.showDeleteModal()).toBe(true);

    component.confirmDeleteItem();

    expect(lastDelete).toEqual({ supplierId: 5, itemId: 7 });
    expect(component.showDeleteModal()).toBe(false);
    expect(requestedId).toBe(5);
  });

  it('prefills the edit modal from the row', () => {
    component.openEditItem(ACTIVE_ROW);

    expect(component.editingItemId()).toBe(7);
    expect(component.editingItem()?.itemCode).toBe('SKU-007');
    expect(component.itemForm.controls.unitCost.value).toBe(12999.5);
    expect(component.itemForm.controls.minOrderQuantity.value).toBe(1);
  });

  it('reports a missing supplier for a 404', () => {
    purchasingStub.getSupplier = () => throwError(() => ({ status: 404 }));
    component.load();

    expect(component.loadError()).toBe('Постачальника не знайдено.');
    expect(component.isLoading()).toBe(false);
  });

  it('shows a banner and disables price editing for a deactivated supplier', () => {
    component.supplier.set({ ...SAMPLE_DETAILS, isActive: false });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#warning-supplier-inactive')).not.toBeNull();
    // The id sits on both the host element and the inner button (UiButton
    // passes it through), so target the button explicitly.
    const addButton = fixture.nativeElement.querySelector(
      '#btn-add-price-item button',
    ) as HTMLButtonElement;
    expect(addButton.disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('#btn-price-edit-7')).toBeNull();
  });
});
