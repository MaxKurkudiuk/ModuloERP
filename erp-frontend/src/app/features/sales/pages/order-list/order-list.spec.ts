import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { OrderDetails, OrderStatus } from '../../models/sales.models';
import { SalesService } from '../../services/sales';
import { OrderList } from './order-list';

const SAMPLE_ORDER: OrderDetails = {
  id: 7,
  userId: 2,
  status: OrderStatus.Pending,
  totalAmount: 25999,
  createdAt: '2026-10-12T10:00:00Z',
  customerInfo: '{"name":"E2E","phone":"0843422312"}',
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

  beforeEach(async () => {
    const salesStub = {
      getOrders: () => of([SAMPLE_ORDER]),
    };
    const routerStub = {
      navigate: () => Promise.resolve(true),
    };
    await TestBed.configureTestingModule({
      imports: [OrderList],
      providers: [
        { provide: SalesService, useValue: salesStub },
        { provide: Router, useValue: routerStub },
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

  it('parses customer name and phone from customerInfo', () => {
    expect(component.customerOf(SAMPLE_ORDER)).toEqual({
      name: 'E2E',
      phone: '0843422312',
    });
  });

  it('maps status to Ukrainian label', () => {
    expect(component.statusLabel(OrderStatus.Pending)).toBe('Очікує');
  });

  it('computes item line total', () => {
    expect(component.lineTotal(SAMPLE_ORDER.items[0])).toBe(25999);
  });

  it('formats money with thousand separators and hryvnia sign', () => {
    expect(normalizeSpaces(component.money(25999))).toBe('25 999 ₴');
    expect(normalizeSpaces(component.money(12999.5))).toBe('12 999,5 ₴');
  });

  it('formats local 10-digit phones, passes the rest through', () => {
    expect(component.displayPhone(SAMPLE_ORDER)).toBe('+38 (084) 342-23-12');
    const intl = { ...SAMPLE_ORDER, customerInfo: '{"name":"E2E","phone":"+380501234567"}' };
    expect(component.displayPhone(intl)).toBe('+380501234567');
    const missing = { ...SAMPLE_ORDER, customerInfo: '{}' };
    expect(component.displayPhone(missing)).toBe('—');
  });
});
