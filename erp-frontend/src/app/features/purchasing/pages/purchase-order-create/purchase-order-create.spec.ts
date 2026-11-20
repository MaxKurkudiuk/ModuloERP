import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  CreatePurchaseOrderRequest,
  PagedResult,
  PurchaseOrderDetails,
  PurchaseOrderSource,
  PurchaseOrderStatus,
  Supplier,
  SupplierDetails,
  SupplierItem,
  SupplierQuery,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';
import { PurchaseOrderCreate } from './purchase-order-create';

const SUPPLIER: Supplier = {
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

const PRICE_ROWS: SupplierItem[] = [
  {
    itemId: 7,
    itemCode: 'SKU-007',
    itemName: 'Ноутбук',
    unitCost: 500,
    currency: 'UAH',
    minOrderQuantity: 2,
    leadTimeDays: 3,
    isActive: true,
    updatedAt: '2026-11-01T10:00:00Z',
  },
  {
    itemId: 9,
    itemCode: 'SKU-009',
    itemName: 'Мишка',
    unitCost: 250,
    currency: 'UAH',
    minOrderQuantity: 1,
    leadTimeDays: null,
    isActive: true,
    updatedAt: '2026-11-01T10:00:00Z',
  },
  {
    itemId: 10,
    itemCode: 'SKU-010',
    itemName: 'Монітор',
    unitCost: 999,
    currency: 'UAH',
    minOrderQuantity: 1,
    leadTimeDays: null,
    isActive: false,
    updatedAt: '2026-10-01T10:00:00Z',
  },
];

const SUPPLIER_DETAILS: SupplierDetails = {
  ...SUPPLIER,
  address: 'м. Київ',
  deliveryTerms: 'Самовивіз',
  notes: '',
  createdAt: '2026-10-01T10:00:00Z',
  items: PRICE_ROWS,
};

const CATALOG: CatalogItem[] = [
  { id: 7, code: 'SKU-007', name: 'Ноутбук', basePrice: 600 },
  { id: 9, code: 'SKU-009', name: 'Мишка', basePrice: 300 },
  { id: 10, code: 'SKU-010', name: 'Монітор', basePrice: 7000 },
];

const WAREHOUSES: Warehouse[] = [{ id: 2, name: 'Основний склад', location: 'Київ' }];

const DRAFT_ORDER: PurchaseOrderDetails = {
  id: 12,
  number: 'PO-2026-000012',
  supplierId: 5,
  supplierName: 'ТОВ Металоцентр',
  warehouseId: 2,
  status: PurchaseOrderStatus.Draft,
  source: PurchaseOrderSource.Manual,
  currency: 'UAH',
  subtotal: 1000,
  totalAmount: 1000,
  expectedDeliveryDate: '2030-01-01',
  notes: 'чернетка',
  createdBy: 'admin@example.com',
  createdAt: '2026-11-18T09:00:00Z',
  orderedAt: null,
  receivedAt: null,
  cancelledAt: null,
  items: [
    {
      id: 1,
      itemId: 7,
      itemCode: 'SKU-007',
      itemName: 'Ноутбук',
      quantity: 2,
      unitCost: 500,
      lineTotal: 1000,
    },
  ],
};

describe('PurchaseOrderCreate', () => {
  let component: PurchaseOrderCreate;
  let fixture: ComponentFixture<PurchaseOrderCreate>;

  let routeId: string | null = null;
  let navigatedTo: unknown[] | null = null;
  let lastCreate: CreatePurchaseOrderRequest | null = null;
  let lastUpdate: { id: number; body: CreatePurchaseOrderRequest } | null = null;

  let purchasingStub: {
    getSuppliers: (query?: SupplierQuery) => Observable<PagedResult<Supplier>>;
    getSupplier: (id: number) => Observable<SupplierDetails>;
    getSupplierItems: (supplierId: number) => Observable<SupplierItem[]>;
    getOrder: (id: number) => Observable<PurchaseOrderDetails>;
    createOrder: (request: CreatePurchaseOrderRequest) => Observable<PurchaseOrderDetails>;
    updateOrder: (
      id: number,
      request: CreatePurchaseOrderRequest,
    ) => Observable<PurchaseOrderDetails>;
  };

  beforeEach(async () => {
    routeId = null;
    navigatedTo = null;
    lastCreate = null;
    lastUpdate = null;

    purchasingStub = {
      getSuppliers: () =>
        of({ items: [SUPPLIER], totalCount: 1, page: 1, pageSize: 100 }),
      getSupplier: () => of(SUPPLIER_DETAILS),
      getSupplierItems: () => of(PRICE_ROWS),
      getOrder: () => of(DRAFT_ORDER),
      createOrder: (request) => {
        lastCreate = request;
        return of({ ...DRAFT_ORDER, items: [] });
      },
      updateOrder: (id, request) => {
        lastUpdate = { id, body: request };
        return of(DRAFT_ORDER);
      },
    };

    const inventoryStub = { getWarehouses: () => of(WAREHOUSES) };
    const catalogStub = { getItems: () => of(CATALOG) };
    const routerStub = {
      navigate: (commands: unknown[]) => {
        navigatedTo = commands;
        return Promise.resolve(true);
      },
    };
    const routeStub = {
      snapshot: {
        paramMap: {
          get: (key: string) => (key === 'id' ? routeId : null),
        },
      },
    };

    await TestBed.configureTestingModule({
      imports: [PurchaseOrderCreate],
      providers: [
        { provide: PurchasingService, useValue: purchasingStub },
        { provide: InventoryService, useValue: inventoryStub },
        { provide: CatalogService, useValue: catalogStub },
        provideRouter([]),
        // After provideRouter: the later provider wins the token.
        { provide: Router, useValue: routerStub },
        // Last on purpose: provideRouter registers its own ActivatedRoute.
        { provide: ActivatedRoute, useValue: routeStub },
      ],
    }).compileComponents();
  });

  async function init(): Promise<void> {
    fixture = TestBed.createComponent(PurchaseOrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();
  }

  async function pickSupplierAndItem(itemId = 7): Promise<void> {
    component.form.controls.supplierId.setValue(5);
    component.onSupplierChange();
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(itemId);
    component.onItemChange(0);
  }

  it('should create', async () => {
    await init();
    expect(component).toBeTruthy();
  });

  it('loads lookups and starts with one empty line', async () => {
    await init();

    expect(component.suppliers()).toHaveLength(1);
    expect(component.warehouses()).toHaveLength(1);
    expect(component.catalog()).toHaveLength(3);
    expect(component.itemsFormArray.length).toBe(1);
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBeNull();
    expect(component.isEditMode).toBe(false);
    expect(component.form.invalid).toBe(true);
  });

  it('adds and removes lines, always keeping one', async () => {
    await init();

    component.addLine();
    expect(component.itemsFormArray.length).toBe(2);

    component.removeLine(0);
    expect(component.itemsFormArray.length).toBe(1);

    component.removeLine(0);
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('loads the price list and resets lines when the supplier changes', async () => {
    await init();
    component.addLine();
    expect(component.itemsFormArray.length).toBe(2);

    component.form.controls.supplierId.setValue(5);
    component.onSupplierChange();

    expect(component.priceRows()).toHaveLength(3);
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('autofills the unit cost from the active price row', async () => {
    await init();
    await pickSupplierAndItem(7);

    expect(component.itemsFormArray.at(0).controls.unitCost.value).toBe(500);
    expect(component.currency()).toBe('UAH');
  });

  it('leaves the cost empty when there is no active price row', async () => {
    await init();
    await pickSupplierAndItem(10);

    expect(component.itemsFormArray.at(0).controls.unitCost.value).toBeNull();
    expect(component.itemsFormArray.at(0).controls.unitCost.valid).toBe(false);
    expect(component.hasNoPrice(0)).toBe(true);
  });

  it('clears the no-price hint once a manual price is typed', async () => {
    await init();
    await pickSupplierAndItem(10);

    expect(component.hasNoPrice(0)).toBe(true);

    component.itemsFormArray.at(0).controls.unitCost.setValue(123);

    expect(component.hasNoPrice(0)).toBe(false);
  });

  it('recalculates the line and the subtotal on a manual override', async () => {
    await init();
    await pickSupplierAndItem(7);
    component.itemsFormArray.at(0).controls.quantity.setValue(2);

    expect(component.lineTotal(0)).toBe(1000);
    expect(component.subtotal()).toBe(1000);

    component.itemsFormArray.at(0).controls.unitCost.setValue(550);

    expect(component.lineTotal(0)).toBe(1100);
    expect(component.subtotal()).toBe(1100);
  });

  it('excludes products already picked in another line', async () => {
    await init();
    component.addLine();
    component.itemsFormArray.at(0).controls.itemId.setValue(7);

    expect(component.availableCatalog(1).map((item) => item.id)).toEqual([9, 10]);
    expect(component.availableCatalog(0).map((item) => item.id)).toContain(7);
  });

  it('filters the catalog options by the search box', async () => {
    await init();
    component.onItemSearchInput({ target: { value: 'sku-009' } } as unknown as Event);

    expect(component.availableCatalog(0).map((item) => item.id)).toEqual([9]);
  });

  it('blocks saving while required fields are missing', async () => {
    await init();
    component.save();

    expect(lastCreate).toBeNull();
    expect(component.form.controls.supplierId.touched).toBe(true);
  });

  it('rejects an expected delivery date in the past', async () => {
    await init();
    const control = component.form.controls.expectedDeliveryDate;

    control.setValue('2020-01-01');
    expect(control.hasError('pastDate')).toBe(true);

    const today = new Date();
    const iso = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    control.setValue(iso);
    expect(control.valid).toBe(true);
  });

  it('rejects notes longer than 1000 characters', async () => {
    await init();
    component.form.controls.notes.setValue('x'.repeat(1001));

    expect(component.form.controls.notes.hasError('maxlength')).toBe(true);
    expect(component.notesError()).toContain('1000');
  });

  it('creates a draft with trimmed notes and the selected lines', async () => {
    await init();
    await pickSupplierAndItem(7);
    component.form.controls.warehouseId.setValue(2);
    component.form.controls.expectedDeliveryDate.setValue('2030-01-01');
    component.form.controls.notes.setValue('  привіт  ');
    component.itemsFormArray.at(0).controls.quantity.setValue(3);

    component.save();

    expect(lastCreate).toEqual({
      supplierId: 5,
      warehouseId: 2,
      expectedDeliveryDate: '2030-01-01',
      notes: 'привіт',
      items: [{ itemId: 7, quantity: 3, unitCost: 500 }],
    });
    expect(navigatedTo).toEqual(['/purchasing', 'orders']);
  });

  it('surfaces the backend validation message and stays on the page', async () => {
    await init();
    purchasingStub.createOrder = () =>
      throwError(() => ({
        error: { errors: { Items: ['Для товару Id=7 немає активної ціни.'] } },
      }));
    await pickSupplierAndItem(7);
    component.form.controls.warehouseId.setValue(2);

    component.save();
    fixture.detectChanges();

    expect(component.saveError()).toBe('Для товару Id=7 немає активної ціни.');
    expect(navigatedTo).toBeNull();
    const banner = (fixture.nativeElement as HTMLElement).querySelector(
      '#error-purchase-order',
    );
    expect(banner?.textContent).toContain('немає активної ціни');
  });

  it('prefills an existing draft and updates it', async () => {
    routeId = '12';
    await init();

    expect(component.isEditMode).toBe(true);
    expect(component.orderNumber()).toBe('PO-2026-000012');
    expect(component.form.controls.supplierId.value).toBe(5);
    expect(component.form.controls.warehouseId.value).toBe(2);
    expect(component.form.controls.notes.value).toBe('чернетка');
    expect(component.itemsFormArray.length).toBe(1);
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBe(7);
    expect(component.itemsFormArray.at(0).controls.unitCost.value).toBe(500);
    expect(component.isLocked()).toBe(false);

    component.save();

    expect(lastUpdate?.id).toBe(12);
    expect(lastUpdate?.body.expectedDeliveryDate).toBe('2030-01-01');
    expect(lastCreate).toBeNull();
  });

  it('locks a non-draft order', async () => {
    routeId = '12';
    purchasingStub.getOrder = () => of({ ...DRAFT_ORDER, status: PurchaseOrderStatus.Ordered });
    await init();
    fixture.detectChanges();

    expect(component.isLocked()).toBe(true);
    expect(component.form.disabled).toBe(true);
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('#warning-order-locked'),
    ).not.toBeNull();

    component.save();
    expect(lastUpdate).toBeNull();
  });

  it('flags a deactivated supplier and blocks saving', async () => {
    routeId = '12';
    purchasingStub.getSuppliers = () =>
      of({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    purchasingStub.getSupplier = () => of({ ...SUPPLIER_DETAILS, isActive: false });
    await init();
    fixture.detectChanges();

    expect(component.inactiveSupplier()).toBe(true);
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('#warning-supplier-inactive'),
    ).not.toBeNull();

    component.save();
    expect(lastUpdate).toBeNull();
  });
});
