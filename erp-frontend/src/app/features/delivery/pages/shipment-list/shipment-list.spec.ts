import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, of, ReplaySubject, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import {
  OrderDetails,
  OrderStatus,
  PaymentStatus,
} from '../../../sales/models/sales.models';
import { SalesService } from '../../../sales/services/sales';
import {
  CreateShipmentRequest,
  DeliveryProvider,
  DeliveryProviderCode,
  Shipment,
  ShipmentQuery,
  ShipmentStatus,
} from '../../models/delivery.models';
import { DeliveryService } from '../../services/delivery';
import { ShipmentList } from './shipment-list';

const SHIPMENT: Shipment = {
  id: 3,
  orderId: 7,
  providerId: 1,
  providerName: 'Нова пошта',
  providerCode: DeliveryProviderCode.NovaPoshta,
  trackingNumber: 'NP-000000001',
  providerShipmentId: 'np-abc',
  status: ShipmentStatus.Created,
  cost: 150,
  currency: 'UAH',
  createdAt: '2026-12-15T10:00:00Z',
  lastSyncedAt: null,
};

const PROVIDERS: DeliveryProvider[] = [
  {
    id: 1,
    code: DeliveryProviderCode.NovaPoshta,
    name: 'Нова пошта',
    apiUrl: 'https://api.novaposhta.ua',
    isActive: true,
    hasApiKey: true,
  },
  {
    id: 2,
    code: DeliveryProviderCode.UkrPoshta,
    name: 'Укрпошта',
    apiUrl: 'https://api.ukrposhta.ua',
    isActive: true,
    hasApiKey: false,
  },
];

function makeOrder(id: number, status: OrderStatus): OrderDetails {
  return {
    id,
    userId: 2,
    customerId: 5,
    customerName: `Покупець ${id}`,
    customerPhone: '0843422312',
    subtotal: 1000,
    discountPercent: 0,
    discountAmount: 0,
    pointsRedeemed: 0,
    pointsDiscountAmount: 0,
    status,
    paymentStatus:
      status === OrderStatus.Paid ? PaymentStatus.Paid : PaymentStatus.Unpaid,
    totalAmount: 1000,
    createdAt: '2026-12-14T10:00:00Z',
    refundRequired: false,
    items: [],
  };
}

describe('ShipmentList', () => {
  let component: ShipmentList;
  let fixture: ComponentFixture<ShipmentList>;
  let shipmentCalls: ShipmentQuery[] = [];
  let createCalls: CreateShipmentRequest[] = [];
  let syncAllCalls = 0;
  let createResult: Observable<Shipment> | null = null;
  let shipmentResult: Observable<unknown> | null = null;
  let syncAllResult: Observable<{ syncedCount: number }> | null = null;
  let ordersResult: Observable<OrderDetails[]> | null = null;
  let queryOrderId: string | null = null;

  let deliveryStub: {
    getShipments: (query?: ShipmentQuery) => Observable<unknown>;
    getProviders: () => Observable<DeliveryProvider[]>;
    createShipment: (request: CreateShipmentRequest) => Observable<Shipment>;
    syncAll: () => Observable<{ syncedCount: number }>;
  };
  let salesStub: { getOrders: () => Observable<OrderDetails[]> };
  let routeStub: {
    snapshot: { queryParamMap: { get: (key: string) => string | null } };
  };
  let routerStub: { navigate: (commands: unknown[]) => Promise<boolean> };
  let navigatedRoutes: unknown[][] = [];

  function buildProviders(): unknown[] {
    return [
      { provide: DeliveryService, useValue: deliveryStub },
      { provide: SalesService, useValue: salesStub },
      { provide: ActivatedRoute, useValue: routeStub },
      { provide: Router, useValue: routerStub },
    ];
  }

  // The real root ToastService is used (UiToasts reads its signal); tests
  // assert on the signal contents instead of stubbing show().
  function toastTexts(): string[] {
    return TestBed.inject(ToastService)
      .toasts()
      .map((t) => t.message);
  }

  beforeEach(async () => {
    shipmentCalls = [];
    createCalls = [];
    syncAllCalls = 0;
    createResult = null;
    shipmentResult = null;
    syncAllResult = null;
    ordersResult = null;
    queryOrderId = null;

    deliveryStub = {
      // Echoes the requested paging so onPage/prev/next assertions hold.
      getShipments: (query) => {
        shipmentCalls.push(query ?? {});
        return (
          shipmentResult ??
          of({
            items: [SHIPMENT],
            totalCount: 45,
            page: query?.page ?? 1,
            pageSize: query?.pageSize ?? 20,
          })
        );
      },
      getProviders: () => of(PROVIDERS),
      createShipment: (request) => {
        createCalls.push(request);
        return createResult ?? of({ ...SHIPMENT, id: 4, orderId: request.orderId });
      },
      syncAll: () => {
        syncAllCalls += 1;
        return syncAllResult ?? of({ syncedCount: 2 });
      },
    };
    salesStub = {
      getOrders: () =>
        ordersResult ??
        of([
          makeOrder(7, OrderStatus.Paid),
          makeOrder(8, OrderStatus.Pending),
          makeOrder(9, OrderStatus.Shipped),
        ]),
    };
    routeStub = {
      snapshot: {
        queryParamMap: {
          get: (key) => (key === 'orderId' ? queryOrderId : null),
        },
      },
    };
    navigatedRoutes = [];
    routerStub = {
      navigate: (commands) => {
        navigatedRoutes.push(commands);
        return Promise.resolve(true);
      },
    };

    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    fixture = TestBed.createComponent(ShipmentList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads shipments on init with empty filters and the carrier registry', () => {
    expect(shipmentCalls).toHaveLength(1);
    expect(shipmentCalls[0]).toEqual({
      page: 1,
      pageSize: 20,
      providerId: undefined,
      status: undefined,
    });
    expect(component.shipments()).toHaveLength(1);
    expect(component.providers()).toHaveLength(2);
    expect(component.activeProviders()).toHaveLength(2);
    // Only the Paid order is offered for a ТТН.
    expect(component.paidOrders().map((o) => o.id)).toEqual([7]);
    expect(component.ordersLoaded()).toBe(true);
    expect(component.ordersError()).toBeNull();
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('reloads with the numeric provider filter and resets to the first page', () => {
    component.page.set(2);

    component.onProviderChange({ target: { value: '2' } } as unknown as Event);

    expect(shipmentCalls).toHaveLength(2);
    expect(shipmentCalls[1]).toEqual({
      page: 1,
      pageSize: 20,
      providerId: 2,
      status: undefined,
    });
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('reloads with the numeric status filter', () => {
    component.onStatusChange({ target: { value: '2' } } as unknown as Event);

    expect(shipmentCalls).toHaveLength(2);
    expect(shipmentCalls[1].status).toBe(ShipmentStatus.Delivered);
  });

  it('clears every filter and reloads on reset', () => {
    component.onProviderChange({ target: { value: '1' } } as unknown as Event);
    component.onStatusChange({ target: { value: '1' } } as unknown as Event);

    component.resetFilters();

    expect(component.hasActiveFilters()).toBe(false);
    expect(shipmentCalls[shipmentCalls.length - 1]).toEqual({
      page: 1,
      pageSize: 20,
      providerId: undefined,
      status: undefined,
    });
  });

  it('keeps the pagination inside the page range', () => {
    component.prevPage();
    expect(shipmentCalls).toHaveLength(1);

    component.nextPage();
    expect(component.page()).toBe(2);
    component.nextPage();
    expect(component.page()).toBe(3);
    component.nextPage();
    expect(component.page()).toBe(3);
  });

  it('blocks submitting an invalid create form', () => {
    component.openCreateModal();
    expect(component.createForm.invalid).toBe(true);

    component.submitCreate();

    expect(createCalls).toHaveLength(0);
    expect(component.createModalOpen()).toBe(true);
  });

  it('creates a shipment, closes the modal, toasts and reloads the list', () => {
    component.openCreateModal();
    const controls = component.createForm.controls;
    controls.orderId.setValue(7);
    controls.providerId.setValue(1);
    controls.senderCity.setValue('Львів');
    controls.recipientCity.setValue('Київ');
    controls.recipientAddress.setValue('Хрещатик, 1');
    controls.recipientPhone.setValue('0843422312');
    controls.weightKg.setValue(1.5);
    controls.cost.setValue(150);

    component.submitCreate();

    expect(createCalls).toHaveLength(1);
    expect(createCalls[0]).toEqual({
      orderId: 7,
      providerId: 1,
      senderCity: 'Львів',
      recipientCity: 'Київ',
      recipientAddress: 'Хрещатик, 1',
      recipientName: null,
      recipientPhone: '0843422312',
      weightKg: 1.5,
      cost: 150,
      comment: null,
    });
    expect(component.createModalOpen()).toBe(false);
    expect(toastTexts().join(' ')).toContain('створено');
    expect(shipmentCalls).toHaveLength(2);
  });

  it('surfaces the backend message when the carrier or a duplicate refuses', () => {
    createResult = throwError(() => ({
      status: 409,
      error: { detail: 'Для замовлення 7 ТТН уже створено.' },
    }));
    component.openCreateModal();
    const controls = component.createForm.controls;
    controls.orderId.setValue(7);
    controls.providerId.setValue(1);
    controls.senderCity.setValue('Львів');
    controls.recipientCity.setValue('Київ');
    controls.recipientAddress.setValue('Хрещатик, 1');
    controls.recipientPhone.setValue('0843422312');
    controls.weightKg.setValue(1.5);
    controls.cost.setValue(150);

    component.submitCreate();

    expect(component.createError()).toBe('Для замовлення 7 ТТН уже створено.');
    // The modal stays open so the manager can fix the form.
    expect(component.createModalOpen()).toBe(true);
    expect(toastTexts()).toHaveLength(0);
  });

  it('sweeps all pending shipments and toasts the synced count', () => {
    component.syncAll();

    expect(syncAllCalls).toBe(1);
    expect(toastTexts().join(' ')).toContain('2');
    expect(shipmentCalls).toHaveLength(2);
  });

  it('shows the load error banner when the shipments request fails', () => {
    shipmentResult = throwError(() => ({ status: 500 }));

    component.loadShipments();

    expect(component.loadError()).toBe('Не вдалося завантажити ТТН.');
    expect(component.isLoading()).toBe(false);
  });

  it('toasts the backend message when the sweep fails', () => {
    syncAllResult = throwError(() => ({
      status: 502,
      error: { detail: 'Перевізник недоступний.' },
    }));

    component.syncAll();

    expect(toastTexts().join(' ')).toContain('Перевізник недоступний.');
    expect(component.syncingAll()).toBe(false);
  });

  it('ignores a second submit while a create request is in flight', () => {
    const pending = new ReplaySubject<Shipment>(1);
    createResult = pending.asObservable();
    component.openCreateModal();
    const controls = component.createForm.controls;
    controls.orderId.setValue(7);
    controls.providerId.setValue(1);
    controls.senderCity.setValue('Львів');
    controls.recipientCity.setValue('Київ');
    controls.recipientAddress.setValue('Хрещатик, 1');
    controls.recipientPhone.setValue('0843422312');
    controls.weightKg.setValue(1.5);
    controls.cost.setValue(150);

    component.submitCreate();
    expect(component.isCreating()).toBe(true);

    // A second click must not fire another request...
    component.submitCreate();
    expect(createCalls).toHaveLength(1);

    // ...and the modal must not close while the request is in flight.
    component.closeCreateModal();
    expect(component.createModalOpen()).toBe(true);

    pending.next({ ...SHIPMENT, id: 4, orderId: 7 });
    // HTTP responses complete after the value; finalize needs the completion
    // to release the in-flight flag.
    pending.complete();
    expect(component.isCreating()).toBe(false);
    expect(component.createModalOpen()).toBe(false);
  });

  it('ignores a second sweep while one is in flight', () => {
    const pending = new ReplaySubject<{ syncedCount: number }>(1);
    syncAllResult = pending.asObservable();

    component.syncAll();
    expect(component.syncingAll()).toBe(true);

    component.syncAll();
    expect(syncAllCalls).toBe(1);

    pending.next({ syncedCount: 1 });
    // HTTP responses complete after the value; finalize needs the completion
    // to release the in-flight flag.
    pending.complete();
    expect(component.syncingAll()).toBe(false);
  });

  it('rejects a non-positive weight and a negative cost', () => {
    component.openCreateModal();
    const controls = component.createForm.controls;
    controls.orderId.setValue(7);
    controls.providerId.setValue(1);
    controls.senderCity.setValue('Львів');
    controls.recipientCity.setValue('Київ');
    controls.recipientAddress.setValue('Хрещатик, 1');
    controls.recipientPhone.setValue('0843422312');
    controls.weightKg.setValue(0);
    controls.cost.setValue(-1);

    expect(controls.weightKg.invalid).toBe(true);
    expect(controls.cost.invalid).toBe(true);

    component.submitCreate();
    expect(createCalls).toHaveLength(0);
  });

  it('opens the create modal only after the order list confirms the deep-linked id', async () => {
    queryOrderId = '7';
    const ordersPending = new ReplaySubject<OrderDetails[]>(1);
    ordersResult = ordersPending.asObservable();
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    // The order request is still in flight: the modal must stay closed.
    expect(fresh.componentInstance.createModalOpen()).toBe(false);

    ordersPending.next([
      makeOrder(7, OrderStatus.Paid),
      makeOrder(8, OrderStatus.Pending),
    ]);
    await fresh.whenStable();

    expect(fresh.componentInstance.createModalOpen()).toBe(true);
    expect(fresh.componentInstance.createForm.controls.orderId.value).toBe(7);
    // Recipient snapshot prefilled from the selected order.
    expect(fresh.componentInstance.createForm.controls.recipientName.value).toBe(
      'Покупець 7',
    );
    expect(fresh.componentInstance.createForm.controls.recipientPhone.value).toBe(
      '0843422312',
    );
  });

  it('refuses a deep link to an order that is not Paid', async () => {
    queryOrderId = '8';
    const ordersPending = new ReplaySubject<OrderDetails[]>(1);
    ordersResult = ordersPending.asObservable();
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    ordersPending.next([
      makeOrder(7, OrderStatus.Paid),
      makeOrder(8, OrderStatus.Pending),
    ]);
    await fresh.whenStable();

    expect(fresh.componentInstance.createModalOpen()).toBe(false);
    expect(toastTexts().join(' ')).toContain('#8');
  });

  it('toasts the real reason when the deep-linked order already has a ТТН', async () => {
    queryOrderId = '10';
    ordersResult = of([
      makeOrder(7, OrderStatus.Paid),
      { ...makeOrder(10, OrderStatus.Paid), trackingNumber: 'NP-000000002' },
    ]);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    await fresh.whenStable();

    expect(fresh.componentInstance.createModalOpen()).toBe(false);
    const toast = toastTexts().join(' ');
    expect(toast).toContain('#10');
    expect(toast).toContain('уже створено');
  });

  it('excludes paid orders that already carry a tracking number', async () => {
    ordersResult = of([
      makeOrder(7, OrderStatus.Paid),
      { ...makeOrder(10, OrderStatus.Paid), trackingNumber: 'NP-000000002' },
      makeOrder(8, OrderStatus.Pending),
    ]);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    await fresh.whenStable();

    // Only the Paid order without a ТТН stays in the picker.
    expect(fresh.componentInstance.paidOrders().map((o) => o.id)).toEqual([7]);
  });

  it('prefills the recipient when the order selection changes', () => {
    component.openCreateModal();
    component.createForm.controls.orderId.setValue(7);

    component.onOrderChange();

    expect(component.createForm.controls.recipientName.value).toBe('Покупець 7');
    expect(component.createForm.controls.recipientPhone.value).toBe('0843422312');
    // No checkout delivery intent on the order: carrier/cost stay empty.
    expect(component.createForm.controls.providerId.value).toBeNull();
    expect(component.createForm.controls.cost.value).toBeNull();
  });

  it('adopts the checkout carrier and cost estimate into the create form', async () => {
    queryOrderId = '7';
    ordersResult = of([
      {
        ...makeOrder(7, OrderStatus.Paid),
        shippingProviderId: 2,
        deliveryCost: 150,
      },
      makeOrder(8, OrderStatus.Pending),
    ]);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    await fresh.whenStable();

    expect(fresh.componentInstance.createModalOpen()).toBe(true);
    expect(fresh.componentInstance.createForm.controls.providerId.value).toBe(2);
    expect(fresh.componentInstance.createForm.controls.cost.value).toBe(150);
  });

  it('ignores a carrier memo that is not in the active registry', async () => {
    queryOrderId = '7';
    ordersResult = of([
      { ...makeOrder(7, OrderStatus.Paid), shippingProviderId: 99 },
    ]);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    await fresh.whenStable();

    // The select must not hold a value no option renders.
    expect(fresh.componentInstance.createModalOpen()).toBe(true);
    expect(fresh.componentInstance.createForm.controls.providerId.value).toBeNull();
  });

  it('adopts the carrier memo when the registry arrives after the order', async () => {
    queryOrderId = '7';
    const providersPending = new ReplaySubject<DeliveryProvider[]>(1);
    deliveryStub.getProviders = () => providersPending.asObservable();
    ordersResult = of([
      { ...makeOrder(7, OrderStatus.Paid), shippingProviderId: 2 },
    ]);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentList],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentList);
    fresh.detectChanges();
    await fresh.whenStable();

    // The deep-linked modal opened while the registry was still in flight.
    expect(fresh.componentInstance.createModalOpen()).toBe(true);
    expect(fresh.componentInstance.createForm.controls.providerId.value).toBeNull();

    providersPending.next(PROVIDERS);
    await fresh.whenStable();

    expect(fresh.componentInstance.createForm.controls.providerId.value).toBe(2);
  });

  it('navigates to the shipment details on row click', () => {
    component.goToDetails(3);

    expect(navigatedRoutes).toEqual([['/delivery', 3]]);
  });
});
