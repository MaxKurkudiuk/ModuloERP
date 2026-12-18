import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, ReplaySubject, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import {
  FiscalProvider,
  FiscalReceipt,
  FiscalReceiptQuery,
  FiscalReceiptStatus,
} from '../../models/fiscal.models';
import { FiscalService } from '../../services/fiscal';
import { FiscalReceiptList } from './fiscal-receipt-list';

const FAILED_RECEIPT: FiscalReceipt = {
  id: 11,
  orderId: 7,
  provider: FiscalProvider.Checkbox,
  receiptNumber: null,
  fiscalSign: null,
  amount: 1500,
  status: FiscalReceiptStatus.Failed,
  errorMessage: 'Провайдер недоступний',
  sentAt: '2026-12-15T10:00:00Z',
  updatedAt: '2026-12-15T10:05:00Z',
};

const SENT_RECEIPT: FiscalReceipt = {
  id: 12,
  orderId: 8,
  provider: FiscalProvider.VchasnoCasa,
  receiptNumber: 'ЧЕК-000012',
  fiscalSign: 'PRRO-123',
  amount: 2500,
  status: FiscalReceiptStatus.Sent,
  errorMessage: null,
  sentAt: '2026-12-16T09:00:00Z',
  updatedAt: '2026-12-16T09:00:00Z',
};

describe('FiscalReceiptList', () => {
  let component: FiscalReceiptList;
  let fixture: ComponentFixture<FiscalReceiptList>;
  let receiptCalls: FiscalReceiptQuery[] = [];
  let reissueCalls: number[] = [];
  let reissueResult: Observable<FiscalReceipt> | null = null;
  let listResult: Observable<unknown> | null = null;

  let fiscalStub: {
    getReceipts: (query?: FiscalReceiptQuery) => Observable<unknown>;
    reissueReceipt: (id: number) => Observable<FiscalReceipt>;
  };

  // The real root ToastService is used (UiToasts reads its signal); tests
  // assert on the signal contents instead of stubbing show().
  function toastTexts(): string[] {
    return TestBed.inject(ToastService)
      .toasts()
      .map((t) => t.message);
  }

  beforeEach(async () => {
    receiptCalls = [];
    reissueCalls = [];
    reissueResult = null;
    listResult = null;

    fiscalStub = {
      // Echoes the requested paging so onPage/prev/next assertions hold.
      getReceipts: (query) => {
        receiptCalls.push(query ?? {});
        return (
          listResult ??
          of({
            items: [FAILED_RECEIPT, SENT_RECEIPT],
            totalCount: 45,
            page: query?.page ?? 1,
            pageSize: query?.pageSize ?? 20,
          })
        );
      },
      reissueReceipt: (id) => {
        reissueCalls.push(id);
        return (
          reissueResult ??
          of({
            ...FAILED_RECEIPT,
            status: FiscalReceiptStatus.Sent,
            receiptNumber: 'ЧЕК-000011',
          })
        );
      },
    };

    await TestBed.configureTestingModule({
      imports: [FiscalReceiptList],
      providers: [{ provide: FiscalService, useValue: fiscalStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(FiscalReceiptList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the receipts on init with empty filters', () => {
    expect(receiptCalls).toHaveLength(1);
    expect(receiptCalls[0]).toEqual({
      page: 1,
      pageSize: 20,
      provider: undefined,
      status: undefined,
    });
    expect(component.receipts()).toHaveLength(2);
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('reloads with the numeric provider filter and resets to the first page', () => {
    component.page.set(2);

    component.onProviderChange({ target: { value: '1' } } as unknown as Event);

    expect(receiptCalls).toHaveLength(2);
    expect(receiptCalls[1]).toEqual({
      page: 1,
      pageSize: 20,
      provider: FiscalProvider.VchasnoCasa,
      status: undefined,
    });
    expect(component.hasActiveFilters()).toBe(true);
  });

  it('reloads with the numeric status filter', () => {
    component.onStatusChange({ target: { value: '1' } } as unknown as Event);

    expect(receiptCalls).toHaveLength(2);
    expect(receiptCalls[1].status).toBe(FiscalReceiptStatus.Failed);
  });

  it('clears every filter and reloads on reset', () => {
    component.onProviderChange({ target: { value: '1' } } as unknown as Event);
    component.onStatusChange({ target: { value: '1' } } as unknown as Event);

    component.resetFilters();

    expect(component.hasActiveFilters()).toBe(false);
    expect(receiptCalls[receiptCalls.length - 1]).toEqual({
      page: 1,
      pageSize: 20,
      provider: undefined,
      status: undefined,
    });
  });

  it('keeps the pagination inside the page range', () => {
    component.prevPage();
    expect(receiptCalls).toHaveLength(1);

    component.nextPage();
    expect(component.page()).toBe(2);
    component.nextPage();
    expect(component.page()).toBe(3);
    component.nextPage();
    expect(component.page()).toBe(3);
  });

  it('offers reissue only for Failed receipts', () => {
    const [failed, sent] = component.receipts();
    expect(component.canReissue(failed)).toBe(true);
    expect(component.canReissue(sent)).toBe(false);
  });

  it('replaces the row and toasts when the reissue succeeds', () => {
    component.reissue(11);

    expect(reissueCalls).toEqual([11]);
    const row = component.receipts().find((r) => r.id === 11);
    expect(row?.status).toBe(FiscalReceiptStatus.Sent);
    expect(row?.receiptNumber).toBe('ЧЕК-000011');
    expect(toastTexts().join(' ')).toContain('#11');
    expect(component.reissuingIds().has(11)).toBe(false);
  });

  it('toasts the provider refusal when the reissue fails again', () => {
    // A repeated provider failure is 200 with the refreshed Failed row.
    reissueResult = of({ ...FAILED_RECEIPT, errorMessage: 'Невірний код' });

    component.reissue(11);

    expect(component.receipts().find((r) => r.id === 11)?.status).toBe(
      FiscalReceiptStatus.Failed,
    );
    expect(toastTexts().join(' ')).toContain('Невірний код');
  });

  it('toasts the backend message when the API refuses the reissue', () => {
    reissueResult = throwError(() => ({
      status: 400,
      error: { detail: 'Чек не можна перевідправити.' },
    }));

    component.reissue(11);

    expect(toastTexts().join(' ')).toContain('Чек не можна перевідправити.');
    // The row stays untouched after a refused reissue.
    expect(component.receipts().find((r) => r.id === 11)?.status).toBe(
      FiscalReceiptStatus.Failed,
    );
    expect(component.reissuingIds().has(11)).toBe(false);
  });

  it('ignores a second reissue click while the request is in flight', () => {
    const pending = new ReplaySubject<FiscalReceipt>(1);
    reissueResult = pending.asObservable();

    component.reissue(11);
    expect(component.reissuingIds().has(11)).toBe(true);
    // The row disables while its request is in flight.
    expect(component.canReissue(component.receipts()[0])).toBe(false);

    component.reissue(11);
    expect(reissueCalls).toHaveLength(1);

    pending.next({ ...FAILED_RECEIPT, status: FiscalReceiptStatus.Sent });
    // HTTP responses complete after the value.
    pending.complete();
    expect(component.reissuingIds().has(11)).toBe(false);
  });

  it('shows the load error banner when the receipts request fails', () => {
    listResult = throwError(() => ({ status: 500 }));

    component.loadReceipts();

    expect(component.loadError()).toBe('Не вдалося завантажити фіскальні чеки.');
    expect(component.isLoading()).toBe(false);
  });

  it('shows the empty state when there are no receipts', async () => {
    listResult = of({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [FiscalReceiptList],
      providers: [{ provide: FiscalService, useValue: fiscalStub }],
    }).compileComponents();

    const fresh = TestBed.createComponent(FiscalReceiptList);
    fresh.detectChanges();
    await fresh.whenStable();

    const html = fresh.nativeElement as HTMLElement;
    expect(html.querySelector('#empty-fiscal')).not.toBeNull();
    // Nothing to page through: the pager stays disabled.
    const next = html.querySelector('#btn-next-fiscal') as HTMLButtonElement;
    expect(next.disabled).toBe(true);
  });

  it('reloads the list when a successful reissue leaves the status filter', () => {
    component.onStatusChange({ target: { value: '1' } } as unknown as Event);
    const callsAfterFilter = receiptCalls.length;

    // The default stub answers Sent: the row no longer matches Failed.
    component.reissue(11);

    expect(receiptCalls).toHaveLength(callsAfterFilter + 1);
    expect(receiptCalls[receiptCalls.length - 1].status).toBe(
      FiscalReceiptStatus.Failed,
    );
  });

  it('keeps the in-place row update when the reissue still matches the filter', () => {
    component.onStatusChange({ target: { value: '1' } } as unknown as Event);
    const callsAfterFilter = receiptCalls.length;
    reissueResult = of({ ...FAILED_RECEIPT, errorMessage: 'Невірний код' });

    component.reissue(11);

    // Still Failed → matches the filter → no reload, row replaced in place.
    expect(receiptCalls).toHaveLength(callsAfterFilter);
    expect(component.receipts().find((r) => r.id === 11)?.status).toBe(
      FiscalReceiptStatus.Failed,
    );
  });
});
