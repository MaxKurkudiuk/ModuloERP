import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of } from 'rxjs';

import { FinanceSummaryDto, PagedResult } from '../../models/finance.models';
import { FinanceService } from '../../services/finance';
import { FinanceSummary } from './summary';

const SUMMARY: FinanceSummaryDto = {
  income: 1200,
  expenses: 500,
  netProfit: 700,
  invoicesIssued: 4,
  invoicesPaid: 2,
  unpaidAmount: 300,
  periodFrom: '2026-12-01',
  periodTo: '2026-12-17',
};

describe('FinanceSummary', () => {
  let component: FinanceSummary;
  let fixture: ComponentFixture<FinanceSummary>;
  let summaryCalls: { from: string | undefined; to: string | undefined }[] = [];

  let financeStub: {
    getSummary: (from?: string, to?: string) => Observable<FinanceSummaryDto>;
    getTransactions: (query: unknown) => Observable<PagedResult<unknown>>;
  };

  beforeEach(async () => {
    summaryCalls = [];
    financeStub = {
      getSummary: (from?: string, to?: string) => {
        summaryCalls.push({ from, to });
        return of(SUMMARY);
      },
      getTransactions: () => of({ items: [], totalCount: 0, page: 1, pageSize: 10 }),
    };

    await TestBed.configureTestingModule({
      imports: [FinanceSummary],
      providers: [
        { provide: FinanceService, useValue: financeStub },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(FinanceSummary);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the summary on init with an empty period', () => {
    expect(summaryCalls).toEqual([{ from: undefined, to: undefined }]);
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('applies a date change as soon as the picker fires', () => {
    component.onFromDateChange({ target: { value: '2026-12-01' } } as unknown as Event);

    expect(summaryCalls).toHaveLength(2);
    expect(summaryCalls[1]).toEqual({ from: '2026-12-01', to: undefined });
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('derives hasActiveFilters and resets both dates', () => {
    component.onToDateChange({ target: { value: '2026-12-17' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.resetFilters();

    expect(component.fromDate()).toBe('');
    expect(component.toDate()).toBe('');
    expect(component.hasActiveFilters()).toBe(false);
    expect(summaryCalls.at(-1)).toEqual({ from: undefined, to: undefined });
  });
});
