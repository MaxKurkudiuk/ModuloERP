import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of } from 'rxjs';

import {
  FinancialTransactionDto,
  PagedResult,
  TransactionCategory,
  TransactionQuery,
  TransactionType,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';
import { TransactionsList } from './transactions';

const TX: FinancialTransactionDto = {
  id: 11,
  type: TransactionType.Income,
  category: TransactionCategory.Sales,
  amount: 1500,
  currency: 'UAH',
  exchangeRate: 1,
  amountBase: 1500,
  occurredAt: '2026-12-15T10:00:00Z',
  description: 'Оплата за замовлення',
  createdBy: 'admin@erp.local',
  createdAt: '2026-12-15T10:00:00Z',
};

describe('TransactionsList', () => {
  let component: TransactionsList;
  let fixture: ComponentFixture<TransactionsList>;
  let txCalls: TransactionQuery[] = [];

  let financeStub: {
    getTransactions: (query?: TransactionQuery) => Observable<PagedResult<FinancialTransactionDto>>;
    createTransaction: (dto: unknown) => Observable<FinancialTransactionDto>;
    getRate: (currencyCode: string, date?: string) => Observable<number>;
  };

  beforeEach(async () => {
    txCalls = [];
    financeStub = {
      getTransactions: (query) => {
        txCalls.push(query ?? {});
        return of({ items: [TX], totalCount: 1, page: 1, pageSize: 20 });
      },
      createTransaction: () => of(TX),
      getRate: () => of(41.5),
    };

    await TestBed.configureTestingModule({
      imports: [TransactionsList],
      providers: [
        { provide: FinanceService, useValue: financeStub },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(TransactionsList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the transactions on init with empty filters', () => {
    expect(txCalls).toHaveLength(1);
    expect(txCalls[0]).toEqual({
      page: 1,
      pageSize: 20,
      type: undefined,
      category: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('applies a type change at once and resets to the first page', () => {
    component.page.set(3);

    component.onTypeChange({ target: { value: '1' } } as unknown as Event);

    expect(txCalls).toHaveLength(2);
    expect(txCalls[1]).toEqual({
      page: 1,
      pageSize: 20,
      type: '1',
      category: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('applies a date change as soon as the picker fires', () => {
    component.onToDateChange({ target: { value: '2026-12-17' } } as unknown as Event);

    expect(txCalls).toHaveLength(2);
    expect(txCalls[1].toDate).toBe('2026-12-17');
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('derives hasActiveFilters and resets every filter', () => {
    component.onTypeChange({ target: { value: '0' } } as unknown as Event);
    component.onCategoryChange({ target: { value: '0' } } as unknown as Event);
    component.onFromDateChange({ target: { value: '2026-12-01' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();

    expect(component.typeFilter()).toBe('');
    expect(component.categoryFilter()).toBe('');
    expect(component.fromDate()).toBe('');
    expect(component.toDate()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
    expect(txCalls.at(-1)).toEqual({
      page: 1,
      pageSize: 20,
      type: undefined,
      category: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
  });
});
