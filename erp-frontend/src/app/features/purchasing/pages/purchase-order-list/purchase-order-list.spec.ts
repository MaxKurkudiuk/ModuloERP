import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { Observable, of, throwError } from 'rxjs';

import { AuthUser } from '../../../../core/models/auth.models';
import { AuthService } from '../../../../core/services/auth.service';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  PagedResult,
  PurchaseOrder,
  PurchaseOrderDetails,
  PurchaseOrderQuery,
  PurchaseOrderSource,
  PurchaseOrderStatus,
  Supplier,
  SupplierQuery,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';
import { PurchaseOrderList } from './purchase-order-list';

const SAMPLE_ORDER: PurchaseOrder = {
  id: 12,
  number: 'PO-2026-000012',
  supplierId: 5,
  supplierName: 'ТОВ Металоцентр',
  warehouseId: 2,
  status: PurchaseOrderStatus.Ordered,
  source: PurchaseOrderSource.Manual,
  currency: 'UAH',
  subtotal: 1000,
  totalAmount: 1000,
  expectedDeliveryDate: '2026-11-25',
  itemCount: 1,
  createdAt: '2026-11-18T09:00:00Z',
  orderedAt: '2026-11-18T10:00:00Z',
  receivedAt: null,
  cancelledAt: null,
};

const SAMPLE_DETAILS: PurchaseOrderDetails = {
  ...SAMPLE_ORDER,
  notes: 'Доставити до обіду',
  createdBy: 'admin@example.com',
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

const WAREHOUSES: Warehouse[] = [
  { id: 2, name: 'Основний склад', location: 'Київ' },
];

function paged(items: PurchaseOrder[], totalCount = items.length): PagedResult<PurchaseOrder> {
  return { items, totalCount, page: 1, pageSize: 20 };
}

describe('PurchaseOrderList', () => {
  let component: PurchaseOrderList;
  let fixture: ComponentFixture<PurchaseOrderList>;

  let lastQuery: PurchaseOrderQuery | null = null;
  let ordersCalls = 0;
  let requestedDetailsId: number | null = null;
  let markedOrderedId: number | null = null;
  let cancelledId: number | null = null;
  let receivedId: number | null = null;
  let repostedId: number | null = null;

  const currentUser = signal<AuthUser>({
    token: 't',
    firstName: 'Admin',
    lastName: null,
    email: 'admin@example.com',
    role: 'Admin',
  });

  let ordersStub: {
    getOrders: (query?: PurchaseOrderQuery) => Observable<PagedResult<PurchaseOrder>>;
    getOrder: (id: number) => Observable<PurchaseOrderDetails>;
    getSuppliers: (query?: SupplierQuery) => Observable<PagedResult<Supplier>>;
    markOrdered: (id: number) => Observable<PurchaseOrderDetails>;
    cancelOrder: (id: number) => Observable<PurchaseOrderDetails>;
    receiveOrder: (id: number) => Observable<PurchaseOrderDetails>;
    repostOrder: (id: number) => Observable<PurchaseOrderDetails>;
  };

  beforeEach(async () => {
    lastQuery = null;
    ordersCalls = 0;
    requestedDetailsId = null;
    markedOrderedId = null;
    cancelledId = null;
    receivedId = null;
    repostedId = null;
    currentUser.set({
      token: 't',
      firstName: 'Admin',
      lastName: null,
      email: 'admin@example.com',
      role: 'Admin',
    });

    ordersStub = {
      getOrders: (query: PurchaseOrderQuery = {}) => {
        lastQuery = query;
        ordersCalls += 1;
        return of(paged([SAMPLE_ORDER]));
      },
      getOrder: (id) => {
        requestedDetailsId = id;
        return of(SAMPLE_DETAILS);
      },
      getSuppliers: () =>
        of({ items: [SAMPLE_SUPPLIER], totalCount: 1, page: 1, pageSize: 100 }),
      markOrdered: (id) => {
        markedOrderedId = id;
        return of({ ...SAMPLE_DETAILS, status: PurchaseOrderStatus.Ordered });
      },
      cancelOrder: (id) => {
        cancelledId = id;
        return of({ ...SAMPLE_DETAILS, status: PurchaseOrderStatus.Cancelled });
      },
      receiveOrder: (id) => {
        receivedId = id;
        return of({ ...SAMPLE_DETAILS, status: PurchaseOrderStatus.Received });
      },
      repostOrder: (id) => {
        repostedId = id;
        return of(SAMPLE_DETAILS);
      },
    };

    const inventoryStub = {
      getWarehouses: () => of(WAREHOUSES),
    };

    await TestBed.configureTestingModule({
      imports: [PurchaseOrderList],
      providers: [
        { provide: PurchasingService, useValue: ordersStub },
        { provide: InventoryService, useValue: inventoryStub },
        { provide: AuthService, useValue: { currentUser } },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PurchaseOrderList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the first page with no filters on init', () => {
    expect(component.rows()).toHaveLength(1);
    expect(component.totalCount()).toBe(1);
    expect(lastQuery).toEqual({
      status: null,
      supplierId: null,
      warehouseId: null,
      fromDate: null,
      toDate: null,
      page: 1,
      pageSize: 20,
    });
  });

  it('keeps Draft (0) as a real status filter', () => {
    component.onStatusChange({ target: { value: '0' } } as unknown as Event);

    expect(component.statusFilter()).toBe(PurchaseOrderStatus.Draft);
    expect(lastQuery?.status).toBe(PurchaseOrderStatus.Draft);
    expect(component.page()).toBe(1);
  });

  it('forwards supplier, warehouse and period filters', () => {
    component.onSupplierChange({ target: { value: '5' } } as unknown as Event);
    component.onWarehouseChange({ target: { value: '2' } } as unknown as Event);
    component.onFromDateInput({ target: { value: '2026-11-01' } } as unknown as Event);
    component.onToDateInput({ target: { value: '2026-11-30' } } as unknown as Event);
    component.applyFilters();

    expect(lastQuery).toEqual({
      status: null,
      supplierId: 5,
      warehouseId: 2,
      fromDate: '2026-11-01',
      toDate: '2026-11-30',
      page: 1,
      pageSize: 20,
    });
  });

  it('applies a period change as soon as the date picker fires', () => {
    component.page.set(2);

    component.onFromDateInput({ target: { value: '2026-11-01' } } as unknown as Event);

    expect(component.page()).toBe(1);
    expect(lastQuery?.fromDate).toBe('2026-11-01');
  });

  it('derives hasActiveFilters and resets every filter', () => {
    expect(component.hasActiveFilters()).toBe(false);

    component.onSupplierChange({ target: { value: '5' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();

    expect(component.statusFilter()).toBeNull();
    expect(component.supplierFilter()).toBeNull();
    expect(component.warehouseFilter()).toBeNull();
    expect(component.fromDate()).toBe('');
    expect(component.toDate()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('pages forward and back within bounds', () => {
    ordersStub.getOrders = (query: PurchaseOrderQuery = {}) => {
      lastQuery = query;
      ordersCalls += 1;
      return of(paged([SAMPLE_ORDER], 45));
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

  it('sorts the loaded page and toggles the arrow', () => {
    const cheap: PurchaseOrder = { ...SAMPLE_ORDER, id: 11, number: 'PO-1', totalAmount: 100 };
    const pricey: PurchaseOrder = { ...SAMPLE_ORDER, id: 13, number: 'PO-2', totalAmount: 900 };
    component.rows.set([pricey, cheap]);

    component.toggleSort('totalAmount');
    expect(component.sortArrow('totalAmount')).toBe('▲');
    expect(component.visibleRows().map((row) => row.id)).toEqual([11, 13]);

    component.toggleSort('totalAmount');
    expect(component.sortArrow('totalAmount')).toBe('▼');
    expect(component.visibleRows().map((row) => row.id)).toEqual([13, 11]);
  });

  it('expands a row, fetches its lines once and renders them', () => {
    component.toggleDetails(SAMPLE_ORDER);
    fixture.detectChanges();

    expect(requestedDetailsId).toBe(12);
    expect(component.detailsOf(12)?.items).toHaveLength(1);
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('SKU-007');
    expect(text).toContain('Доставити до обіду');

    component.toggleDetails(SAMPLE_ORDER);
    component.toggleDetails(SAMPLE_ORDER);
    expect(requestedDetailsId).toBe(12);
  });

  it('offers the Draft actions on a draft row', () => {
    component.rows.set([{ ...SAMPLE_ORDER, status: PurchaseOrderStatus.Draft }]);
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#btn-order-edit-12')).not.toBeNull();
    expect(root.querySelector('#btn-order-mark-ordered-12')).not.toBeNull();
    expect(root.querySelector('#btn-order-cancel-12')).not.toBeNull();
    expect(root.querySelector('#btn-order-receive-12')).toBeNull();
  });

  it('offers receive and cancel on an ordered row', () => {
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#btn-order-receive-12')).not.toBeNull();
    expect(root.querySelector('#btn-order-cancel-12')).not.toBeNull();
    expect(root.querySelector('#btn-order-mark-ordered-12')).toBeNull();
    expect(root.querySelector('#btn-order-edit-12')).toBeNull();
  });

  it('offers repost only to an Admin on a received row', () => {
    component.rows.set([{ ...SAMPLE_ORDER, status: PurchaseOrderStatus.Received }]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#btn-order-repost-12')).not.toBeNull();

    currentUser.set({ ...currentUser(), role: 'Manager' });
    fixture.detectChanges();
    expect(root.querySelector('#btn-order-repost-12')).toBeNull();
  });

  it('shows no actions on a cancelled row', () => {
    component.rows.set([{ ...SAMPLE_ORDER, status: PurchaseOrderStatus.Cancelled }]);
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#btn-order-receive-12')).toBeNull();
    expect(root.querySelector('#btn-order-cancel-12')).toBeNull();
    expect(root.querySelector('#btn-order-repost-12')).toBeNull();
  });

  it('marks a draft as ordered and reloads the list', () => {
    const before = ordersCalls;
    component.markOrdered({ ...SAMPLE_ORDER, status: PurchaseOrderStatus.Draft });

    expect(markedOrderedId).toBe(12);
    expect(ordersCalls).toBe(before + 1);
  });

  it('receives an ordered row through the confirmation modal', () => {
    component.openReceive(SAMPLE_ORDER);
    expect(component.showReceiveModal()).toBe(true);
    expect(component.receiveDetails()?.items).toHaveLength(1);

    const before = ordersCalls;
    component.confirmReceive();

    expect(receivedId).toBe(12);
    expect(component.showReceiveModal()).toBe(false);
    expect(ordersCalls).toBe(before + 1);
  });

  it('keeps the receive modal open with an inline error when receive fails', () => {
    ordersStub.receiveOrder = () =>
      throwError(() => ({ error: { detail: 'Недостатньо прав.' } }));

    component.openReceive(SAMPLE_ORDER);
    component.confirmReceive();
    fixture.detectChanges();

    expect(component.showReceiveModal()).toBe(true);
    expect(component.receiveError()).toBe('Недостатньо прав.');
    expect(component.isReceiving()).toBe(false);
    const error = (fixture.nativeElement as HTMLElement).querySelector(
      '#error-receive-order',
    );
    expect(error?.textContent).toContain('Недостатньо прав.');
  });

  it('cancels an order after confirmation', () => {
    component.askCancel(SAMPLE_ORDER);
    expect(component.showCancelModal()).toBe(true);

    component.confirmCancel();

    expect(cancelledId).toBe(12);
    expect(component.showCancelModal()).toBe(false);
  });

  it('reposts a received order for an Admin', () => {
    component.repost({ ...SAMPLE_ORDER, status: PurchaseOrderStatus.Received });
    expect(repostedId).toBe(12);
  });

  it('maps a 403 to a role message', () => {
    ordersStub.getOrders = () => throwError(() => ({ status: 403 }));
    component.load();

    expect(component.loadError()).toBe('Доступ лише для адміністратора або менеджера.');
  });

  it('resolves the warehouse name and falls back to the raw id', () => {
    component.rows.set([{ ...SAMPLE_ORDER, warehouseId: 2 }, { ...SAMPLE_ORDER, id: 13, warehouseId: 99 }]);
    fixture.detectChanges();

    expect(component.warehouseName(2)).toBe('Основний склад');
    expect(component.warehouseName(99)).toBe('#99');
  });

  it('renders an empty state when the page has no rows', () => {
    component.rows.set([]);
    fixture.detectChanges();

    const empty = (fixture.nativeElement as HTMLElement).querySelector(
      '#empty-purchase-orders',
    );
    expect(empty?.textContent).toContain('Немає даних для відображення');
  });
});
