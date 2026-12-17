import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of } from 'rxjs';

import { CurrencyRateDto, PagedResult } from '../../models/finance.models';
import { FinanceService } from '../../services/finance';
import { RatesList } from './rates';

const RATE: CurrencyRateDto = {
  id: 1,
  currencyCode: 'USD',
  rate: 41.5,
  effectiveDate: '2026-12-16',
  source: 'NBU',
  fetchedAt: '2026-12-16T15:00:00Z',
};

type RateQuery = {
  currencyCode?: string;
  fromDate?: string;
  toDate?: string;
};

describe('RatesList', () => {
  let component: RatesList;
  let fixture: ComponentFixture<RatesList>;
  let rateCalls: RateQuery[] = [];

  let financeStub: {
    getRates: (query: RateQuery) => Observable<PagedResult<CurrencyRateDto>>;
    refreshRates: (dto: unknown) => Observable<unknown>;
  };

  beforeEach(async () => {
    rateCalls = [];
    financeStub = {
      getRates: (query) => {
        rateCalls.push(query);
        return of({ items: [RATE], totalCount: 1, page: 1, pageSize: 20 });
      },
      refreshRates: () => of({}),
    };

    await TestBed.configureTestingModule({
      imports: [RatesList],
      providers: [{ provide: FinanceService, useValue: financeStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(RatesList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the rates on init with empty filters', () => {
    expect(rateCalls).toHaveLength(1);
    expect(rateCalls[0]).toEqual({
      currencyCode: undefined,
      fromDate: undefined,
      toDate: undefined,
    });
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('debounces the currency filter before hitting the API', () => {
    vi.useFakeTimers();
    try {
      component.onCurrencyInput({ target: { value: 'USD' } } as unknown as Event);
      expect(rateCalls).toHaveLength(1);

      vi.advanceTimersByTime(300);
      expect(rateCalls).toHaveLength(2);
      expect(rateCalls[1].currencyCode).toBe('USD');
    } finally {
      vi.useRealTimers();
    }
  });

  it('applies a date change as soon as the picker fires', () => {
    component.onFromDateChange({ target: { value: '2026-12-01' } } as unknown as Event);

    expect(rateCalls).toHaveLength(2);
    expect(rateCalls[1].fromDate).toBe('2026-12-01');
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('derives hasActiveFilters and resets every filter', () => {
    vi.useFakeTimers();
    try {
      component.onCurrencyInput({ target: { value: 'USD' } } as unknown as Event);
      component.onToDateChange({ target: { value: '2026-12-17' } } as unknown as Event);
      expect(component.hasActiveFilters()).toBe(true);

      component.resetFilters();

      expect(component.currencyFilter()).toBe('');
      expect(component.fromDate()).toBe('');
      expect(component.toDate()).toBe('');
      expect(component.hasActiveFilters()).toBe(false);
      expect(rateCalls.at(-1)).toEqual({
        currencyCode: undefined,
        fromDate: undefined,
        toDate: undefined,
      });
    } finally {
      vi.useRealTimers();
    }
  });
});
