import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatMoney } from '../../../../shared/utils/format';
import { FinanceSummaryDto } from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

@Component({
  selector: 'app-finance-summary',
  imports: [DatePipe, FormsModule],
  templateUrl: './summary.html',
  styleUrl: './summary.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceSummary {
  private readonly finance = inject(FinanceService);

  readonly summary = signal<FinanceSummaryDto | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly fromDate = signal('');
  readonly toDate = signal('');

  ngOnInit(): void {
    this.loadSummary();
  }

  loadSummary(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.finance.getSummary(this.fromDate() || undefined, this.toDate() || undefined).subscribe({
      next: (summary) => {
        this.summary.set(summary);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити звіт');
        this.isLoading.set(false);
      },
    });
  }

  onFilterChange(): void {
    this.loadSummary();
  }

  money(value: number): string {
    return formatMoney(value);
  }

  netProfitClass(): string {
    const s = this.summary();
    if (!s) return 'text-slate-900 dark:text-slate-100';
    return s.netProfit >= 0 ? 'text-green-600 dark:text-green-400' : 'text-red-600 dark:text-red-400';
  }
}
