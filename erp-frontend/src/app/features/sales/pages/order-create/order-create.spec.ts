import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  DeliveryProvider,
  DeliveryProviderCode,
} from '../../../delivery/models/delivery.models';
import { DeliveryService } from '../../../delivery/services/delivery';
import {
  CustomerDetails,
  CustomerQuote,
  CustomerStatus,
  LoyaltyTier,
  LoyaltyTierInfo,
} from '../../../crm/models/crm.models';
import { CrmService } from '../../../crm/services/crm';
import { StockRow } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import { CreateOrderRequest } from '../../models/sales.models';
import { ORDER_DRAFT_KEY, loadDraft, saveDraft } from '../../services/order-draft';
import { SalesService } from '../../services/sales';
import { OrderCreate } from './order-create';

const STOCK_45: StockRow = {
  id: 1,
  warehouseName: 'Main',
  itemId: 4,
  itemCode: 'SKU-001',
  itemName: 'Test',
  quantity: 45,
};

const CUSTOMER: CustomerDetails = {
  id: 7,
  code: 'CUS-000007',
  name: 'Іван Петренко',
  phone: '+380671234567',
  email: 'ivan@example.com',
  address: null,
  notes: null,
  status: CustomerStatus.Active,
  ordersCount: 2,
  totalSpent: 5000,
  pipelineAmount: 0,
  firstOrderAt: null,
  lastOrderAt: null,
  rfmScore: '111',
  rfmSegment: 'New',
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  loyalty: {
    pointsBalance: 500,
    tier: LoyaltyTier.Silver,
    totalEarned: 500,
    totalRedeemed: 0,
    updatedAt: '2026-01-01T00:00:00Z',
  },
};

const PROVIDERS: DeliveryProvider[] = [
  {
    id: 1,
    code: DeliveryProviderCode.NovaPoshta,
    name: 'Нова Пошта',
    apiUrl: 'https://api.novaposhta.ua',
    isActive: true,
    hasApiKey: false,
  },
  {
    id: 2,
    code: DeliveryProviderCode.UkrPoshta,
    name: 'Укрпошта',
    apiUrl: 'https://api.ukrposhta.ua',
    isActive: false,
    hasApiKey: false,
  },
];

function quoteFor(overrides: Partial<CustomerQuote> = {}): CustomerQuote {
  return {
    customerId: 7,
    customerName: 'Іван Петренко',
    customerPhone: '+380671234567',
    loyaltyTier: 'Silver',
    loyaltyTierName: 'Срібло',
    subtotal: 200,
    discountRuleId: null,
    discountRuleName: null,
    discountPercent: 3,
    discountAmount: 6,
    pointsRedeemed: 0,
    pointsDiscountAmount: 0,
    maxRedeemablePoints: 40,
    totalAmount: 194,
    ...overrides,
  };
}

// uk-UA grouping uses a non-breaking space — normalize before comparing.
function normalizeSpaces(value: string): string {
  return value.replace(/[\u00a0\u202f]/g, ' ');
}

// The quote pipeline debounces for 300 ms; wait past it instead of using
// fakeAsync (the project's test setup does not load zone.js/testing).
function waitForQuote(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 400));
}

// Draft writes share the same 300 ms debounce.
function waitForDraft(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 400));
}

describe('OrderCreate', () => {
  let component: OrderCreate;
  let fixture: ComponentFixture<OrderCreate>;
  let navigations: unknown[][];
  let quoteCalls: { id: number; request: { subtotal: number; redeemPoints: number } }[];
  let createdOrders: CreateOrderRequest[];
  let quoteResponse: () => Observable<CustomerQuote>;
  let deliveryProviders: DeliveryProvider[];
  let providersResult: Observable<DeliveryProvider[]> | null;
  let crmStub: {
    getLoyaltyTiers: () => Observable<LoyaltyTierInfo[]>;
    getCustomers: () => Observable<unknown>;
    getCustomer: (id: number) => Observable<CustomerDetails>;
    createCustomer: (request: unknown) => Observable<CustomerDetails>;
    getQuote: (
      id: number,
      request: { subtotal: number; redeemPoints: number },
    ) => Observable<CustomerQuote>;
  };
  let salesStub: {
    getCatalogItems: () => Observable<unknown[]>;
    createOrder: (request: CreateOrderRequest) => Observable<unknown>;
  };

  beforeEach(async () => {
    // Drafts are persisted in Local Storage; isolate every test from the
    // previous one's debounced write.
    localStorage.clear();
    quoteCalls = [];
    createdOrders = [];
    navigations = [];
    quoteResponse = () => of(quoteFor());
    deliveryProviders = [PROVIDERS[0], PROVIDERS[1]];
    providersResult = null;

    crmStub = {
      getLoyaltyTiers: () => of([]),
      getCustomers: () => of({ items: [], totalCount: 0, page: 1, pageSize: 10 }),
      getCustomer: () => of(CUSTOMER),
      createCustomer: () => of(CUSTOMER),
      getQuote: (id, request) => {
        quoteCalls.push({ id, request });
        return quoteResponse();
      },
    };

    salesStub = {
      getCatalogItems: () => of([]),
      createOrder: (request) => {
        createdOrders.push(request);
        return of({ id: 1 });
      },
    };

    const inventoryStub = {
      getWarehouses: () => of([]),
      getStocks: () => of([]),
    };
    const deliveryStub = {
      getProviders: () => providersResult ?? of(deliveryProviders),
    };
    const authStub = {
      currentUser: signal({
        token: 'test-token',
        firstName: null,
        lastName: null,
        email: 'tester@example.com',
        role: 'Admin',
      }),
    };
    const toastStub = { show: () => undefined };
    const routerStub = {
      navigate: (...args: unknown[]) => {
        navigations.push(args);
        return Promise.resolve(true);
      },
    };

    await TestBed.configureTestingModule({
      imports: [OrderCreate],
      providers: [
        { provide: InventoryService, useValue: inventoryStub },
        { provide: DeliveryService, useValue: deliveryStub },
        { provide: SalesService, useValue: salesStub },
        { provide: CrmService, useValue: crmStub },
        { provide: AuthService, useValue: authStub },
        { provide: ToastService, useValue: toastStub },
        { provide: Router, useValue: routerStub },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('starts with one empty item row', () => {
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('adds and removes item rows', () => {
    component.addItemRow();
    component.addItemRow();
    expect(component.itemsFormArray.length).toBe(3);
    component.removeItemRow(0);
    expect(component.itemsFormArray.length).toBe(2);
  });

  it('keeps at least one row when the last one is removed', () => {
    component.removeItemRow(0);
    expect(component.itemsFormArray.length).toBe(1);
  });

  it('requires a customer', () => {
    expect(component.form.controls.customerId.hasError('required')).toBe(true);
    component.form.controls.customerId.setValue(7);
    expect(component.form.controls.customerId.valid).toBe(true);
    expect(component.selectedCustomer()?.id).toBe(7);
  });

  it('computes the live total from catalog prices', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    expect(component.total()).toBe(200);
  });

  it('excludes items picked in other rows from a row catalog', () => {
    component.catalog.set([
      { id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 },
      { id: 5, code: 'SKU-002', name: 'Миша', basePrice: 50 },
    ]);
    component.addItemRow();
    component.itemsFormArray.at(0).controls.itemId.setValue(4);
    expect(component.availableCatalog(0).map((c) => c.id)).toEqual([4, 5]);
    expect(component.availableCatalog(1).map((c) => c.id)).toEqual([5]);
  });

  it('formats money with hryvnia sign', () => {
    expect(normalizeSpaces(component.money(51998))).toBe('51 998 ₴');
  });

  it('flags quantity above warehouse stock and excludes the row from the total', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.stocks.set([STOCK_45]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(100);
    row.controls.quantity.markAsTouched();

    expect(row.errors?.['exceedsStock']).toEqual({ max: 45 });
    expect(component.stockErrorMax(0)).toBe(45);
    expect(component.form.invalid).toBe(true);
    expect(component.total()).toBe(0);
  });

  it('requests a quote for the selected customer and subtotal', async () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.form.controls.customerId.setValue(7);

    await waitForQuote();

    expect(quoteCalls.at(-1)).toEqual({
      id: 7,
      request: { subtotal: 200, redeemPoints: 0 },
    });
    expect(component.quote()).toEqual(quoteFor());
    expect(component.isQuoting()).toBe(false);
  });

  it('clamps redeemed points to the quote maximum', async () => {
    quoteResponse = () =>
      of(
        quoteFor({
          pointsRedeemed: 40,
          pointsDiscountAmount: 40,
          maxRedeemablePoints: 40,
          totalAmount: 154,
        }),
      );
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.form.controls.customerId.setValue(7);
    component.form.controls.redeemPoints.setValue(500);

    await waitForQuote();

    expect(quoteCalls.at(-1)?.request.redeemPoints).toBe(500);
    expect(component.form.controls.redeemPoints.value).toBe(40);
    expect(component.quote()?.pointsRedeemed).toBe(40);
  });

  it('shows the backend message when the quote is rejected', async () => {
    quoteResponse = () =>
      throwError(
        () => ({
          status: 400,
          error: { detail: 'Заблокований клієнт не може оформлювати замовлення.' },
        }),
      );
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(1);
    component.form.controls.customerId.setValue(7);

    await waitForQuote();

    expect(component.quote()).toBeNull();
    expect(component.quoteError()).toBe(
      'Заблокований клієнт не може оформлювати замовлення.',
    );
  });

  it('resets redeemed points when the customer changes', () => {
    component.form.controls.redeemPoints.setValue(50);
    component.form.controls.customerId.setValue(7);
    expect(component.form.controls.redeemPoints.value).toBe(0);
  });

  it('clears the quote when the picker clears the customer', () => {
    component.form.controls.redeemPoints.setValue(50);
    component.onCustomerSelected(CUSTOMER);
    component.quote.set(quoteFor());
    component.onCustomerSelected(null);
    expect(component.selectedCustomer()).toBeNull();
    expect(component.form.controls.redeemPoints.value).toBe(0);
    expect(component.quote()).toBeNull();
  });

  it('renders the quote breakdown', async () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.form.controls.customerId.setValue(7);

    await waitForQuote();
    fixture.detectChanges();

    const text = normalizeSpaces(fixture.nativeElement.textContent ?? '');
    expect(text).toContain('Срібло');
    expect(text).toContain('Проміжна сума');
    expect(text).toContain('200 ₴');
    expect(text).toContain('6 ₴');
    expect(text).toContain('194 ₴');
    expect(text).toContain('Максимум: 40 балів');
  });

  it('renders an amber warning for an inactive customer', () => {
    crmStub.getCustomer = () => of({ ...CUSTOMER, status: CustomerStatus.Inactive });
    component.form.controls.customerId.setValue(7);
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('#error-order-customer-status'),
    ).not.toBeNull();
    expect(component.isCustomerActive()).toBe(false);
  });

  it('posts the customer id, points and lines on save', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.form.controls.redeemPoints.setValue(10);

    component.save();

    expect(createdOrders).toEqual([
      {
        warehouseId: 1,
        customerId: 7,
        redeemPoints: 10,
        items: [{ itemId: 4, quantity: 2 }],
      },
    ]);
    expect(navigations).toEqual([[['/sales']]]);
  });

  it('loads only active delivery providers for the prefill select', () => {
    expect(component.deliveryProviders().map((p) => p.id)).toEqual([1]);
  });

  it('flags a failing carrier registry without blocking the form', async () => {
    providersResult = throwError(() => ({ status: 403 }));

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.deliveryProviders()).toEqual([]);
    expect(component.deliveryProvidersError()).toBe(true);

    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('#error-order-delivery-providers'),
    ).not.toBeNull();
  });

  it('does not re-quote when only the delivery prefill changes', async () => {
    component.catalog.set([
      { id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 },
    ]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    await waitForQuote();

    const callsBefore = quoteCalls.length;
    expect(callsBefore).toBeGreaterThan(0);

    component.form.controls.shippingProviderId.setValue(1);
    component.form.controls.deliveryCost.setValue(150);
    await waitForQuote();

    // The quote never depends on the delivery prefill.
    expect(quoteCalls.length).toBe(callsBefore);
  });

  it('sends the delivery prefill when the manager provides it', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.form.controls.shippingProviderId.setValue(1);
    component.form.controls.deliveryCost.setValue(150);

    component.save();

    expect(createdOrders).toEqual([
      {
        warehouseId: 1,
        customerId: 7,
        redeemPoints: 0,
        items: [{ itemId: 4, quantity: 2 }],
        shippingProviderId: 1,
        deliveryCost: 150,
      },
    ]);
  });

  it('drops unpicked rows on save and keeps the valid ones', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(2);
    component.addItemRow();

    component.save();

    expect(component.itemsFormArray.length).toBe(1);
    expect(createdOrders[0].items).toEqual([{ itemId: 4, quantity: 2 }]);
  });

  it('does not save without an active customer', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(1);

    component.save();

    expect(createdOrders).toEqual([]);
    expect(component.form.controls.customerId.touched).toBe(true);
  });

  it('does not save for an inactive customer', () => {
    crmStub.getCustomer = () => of({ ...CUSTOMER, status: CustomerStatus.Inactive });
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(1);

    component.save();

    expect(createdOrders).toEqual([]);
  });

  it('shows the backend message when saving fails', () => {
    salesStub.createOrder = () =>
      throwError(
        () => ({
          status: 400,
          error: { detail: 'Неактивний клієнт не може оформлювати замовлення.' },
        }),
      );
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(1);

    component.save();

    expect(component.saveError()).toBe(
      'Неактивний клієнт не може оформлювати замовлення.',
    );
  });

  it('renders the product autocomplete instead of a select', () => {
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('app-ui-autocomplete')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('select#item-0')).toBeNull();
  });

  it('fills the row from an autocomplete selection and shows a stock hint', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.stocks.set([{ ...STOCK_45, itemName: 'Ноутбук' }]);

    component.onItemSelect(0, 4);

    const row = component.itemsFormArray.at(0);
    expect(row.controls.itemId.value).toBe(4);
    expect(row.controls.search.value).toBe('SKU-001 · Ноутбук');
    expect(normalizeSpaces(component.stockHint(0) ?? '')).toBe(
      'Ціна: 100 ₴ · В наявності: 45',
    );
  });

  it('clears a picked item when the autocomplete text changes', () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);
    component.onItemSelect(0, 4);

    component.onItemSearch(0, 'SKU-001 · Ноутбук');
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBe(4);

    component.onItemSearch(0, 'SKU-002');
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBeNull();
  });

  it('marks out-of-stock products as disabled autocomplete options', () => {
    component.catalog.set([
      { id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 },
      { id: 5, code: 'SKU-002', name: 'Миша', basePrice: 50 },
    ]);
    component.form.controls.warehouseId.setValue(1);
    component.stocks.set([STOCK_45]);

    const options = component.itemOptions(0);

    expect(options.map((option) => option.id)).toEqual([4, 5]);
    expect(options[0].disabled).toBe(false);
    expect(normalizeSpaces(options[0].label)).toContain('(в наявності: 45)');
    expect(options[1].disabled).toBe(true);
    expect(normalizeSpaces(options[1].label)).toContain('(немає в наявності)');
  });

  it('restores a saved draft on init', async () => {
    saveDraft({
      warehouseId: 1,
      customerId: 7,
      redeemPoints: 10,
      items: [{ itemId: 4, quantity: 2 }],
      savedAt: '2026-12-07T12:00:00.000Z',
    });
    salesStub.getCatalogItems = () =>
      of([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.form.controls.warehouseId.value).toBe(1);
    expect(component.form.controls.customerId.value).toBe(7);
    expect(component.form.controls.redeemPoints.value).toBe(10);
    expect(component.itemsFormArray.length).toBe(1);
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBe(4);
    expect(component.itemsFormArray.at(0).controls.quantity.value).toBe(2);
    expect(component.itemsFormArray.at(0).controls.search.value).toBe(
      'SKU-001 · Ноутбук',
    );
    expect(component.restoredDraftAt()).toBe('2026-12-07T12:00:00.000Z');
    expect(component.hasDraft()).toBe(true);

    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#notice-order-draft')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-order-draft-clear')).not.toBeNull();
  });

  it('persists form edits to Local Storage', async () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    component.itemsFormArray.at(0).controls.itemId.setValue(4);
    component.itemsFormArray.at(0).controls.quantity.setValue(2);

    await waitForDraft();

    expect(loadDraft()).toMatchObject({
      warehouseId: 1,
      customerId: 7,
      items: [{ itemId: 4, quantity: 2 }],
    });
    expect(component.hasDraft()).toBe(true);
  });

  it('persists the delivery prefill to Local Storage', async () => {
    component.catalog.set([
      { id: 4, code: 'SKU-001', name: 'Test', basePrice: 100 },
    ]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    component.itemsFormArray.at(0).controls.itemId.setValue(4);
    component.form.controls.shippingProviderId.setValue(1);
    component.form.controls.deliveryCost.setValue(150);

    await waitForDraft();

    expect(loadDraft()).toMatchObject({
      warehouseId: 1,
      customerId: 7,
      shippingProviderId: 1,
      deliveryCost: 150,
    });
  });

  it('restores the delivery prefill from a saved draft', async () => {
    saveDraft({
      warehouseId: 1,
      customerId: 7,
      redeemPoints: 0,
      items: [],
      shippingProviderId: 1,
      deliveryCost: 150,
      savedAt: '2026-12-18T12:00:00.000Z',
    });

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.form.controls.shippingProviderId.value).toBe(1);
    expect(component.form.controls.deliveryCost.value).toBe(150);
  });

  it('restores an older draft without delivery fields as unset', async () => {
    saveDraft({
      warehouseId: 1,
      customerId: 7,
      redeemPoints: 0,
      items: [],
      savedAt: '2026-12-18T12:00:00.000Z',
    });

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.form.controls.shippingProviderId.value).toBeNull();
    expect(component.form.controls.deliveryCost.value).toBeNull();
  });

  it('clears the saved draft after the order is created', async () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);
    component.stocks.set([STOCK_45]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    const row = component.itemsFormArray.at(0);
    row.controls.itemId.setValue(4);
    row.controls.quantity.setValue(1);

    await waitForDraft();
    expect(loadDraft()).not.toBeNull();

    component.save();

    expect(loadDraft()).toBeNull();
    expect(component.hasDraft()).toBe(false);
    expect(navigations).toEqual([[['/sales']]]);
  });

  it('clears the draft and resets the form from the header action', async () => {
    component.catalog.set([{ id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 }]);
    component.form.controls.warehouseId.setValue(1);
    component.form.controls.customerId.setValue(7);
    component.itemsFormArray.at(0).controls.itemId.setValue(4);
    await waitForDraft();
    expect(loadDraft()).not.toBeNull();

    component.clearDraftAndReset();

    expect(loadDraft()).toBeNull();
    expect(component.form.controls.warehouseId.value).toBeNull();
    expect(component.form.controls.customerId.value).toBeNull();
    expect(component.itemsFormArray.length).toBe(1);
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBeNull();
    expect(component.hasDraft()).toBe(false);
    expect(component.restoredDraftAt()).toBeNull();
  });

  it('ignores a corrupted draft instead of breaking the page', async () => {
    localStorage.setItem(ORDER_DRAFT_KEY, '{broken json');

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.itemsFormArray.length).toBe(1);
    expect(component.itemsFormArray.at(0).controls.itemId.value).toBeNull();
    expect(component.restoredDraftAt()).toBeNull();
  });

  it('discards a saved draft that has no meaningful content', async () => {
    saveDraft({
      warehouseId: null,
      customerId: null,
      redeemPoints: 0,
      items: [],
      savedAt: '2026-12-07T12:00:00.000Z',
    });

    fixture.destroy();
    fixture = TestBed.createComponent(OrderCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();

    expect(component.restoredDraftAt()).toBeNull();
    expect(component.hasDraft()).toBe(false);
    expect(loadDraft()).toBeNull();
  });
});
