import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';

import { AuthService } from '../../../../core/services/auth.service';
import { OrderDetails, OrderStatus, PaymentStatus } from '../../../sales/models/sales.models';
import {
  CustomerDetails as CustomerDetailsModel,
  CustomerInteraction,
  CustomerStatus,
  DiscountRule,
  DiscountType,
  InteractionType,
  LoyaltyLedger,
  LoyaltyTier,
  LoyaltyTierInfo,
  LoyaltyTransactionType,
} from '../../models/crm.models';
import { CustomerDetails } from './customer-details';

describe('CustomerDetails', () => {
  let fixture: ComponentFixture<CustomerDetails>;
  let component: CustomerDetails;
  let http: HttpTestingController;
  let auth: AuthService;

  const tiers: LoyaltyTierInfo[] = [
    { tier: LoyaltyTier.Bronze, name: 'Бронза', minLifetimeValue: 0, discountPercent: 0 },
    { tier: LoyaltyTier.Silver, name: 'Срібло', minLifetimeValue: 10000, discountPercent: 3 },
  ];

  const customer: CustomerDetailsModel = {
    id: 7,
    code: 'CUS-000007',
    name: 'Іван Петренко',
    phone: '+380671234567',
    email: 'ivan@example.com',
    address: 'м. Київ',
    notes: 'Постійний клієнт',
    status: CustomerStatus.Active,
    ordersCount: 4,
    totalSpent: 12000,
    pipelineAmount: 500,
    firstOrderAt: '2026-01-05T09:00:00Z',
    lastOrderAt: '2026-02-01T10:15:00Z',
    rfmScore: '345',
    rfmSegment: 'Loyal',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-02-01T00:00:00Z',
    loyalty: {
      pointsBalance: 1250,
      tier: LoyaltyTier.Silver,
      totalEarned: 1300,
      totalRedeemed: 50,
      updatedAt: '2026-02-01T00:00:00Z',
    },
  };

  const interactions: CustomerInteraction[] = [
    {
      id: 11,
      customerId: 7,
      type: InteractionType.Call,
      subject: 'Дзвінок щодо доставки',
      notes: 'Клієнт підтвердив адресу',
      occurredAt: '2026-02-02T10:00:00Z',
      createdBy: 'admin@example.com',
      createdAt: '2026-02-02T10:00:00Z',
    },
  ];

  const ledger: LoyaltyLedger = {
    customerId: 7,
    pointsBalance: 1250,
    tier: LoyaltyTier.Silver,
    totalEarned: 1300,
    totalRedeemed: 50,
    transactions: [
      {
        id: 1,
        orderId: 9,
        type: LoyaltyTransactionType.Earn,
        points: 100,
        reason: 'Нарахування балів за замовлення',
        createdAt: '2026-02-01T10:15:00Z',
      },
      {
        id: 2,
        orderId: 9,
        type: LoyaltyTransactionType.Redeem,
        points: 50,
        reason: 'Списання балів за замовлення',
        createdAt: '2026-02-01T10:15:00Z',
      },
      {
        id: 3,
        orderId: null,
        type: LoyaltyTransactionType.Adjust,
        points: -25,
        reason: 'Компенсація (admin@example.com)',
        createdAt: '2026-02-03T08:00:00Z',
      },
    ],
  };

  const orders: OrderDetails[] = [
    {
      id: 9,
      userId: 2,
      customerId: 7,
      customerName: 'Іван Петренко',
      customerPhone: '+380671234567',
      status: OrderStatus.Paid,
      paymentStatus: PaymentStatus.Paid,
      subtotal: 1000,
      discountPercent: 5,
      discountAmount: 50,
      pointsRedeemed: 100,
      pointsDiscountAmount: 100,
      totalAmount: 850,
      createdAt: '2026-02-01T10:15:00Z',
      refundRequired: false,
      items: [],
    },
  ];

  // The card filters client-side: only the rule matching the customer's tier
  // (Silver) and segment (Loyal) inside its window should be listed.
  const discountRules: DiscountRule[] = [
    {
      id: 21,
      name: 'Лояльний клієнт',
      type: DiscountType.Percent,
      value: 5,
      appliesToTier: LoyaltyTier.Silver,
      appliesToSegment: 'Loyal',
      minOrderAmount: 500,
      // Far-future window: keeps the rule "currently applicable" on any run
      // date (a 2026/2027 window would expire at the year boundary).
      validFrom: '2020-01-01T00:00:00Z',
      validTo: '2099-12-31T00:00:00Z',
      priority: 10,
      isActive: true,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
    },
    {
      id: 22,
      name: 'Золота акція',
      type: DiscountType.Percent,
      value: 8,
      appliesToTier: LoyaltyTier.Gold,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: null,
      validTo: null,
      priority: 0,
      isActive: true,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
    },
    {
      id: 23,
      name: 'Минула акція',
      type: DiscountType.Fixed,
      value: 100,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: '2025-01-01T00:00:00Z',
      validTo: '2025-12-31T00:00:00Z',
      priority: 0,
      isActive: true,
      createdAt: '2025-01-01T00:00:00Z',
      updatedAt: '2025-01-01T00:00:00Z',
    },
    {
      id: 24,
      name: 'Вимкнене правило',
      type: DiscountType.Percent,
      value: 3,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: null,
      validTo: null,
      priority: 0,
      isActive: false,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CustomerDetails],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: '7' }) } },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CustomerDetails);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    setRole('Admin');
  });

  afterEach(() => http.verify());

  function setRole(role: string): void {
    auth.currentUser.set({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'tester@example.com',
      role,
    });
  }

  function flushInitial(options: { discounts?: boolean } = {}): void {
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('crm/customers/7')).flush(customer);
    http.expectOne((r) => r.url.endsWith('crm/loyalty/tiers')).flush(tiers);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/interactions')).flush(interactions);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/loyalty')).flush(ledger);
    http
      .expectOne((r) => r.url.endsWith('orders'))
      .flush(orders);
    // Admin/Manager also load the rule catalogue for the discounts card.
    if (options.discounts !== false) {
      http.expectOne((r) => r.url.endsWith('crm/discount-rules')).flush(discountRules);
    }
    fixture.detectChanges();
  }

  function normalize(text: string): string {
    return text.replace(/\u00a0/g, ' ');
  }

  it('renders the metrics header', () => {
    flushInitial();

    const text = normalize(fixture.nativeElement.textContent ?? '');
    expect(text).toContain('Іван Петренко');
    expect(text).toContain('CUS-000007');
    expect(text).toContain('12 000 ₴');
    expect(text).toContain('1 250');
    expect(text).toContain('Срібло');
    expect(text).toContain('Знижка 3%');
    expect(text).toContain('Лояльний');
    expect(text).toContain('Оцінка 345');
  });

  it('renders the interactions timeline and the order history', () => {
    flushInitial();

    expect(
      fixture.nativeElement.querySelector('#interaction-11'),
    ).not.toBeNull();
    const ordersTable = fixture.nativeElement.querySelector(
      '#table-customer-orders',
    ) as HTMLElement;
    expect(normalize(ordersTable.textContent ?? '')).toContain('#9');
    expect(normalize(ordersTable.textContent ?? '')).toContain('850 ₴');
  });

  it('signs ledger points from the transaction type', () => {
    flushInitial();

    expect(component.ledgerPoints(ledger.transactions[0])).toBe('+100');
    expect(component.ledgerPoints(ledger.transactions[1])).toBe('-50');
    expect(component.ledgerPoints(ledger.transactions[2])).toBe('-25');
  });

  it('shows empty states when there is no history', () => {
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('crm/customers/7')).flush(customer);
    http.expectOne((r) => r.url.endsWith('crm/loyalty/tiers')).flush(tiers);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/interactions')).flush([]);
    http
      .expectOne((r) => r.url.endsWith('crm/customers/7/loyalty'))
      .flush({ ...ledger, transactions: [] });
    http.expectOne((r) => r.url.endsWith('orders')).flush([]);
    http.expectOne((r) => r.url.endsWith('crm/discount-rules')).flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#empty-customer-interactions')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#empty-customer-orders')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#empty-customer-ledger')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#empty-customer-discounts')).not.toBeNull();
  });

  it('explains a missing customer', () => {
    fixture.detectChanges();
    http
      .expectOne((r) => r.url.endsWith('crm/customers/7'))
      .flush({}, { status: 404, statusText: 'Not Found' });
    http.expectOne((r) => r.url.endsWith('crm/loyalty/tiers')).flush(tiers);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/interactions')).flush([]);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/loyalty')).flush(ledger);
    http.expectOne((r) => r.url.endsWith('orders')).flush([]);
    http.expectOne((r) => r.url.endsWith('crm/discount-rules')).flush(discountRules);
    fixture.detectChanges();

    expect(
      (fixture.nativeElement.querySelector('#error-customer') as HTMLElement).textContent,
    ).toContain('Клієнта не знайдено');
  });

  it('hides management actions from a warehouse worker', () => {
    setRole('WarehouseWorker');
    flushInitial({ discounts: false });

    expect(fixture.nativeElement.querySelector('#btn-edit-customer')).toBeNull();
    expect(fixture.nativeElement.querySelector('#section-customer-actions')).toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-add-interaction')).toBeNull();
    expect(fixture.nativeElement.querySelector('#section-customer-discounts')).toBeNull();
    http.expectNone((r) => r.url.endsWith('crm/discount-rules'));
  });

  it('lists only the rules that apply to the customer right now', () => {
    flushInitial();

    const table = fixture.nativeElement.querySelector(
      '#table-customer-discounts',
    ) as HTMLElement;
    const text = normalize(table.textContent ?? '');
    expect(text).toContain('Лояльний клієнт');
    expect(text).toContain('5%');
    expect(text).toContain('500 ₴');
    expect(text).not.toContain('Золота акція');
    expect(text).not.toContain('Минула акція');
    expect(text).not.toContain('Вимкнене правило');
    expect(normalize(fixture.nativeElement.textContent ?? '')).toContain('Базовий рівень: 3%');
  });

  it('confirms a status change before patching it', () => {
    flushInitial();

    component.askStatus(CustomerStatus.Blocked);
    expect(component.showStatusModal()).toBe(true);
    expect(component.statusConfirmMessage()).toContain('заблоковано');

    component.confirmStatus();
    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7/status'));
    expect(req.request.method).toBe('PATCH');
    expect(req.request.body).toEqual({ status: CustomerStatus.Blocked });
    req.flush({ ...customer, status: CustomerStatus.Blocked });

    expect(component.customer()?.status).toBe(CustomerStatus.Blocked);
    expect(component.showStatusModal()).toBe(false);
  });

  it('adjusts points and reloads the balance and ledger', () => {
    flushInitial();

    component.openAdjust();
    component.adjustForm.setValue({ points: 100, reason: 'Компенсація' });
    component.saveAdjust();

    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7/points/adjust'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ points: 100, reason: 'Компенсація' });
    req.flush({
      customerId: 7,
      appliedPoints: 100,
      pointsBalance: 1350,
      totalEarned: 1400,
      totalRedeemed: 50,
    });

    http.expectOne((r) => r.url.endsWith('crm/customers/7')).flush(customer);
    http.expectOne((r) => r.url.endsWith('crm/customers/7/loyalty')).flush(ledger);

    expect(component.showAdjustModal()).toBe(false);
  });

  it('rejects a zero points adjustment without calling the API', () => {
    flushInitial();

    component.openAdjust();
    component.adjustForm.setValue({ points: 0, reason: 'Нуль' });
    component.saveAdjust();

    http.expectNone((r) => r.url.endsWith('points/adjust'));
    expect(component.adjustForm.controls.points.hasError('nonZeroInteger')).toBe(true);
  });

  it('adds an interaction and prepends it to the timeline', () => {
    flushInitial();

    component.openInteraction();
    component.interactionForm.setValue({
      type: InteractionType.Meeting,
      subject: 'Зустріч у офісі',
      notes: '',
      occurredAt: '2026-02-04T10:00',
    });
    component.saveInteraction();

    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7/interactions'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body.type).toBe(InteractionType.Meeting);
    expect(req.request.body.subject).toBe('Зустріч у офісі');
    expect(req.request.body.notes).toBeNull();
    expect(req.request.body.occurredAt).toBe(new Date('2026-02-04T10:00').toISOString());

    const created: CustomerInteraction = {
      ...interactions[0],
      id: 12,
      type: InteractionType.Meeting,
      subject: 'Зустріч у офісі',
    };
    req.flush(created);

    expect(component.interactions()[0].id).toBe(12);
    expect(component.showInteractionModal()).toBe(false);
  });

  it('recalculates the metrics and reloads the card', () => {
    flushInitial();

    component.recalculate();
    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7/recalculate-metrics'));
    expect(req.request.method).toBe('POST');
    req.flush(null);

    http.expectOne((r) => r.url.endsWith('crm/customers/7')).flush(customer);
    expect(component.isRecalculating()).toBe(false);
  });
});
