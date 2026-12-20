import { signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { AuthService } from '../../../../core/services/auth.service';
import {
  DeliveryStatus,
  OrderDetails,
  OrderStatus,
  PaymentStatus,
} from '../../models/sales.models';
import { SalesService } from '../../services/sales';
import { OrderList } from './order-list';

const SAMPLE_ORDER: OrderDetails = {
  id: 7,
  userId: 2,
  customerId: 5,
  customerName: 'E2E',
  customerPhone: '0843422312',
  subtotal: 25999,
  discountPercent: 0,
  discountAmount: 0,
  pointsRedeemed: 0,
  pointsDiscountAmount: 0,
  status: OrderStatus.Pending,
  paymentStatus: PaymentStatus.Unpaid,
  totalAmount: 25999,
  createdAt: '2026-10-12T10:00:00Z',
  refundRequired: false,
  items: [
    {
      id: 11,
      itemId: 4,
      itemCode: 'SKU-001',
      itemName: 'Ноутбук',
      quantity: 2,
      priceAtSale: 12999.5,
    },
  ],
};

// uk-UA grouping uses a non-breaking space — normalize before comparing.
function normalizeSpaces(value: string): string {
  return value.replace(/[\u00a0\u202f]/g, ' ');
}

describe('OrderList', () => {
  let component: OrderList;
  let fixture: ComponentFixture<OrderList>;
  let navigations: { commands: unknown[]; queryParams?: Record<string, number> }[];
  let authRole: WritableSignal<{ role: string } | null>;
  let salesStub: {
    getOrders: () => Observable<OrderDetails[]>;
    updateOrderStatus: (id: number, status: OrderStatus) => Observable<OrderDetails>;
  };

  beforeEach(async () => {
    navigations = [];
    // The delivery action is Admin/Manager-only; most tests assume Manager.
    authRole = signal({ role: 'Manager' });
    salesStub = {
      getOrders: () => of([SAMPLE_ORDER]),
      updateOrderStatus: (id: number, status: OrderStatus) =>
        of({ ...SAMPLE_ORDER, id, status }),
    };
    const routerStub = {
      navigate: (
        commands: unknown[],
        extras?: { queryParams?: Record<string, number> },
      ) => {
        navigations.push({ commands, queryParams: extras?.queryParams });
        return Promise.resolve(true);
      },
    };
    await TestBed.configureTestingModule({
      imports: [OrderList],
      providers: [
        { provide: SalesService, useValue: salesStub },
        { provide: Router, useValue: routerStub },
        { provide: AuthService, useValue: { currentUser: authRole } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OrderList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads orders on init', () => {
    expect(component.orders()).toHaveLength(1);
    expect(component.orders()[0].id).toBe(7);
  });

  it('toggles expanded row, one at a time', () => {
    expect(component.isExpanded(7)).toBe(false);
    component.toggleDetails(7);
    expect(component.isExpanded(7)).toBe(true);
    component.toggleDetails(7);
    expect(component.isExpanded(7)).toBe(false);
  });

  it('opens one status menu at a time', () => {
    expect(component.isStatusMenuOpen(7)).toBe(false);
    component.toggleStatusMenu(7);
    expect(component.isStatusMenuOpen(7)).toBe(true);
    component.toggleStatusMenu(7);
    expect(component.isStatusMenuOpen(7)).toBe(false);
  });

  it('selects a status, closes the menu, and confirms with the server', () => {
    component.toggleStatusMenu(7);
    component.selectStatus({ ...SAMPLE_ORDER }, OrderStatus.Paid);
    expect(component.isStatusMenuOpen(7)).toBe(false);
    const row = component.orders()[0];
    expect(row.status).toBe(OrderStatus.Paid);
    expect(component.displayStatus(row)).toBe(OrderStatus.Paid);
    expect(component.statusOverrides()).toEqual({});
  });

  it('syncs the row from the server response and drops the override', () => {
    component.selectStatus({ ...SAMPLE_ORDER }, OrderStatus.Shipped);
    const row = component.orders()[0];
    expect(row.status).toBe(OrderStatus.Shipped);
    expect(component.displayStatus(row)).toBe(OrderStatus.Shipped);
    expect(component.statusOverrides()).toEqual({});
  });

  it('rolls back the optimistic update when the backend fails', () => {
    salesStub.updateOrderStatus = () => throwError(() => new Error('offline'));
    const order = { ...SAMPLE_ORDER };
    component.selectStatus(order, OrderStatus.Paid);
    expect(component.displayStatus(order)).toBe(OrderStatus.Pending);
    expect(component.orders()[0].status).toBe(OrderStatus.Pending);
  });

  it('renders fixed-width action buttons so columns do not shift', () => {
    fixture.detectChanges();
    const statusBtn = fixture.nativeElement.querySelector(
      'button[aria-haspopup="menu"]',
    ) as HTMLElement;
    expect(statusBtn.className).toContain('w-36');
  });

  it('hides cancelled orders only when the filter is off', () => {    // SAMPLE_ORDER is Pending → visible either way.
    expect(component.visibleOrders().length).toBe(1);
    component.orders.update((list) =>
      list.map((o) => ({ ...o, status: OrderStatus.Cancelled })),
    );
    expect(component.visibleOrders().length).toBe(1);
    component.showCancelled.set(false);
    expect(component.visibleOrders()).toEqual([]);
    component.showCancelled.set(true);
    expect(component.visibleOrders().length).toBe(1);
  });

  it('prefers the status menu below the badge with an upward fallback', () => {
    expect(component.MENU_POSITIONS[0]).toMatchObject({
      originY: 'bottom',
      overlayY: 'top',
    });
    expect(component.MENU_POSITIONS[1]).toMatchObject({
      originY: 'top',
      overlayY: 'bottom',
    });
  });

  it('renders the customer snapshot from the order', () => {
    expect(component.customerName(SAMPLE_ORDER)).toBe('E2E');
    expect(component.displayPhone(SAMPLE_ORDER)).toBe('+38 (084) 342-23-12');
    expect(component.isLegacy(SAMPLE_ORDER)).toBe(false);
  });

  it('shows placeholders for legacy orders without a CRM customer', () => {
    const legacy: OrderDetails = {
      ...SAMPLE_ORDER,
      customerId: null,
      customerName: '',
      customerPhone: '',
    };
    expect(component.customerName(legacy)).toBe('—');
    expect(component.displayPhone(legacy)).toBe('—');
    expect(component.isLegacy(legacy)).toBe(true);
  });

  it('maps status to Ukrainian label', () => {
    expect(component.statusLabel(OrderStatus.Pending)).toBe('Очікує');
  });

  it('maps statuses to badge color classes', () => {
    expect(component.statusBadgeClass(OrderStatus.Pending)).toBe('erp-badge--warning');
    expect(component.statusBadgeClass(OrderStatus.Paid)).toBe('erp-badge--success');
    expect(component.statusBadgeClass(OrderStatus.Shipped)).toBe('erp-badge--info');
    expect(component.statusBadgeClass(OrderStatus.Cancelled)).toBe('erp-badge--danger');
  });

  it('computes item line total', () => {
    expect(component.lineTotal(SAMPLE_ORDER.items[0])).toBe(25999);
  });

  it('formats money with thousand separators and hryvnia sign', () => {
    expect(normalizeSpaces(component.money(25999))).toBe('25 999 ₴');
    expect(normalizeSpaces(component.money(12999.5))).toBe('12 999,5 ₴');
  });

  it('normalizes every Ukrainian mobile notation to one mask', () => {
    const variants = [
      '0843422312',
      '+380843422312',
      '+38 (084) 342 23 12',
      '084 342-23-12',
    ];
    for (const phone of variants) {
      const order = { ...SAMPLE_ORDER, customerPhone: phone };
      expect(component.displayPhone(order)).toBe('+38 (084) 342-23-12');
    }
  });

  it('passes non-Ukrainian phones through untouched', () => {
    const intl = { ...SAMPLE_ORDER, customerPhone: '+12125551234' };
    expect(component.displayPhone(intl)).toBe('+12125551234');
    const missing = { ...SAMPLE_ORDER, customerPhone: '' };
    expect(component.displayPhone(missing)).toBe('—');
  });

  it('renders the discount and points breakdown in the expanded row', () => {
    component.orders.set([
      {
        ...SAMPLE_ORDER,
        subtotal: 1000,
        discountPercent: 5,
        discountAmount: 50,
        pointsRedeemed: 100,
        pointsDiscountAmount: 100,
        totalAmount: 850,
      },
    ]);
    component.toggleDetails(7);
    fixture.detectChanges();

    const text = normalizeSpaces(fixture.nativeElement.textContent ?? '');
    expect(text).toContain('Проміжна сума');
    expect(text).toContain('1 000 ₴');
    expect(text).toContain('50 ₴');
    expect(text).toContain('100');
    expect(text).toContain('850 ₴');
  });

  it('marks legacy orders in the expanded row', () => {
    component.orders.set([
      { ...SAMPLE_ORDER, customerId: null, customerName: '', customerPhone: '' },
    ]);
    component.toggleDetails(7);
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('#legacy-order-7'),
    ).not.toBeNull();
  });

  it('sorts orders by total ascending, then descending on second click', () => {
    component.orders.set([
      { ...SAMPLE_ORDER, id: 2, totalAmount: 500 },
      { ...SAMPLE_ORDER, id: 1, totalAmount: 100 },
    ]);

    expect(component.visibleOrders().map((o) => o.id)).toEqual([2, 1]);
    component.toggleSort('totalAmount');
    expect(component.visibleOrders().map((o) => o.id)).toEqual([1, 2]);
    component.toggleSort('totalAmount');
    expect(component.visibleOrders().map((o) => o.id)).toEqual([2, 1]);
    expect(component.sortArrow('totalAmount')).toBe('▼');
  });

  // --- Stage 28: delivery column -----------------------------------------

  it('offers «Створити ТТН» only for paid orders without a tracking number', () => {
    component.orders.set([
      { ...SAMPLE_ORDER }, // Pending → no button.
      {
        ...SAMPLE_ORDER,
        id: 8,
        status: OrderStatus.Paid,
        paymentStatus: PaymentStatus.Paid,
      },
      {
        ...SAMPLE_ORDER,
        id: 9,
        status: OrderStatus.Shipped,
        paymentStatus: PaymentStatus.Paid,
        trackingNumber: 'NP-000000002',
        deliveryStatus: DeliveryStatus.InTransit,
      },
    ]);
    fixture.detectChanges();

    const html = fixture.nativeElement as HTMLElement;
    expect(html.querySelector('#btn-create-shipment-8')).not.toBeNull();
    expect(html.querySelector('#btn-create-shipment-7')).toBeNull();
    // An order that already carries a ТТН must not offer a duplicate.
    expect(html.querySelector('#btn-create-shipment-9')).toBeNull();
  });

  it('renders the tracking number and delivery badge for a shipped order', () => {
    component.orders.set([
      {
        ...SAMPLE_ORDER,
        id: 9,
        status: OrderStatus.Shipped,
        paymentStatus: PaymentStatus.Paid,
        trackingNumber: 'NP-000000002',
        deliveryStatus: DeliveryStatus.InTransit,
      },
    ]);
    fixture.detectChanges();

    const html = fixture.nativeElement as HTMLElement;
    const text = html.textContent ?? '';
    expect(text).toContain('NP-000000002');
    expect(text).toContain('В дорозі');
    expect(html.querySelector('#badge-delivery-9')).not.toBeNull();
  });

  it('maps delivery statuses to Ukrainian labels and badge classes', () => {
    expect(component.deliveryLabel(DeliveryStatus.None)).toBe('—');
    expect(component.deliveryLabel(DeliveryStatus.Delivered)).toBe('Доставлено');
    expect(component.deliveryBadgeClass(DeliveryStatus.Exception)).toBe(
      'erp-badge--danger',
    );
  });

  it('navigates to the delivery list preselected for the order', () => {
    component.createShipment(8);

    expect(navigations).toEqual([
      { commands: ['/delivery'], queryParams: { orderId: 8 } },
    ]);
  });

  it('hides «Створити ТТН» from roles without delivery access', () => {
    component.orders.set([
      {
        ...SAMPLE_ORDER,
        id: 8,
        status: OrderStatus.Paid,
        paymentStatus: PaymentStatus.Paid,
      },
    ]);
    fixture.detectChanges();
    const html = fixture.nativeElement as HTMLElement;
    expect(html.querySelector('#btn-create-shipment-8')).not.toBeNull();

    // WarehouseWorker cannot open /api/delivery/* (403), so the action hides.
    authRole.set({ role: 'WarehouseWorker' });
    fixture.detectChanges();
    expect(html.querySelector('#btn-create-shipment-8')).toBeNull();
  });

  it('shows the create button as soon as the optimistic status says Paid', () => {
    // Raw status stays Pending while the optimistic override renders Paid.
    component.orders.set([{ ...SAMPLE_ORDER, id: 8 }]);
    fixture.detectChanges();
    const html = fixture.nativeElement as HTMLElement;
    expect(html.querySelector('#btn-create-shipment-8')).toBeNull();

    component.statusOverrides.update((all) => ({ ...all, [8]: OrderStatus.Paid }));
    fixture.detectChanges();
    expect(html.querySelector('#btn-create-shipment-8')).not.toBeNull();
  });

  it('hides the delivery badge when the status is None', () => {
    component.orders.set([
      {
        ...SAMPLE_ORDER,
        id: 9,
        status: OrderStatus.Shipped,
        paymentStatus: PaymentStatus.Paid,
        trackingNumber: 'NP-000000003',
        deliveryStatus: DeliveryStatus.None,
      },
    ]);
    fixture.detectChanges();

    const html = fixture.nativeElement as HTMLElement;
    expect(html.textContent).toContain('NP-000000003');
    expect(html.querySelector('#badge-delivery-9')).toBeNull();
  });

  it('renders the delivery cost whenever the order carries one', () => {
    component.orders.set([
      {
        ...SAMPLE_ORDER,
        id: 8,
        status: OrderStatus.Paid,
        paymentStatus: PaymentStatus.Paid,
        deliveryCost: 150,
      },
      {
        ...SAMPLE_ORDER,
        id: 9,
        status: OrderStatus.Shipped,
        paymentStatus: PaymentStatus.Paid,
        trackingNumber: 'NP-000000003',
        deliveryStatus: DeliveryStatus.InTransit,
        deliveryCost: 120,
      },
      { ...SAMPLE_ORDER, id: 10, deliveryCost: 0 },
    ]);
    fixture.detectChanges();

    const html = fixture.nativeElement as HTMLElement;
    // Paid order with a prefill estimate: the amount renders under the
    // «Створити ТТН» action.
    expect(html.querySelector('#delivery-cost-8')?.textContent).toContain('150');
    // Shipped order: the real ТТН cost renders under the tracking badge.
    expect(html.querySelector('#delivery-cost-9')?.textContent).toContain('120');
    // Zero/absent cost renders nothing.
    expect(html.querySelector('#delivery-cost-10')).toBeNull();
  });
});
