import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of } from 'rxjs';

import {
  InvoiceDto,
  InvoiceQuery,
  InvoiceStatus,
  PagedResult,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';
import { FinanceList } from './invoice-list';

const INVOICE: InvoiceDto = {
  id: 21,
  number: 'INV-000021',
  orderId: 5,
  customerName: 'ТОВ Металоцентр',
  customerInfo: 'м. Київ',
  currency: 'UAH',
  exchangeRate: 1,
  subtotal: 1500,
  totalAmount: 1500,
  status: InvoiceStatus.Issued,
  issuedAt: '2026-12-10T09:00:00Z',
  dueAt: '2026-12-24T09:00:00Z',
  createdAt: '2026-12-10T09:00:00Z',
};

describe('FinanceList', () => {
  let component: FinanceList;
  let fixture: ComponentFixture<FinanceList>;
  let invoiceCalls: InvoiceQuery[] = [];

  let financeStub: {
    getInvoices: (query?: InvoiceQuery) => Observable<PagedResult<InvoiceDto>>;
    updateInvoiceStatus: (id: number, status: string) => Observable<InvoiceDto>;
    syncInvoices: () => Observable<number>;
  };

  beforeEach(async () => {
    invoiceCalls = [];
    financeStub = {
      getInvoices: (query) => {
        invoiceCalls.push(query ?? {});
        return of({ items: [INVOICE], totalCount: 1, page: 1, pageSize: 20 });
      },
      updateInvoiceStatus: (id, status) =>
        of({ ...INVOICE, id, status: Number(status) as InvoiceStatus }),
      syncInvoices: () => of(0),
    };

    await TestBed.configureTestingModule({
      imports: [FinanceList],
      providers: [
        { provide: FinanceService, useValue: financeStub },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(FinanceList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the invoices on init with empty filters', () => {
    expect(invoiceCalls).toHaveLength(1);
    expect(invoiceCalls[0]).toEqual({
      page: 1,
      pageSize: 20,
      status: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('narrows the loaded page client-side without another request', () => {
    const before = invoiceCalls.length;

    component.onSearchInput({ target: { value: 'метало' } } as unknown as Event);

    expect(component.filteredInvoices()).toHaveLength(1);
    expect(invoiceCalls).toHaveLength(before);
  });

  it('applies a status change at once and resets to the first page', () => {
    component.page.set(2);

    component.onStatusChange({ target: { value: '1' } } as unknown as Event);

    expect(invoiceCalls).toHaveLength(2);
    expect(invoiceCalls[1]).toEqual({
      page: 1,
      pageSize: 20,
      status: '1',
      fromDate: undefined,
      toDate: undefined,
    });
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('derives hasActiveFilters and resets every filter', () => {
    component.onSearchInput({ target: { value: 'INV' } } as unknown as Event);
    component.onStatusChange({ target: { value: '0' } } as unknown as Event);
    component.onFromDateChange({ target: { value: '2026-12-01' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();

    expect(component.search()).toBe('');
    expect(component.statusFilter()).toBe('');
    expect(component.fromDate()).toBe('');
    expect(component.toDate()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
    expect(invoiceCalls.at(-1)).toEqual({
      page: 1,
      pageSize: 20,
      status: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
  });
});
