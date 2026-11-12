import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { formatMoney } from '../../../../shared/utils/format';
import {
  FinanceSummaryDto,
  FinancialTransactionDto,
  PagedResult,
  TransactionCategory,
  TRANSACTION_CATEGORY_LABELS,
  TRANSACTION_TYPE_BADGE_CLASSES,
  TRANSACTION_TYPE_LABELS,
  TransactionType,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

@Component({
  selector: 'app-finance-summary',
  imports: [DatePipe, FormsModule, RouterLink],
  templateUrl: './summary.html',
  styleUrl: './summary.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceSummary {
  private readonly finance = inject(FinanceService);

  readonly summary = signal<FinanceSummaryDto | null>(null);
  readonly recentOperations = signal<FinancialTransactionDto[]>([]);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly fromDate = signal('');
  readonly toDate = signal('');

  readonly TransactionType = TransactionType;
  readonly typeBadgeClass = (type: TransactionType) => TRANSACTION_TYPE_BADGE_CLASSES[type];
  readonly typeLabel = (type: TransactionType) => TRANSACTION_TYPE_LABELS[type];
  readonly categoryLabel = (category: TransactionCategory | string) => {
    if (typeof category === 'string') {
      const map: Record<string, string> = {
        Sales: 'Продажі',
        Rent: 'Оренда',
        Salary: 'Зарплата',
        Purchase: 'Закупівля',
        Refund: 'Повернення',
        Other: 'Інше',
      };
      return map[category] ?? category;
    }
    return TRANSACTION_CATEGORY_LABELS[category] ?? String(category);
  };

  readonly expensesClass = (): string => {
    const s = this.summary();
    if (!s) return 'text-slate-900';
    return s.expenses > 0 ? 'text-rose-600' : 'text-slate-900';
  };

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

    this.finance
      .getTransactions({
        page: 1,
        pageSize: 10,
        fromDate: this.fromDate() || undefined,
        toDate: this.toDate() || undefined,
      })
      .subscribe({
      next: (result: PagedResult<FinancialTransactionDto>) => {
        this.recentOperations.set(result.items);
      },
      error: () => {
        // Останні операції — допоміжний блок, не блокуємо головний звіт через помилку.
        this.recentOperations.set([]);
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
    if (!s) return 'text-slate-900';
    return s.netProfit >= 0 ? 'text-green-600' : 'text-red-600';
  }
}
