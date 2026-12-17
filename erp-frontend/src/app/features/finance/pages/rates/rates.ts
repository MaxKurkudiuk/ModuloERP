import {
  ChangeDetectionStrategy,
  Component,
  OnDestroy,
  computed,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { formatMoney } from '../../../../shared/utils/format';
import { createDebouncer } from '../../../../shared/utils/debounce';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import {
  CurrencyRateDto,
  PagedResult,
  RefreshRatesDto,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

@Component({
  selector: 'app-rates-list',
  imports: [DatePipe, FormsModule, UiButton, UiModal, UiToasts],
  templateUrl: './rates.html',
  styleUrl: './rates.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RatesList implements OnDestroy {
  private readonly finance = inject(FinanceService);

  readonly rates = signal<CurrencyRateDto[]>([]);
  readonly totalCount = signal(0);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly currencyFilter = signal('');
  readonly fromDate = signal('');
  readonly toDate = signal('');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () =>
      this.currencyFilter().trim() !== '' ||
      this.fromDate() !== '' ||
      this.toDate() !== '',
  );

  readonly sortBy = signal<'currencyCode' | 'rate' | 'effectiveDate' | 'source' | 'fetchedAt' | null>(null);
  readonly sortDir = signal<'asc' | 'desc'>('asc');

  readonly sortedRates = computed(() => {
    const key = this.sortBy();
    const dir = this.sortDir();
    let items = [...this.rates()];
    if (key) {
      items.sort((a, b) => {
        const av = a[key];
        const bv = b[key];
        let cmp: number;
        if (typeof av === 'string' && typeof bv === 'string') {
          cmp = av.localeCompare(bv, 'uk', { numeric: true });
        } else {
          cmp = Number(av) < Number(bv) ? -1 : Number(av) > Number(bv) ? 1 : 0;
        }
        return dir === 'asc' ? cmp : -cmp;
      });
    }
    return items;
  });

  readonly refreshCurrency = signal('');
  readonly refreshDate = signal('');

  readonly isRefreshing = signal(false);
  readonly refreshError = signal<string | null>(null);
  readonly showRefreshModal = signal(false);

  // The currency filter is a server-side text search, so keystrokes are
  // batched into a single request. The window is cancelled when an instant
  // control (date picker, reset) takes over, so no stale request lands
  // after it.
  private readonly searchDebouncer = createDebouncer(() => this.onFilterChange(), 300);

  ngOnInit(): void {
    this.loadRates();
    const today = new Date().toISOString().split('T')[0];
    this.refreshDate.set(today);
  }

  ngOnDestroy(): void {
    this.searchDebouncer.cancel();
  }

  openRefreshModal(): void {
    const today = new Date().toISOString().split('T')[0];
    this.refreshDate.set(today);
    this.refreshError.set(null);
    this.showRefreshModal.set(true);
  }

  closeRefreshModal(): void {
    this.showRefreshModal.set(false);
    this.refreshError.set(null);
  }

  loadRates(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.finance.getRates({
      currencyCode: this.currencyFilter() || undefined,
      fromDate: this.fromDate() || undefined,
      toDate: this.toDate() || undefined,
    }).subscribe({
      next: (result) => {
        this.rates.set(result.items);
        this.totalCount.set(result.totalCount);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити курси');
        this.isLoading.set(false);
      },
    });
  }

  onFilterChange(): void {
    this.loadRates();
  }

  onCurrencyInput(event: Event): void {
    this.currencyFilter.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.searchDebouncer.schedule();
  }

  // Date pickers fire change once a day is chosen, so the list refreshes
  // instantly like every other filter toolbar in the app.
  onFromDateChange(event: Event): void {
    this.searchDebouncer.cancel();
    this.fromDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onToDateChange(event: Event): void {
    this.searchDebouncer.cancel();
    this.toDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  resetFilters(): void {
    this.searchDebouncer.cancel();
    this.currencyFilter.set('');
    this.fromDate.set('');
    this.toDate.set('');
    this.onFilterChange();
  }

  toggleSort(key: 'currencyCode' | 'rate' | 'effectiveDate' | 'source' | 'fetchedAt'): void {
    if (this.sortBy() === key) {
      this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortBy.set(key);
      this.sortDir.set('asc');
    }
  }

  sortArrow(key: 'currencyCode' | 'rate' | 'effectiveDate' | 'source' | 'fetchedAt'): string {
    if (this.sortBy() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  money(value: number): string {
    return formatMoney(value);
  }

  refresh(): void {
    this.isRefreshing.set(true);
    this.refreshError.set(null);
    const dto: RefreshRatesDto = {
      currencyCode: this.refreshCurrency() || undefined,
      date: this.refreshDate() || undefined,
    };
    this.finance.refreshRates(dto).subscribe({
      next: (refreshed) => {
        this.isRefreshing.set(false);
        this.loadRates();
        this.showRefreshModal.set(false);
      },
      error: () => {
        this.isRefreshing.set(false);
        this.refreshError.set('Не вдалося оновити курси з НБУ');
      },
    });
  }
}
