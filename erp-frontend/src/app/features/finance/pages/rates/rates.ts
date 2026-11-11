import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { formatMoney } from '../../../../shared/utils/format';import {
  CurrencyRateDto,
  PagedResult,
  RefreshRatesDto,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

@Component({
  selector: 'app-rates-list',
  imports: [DatePipe, FormsModule],
  templateUrl: './rates.html',
  styleUrl: './rates.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RatesList {
  private readonly finance = inject(FinanceService);

  readonly rates = signal<CurrencyRateDto[]>([]);
  readonly totalCount = signal(0);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly currencyFilter = signal('');
  readonly fromDate = signal('');
  readonly toDate = signal('');

  readonly refreshCurrency = signal('');
  readonly refreshDate = signal('');

  readonly isRefreshing = signal(false);
  readonly refreshError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadRates();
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
      },
      error: () => {
        this.isRefreshing.set(false);
        this.refreshError.set('Не вдалося оновити курси з НБУ');
      },
    });
  }
}
