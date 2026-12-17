import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import {
  DatePipe,
  DecimalPipe,
} from '@angular/common';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import { formatMoney } from '../../../../shared/utils/format';
import { ToastService } from '../../../../core/services/toast.service';
import {
  CreateFinancialTransactionDto,
  FinanceSummaryDto,
  FinancialTransactionDto,
  PagedResult,
  TransactionCategory,
  TRANSACTION_CATEGORY_LABELS,
  TRANSACTION_TYPE_BADGE_CLASSES,
  TRANSACTION_TYPE_LABELS,
  TransactionQuery,
  TransactionType,
} from '../../models/finance.models';
import { FinanceService } from '../../services/finance';

const CURRENCY_LABELS: Record<string, string> = {
  UAH: 'UAH',
  USD: 'USD',
  EUR: 'EUR',
  PLN: 'PLN',
};

@Component({
  selector: 'app-transactions-list',
  imports: [DatePipe, DecimalPipe, ReactiveFormsModule, UiButton, UiModal, UiToasts],
  templateUrl: './transactions.html',
  styleUrl: './transactions.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransactionsList {
  private readonly finance = inject(FinanceService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  readonly transactions = signal<FinancialTransactionDto[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = signal(20);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly typeFilter = signal('');
  readonly categoryFilter = signal('');
  readonly fromDate = signal('');
  readonly toDate = signal('');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () =>
      this.typeFilter() !== '' ||
      this.categoryFilter() !== '' ||
      this.fromDate() !== '' ||
      this.toDate() !== '',
  );

  readonly TransactionType = TransactionType;
  readonly TransactionCategory = TransactionCategory;
  readonly CURRENCY_LABELS = CURRENCY_LABELS;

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

  readonly form = new FormGroup({
    type: new FormControl<string>('', { nonNullable: true }),
    category: new FormControl<string>('', { nonNullable: true }),
    amount: new FormControl<number>(0, { nonNullable: true, validators: [Validators.required, Validators.min(0.01)] }),
    currency: new FormControl<string>('UAH', { nonNullable: true }),
    exchangeRate: new FormControl<number>(1, { nonNullable: true }),
    occurredAt: new FormControl<string>('', { nonNullable: true }),
    description: new FormControl<string>('', { nonNullable: true }),
    invoiceId: new FormControl<number | null>(null, { nonNullable: true }),
    sourceKey: new FormControl<string>('', { nonNullable: true }),
  });

  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);
  readonly showModal = signal(false);

  ngOnInit(): void {
    this.loadTransactions();

    // Recalculate amountBase when currency or rate changes
    this.form.controls.currency.valueChanges.subscribe(() => {
      this.fetchRate();
    });
    this.form.controls.exchangeRate.valueChanges.subscribe(() => {
      this.updateAmountBase();
    });
    this.form.controls.amount.valueChanges.subscribe(() => {
      this.updateAmountBase();
    });
  }

  loadTransactions(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    const query: TransactionQuery = {
      page: this.page(),
      pageSize: this.pageSize(),
      type: this.typeFilter() || undefined,
      category: this.categoryFilter() || undefined,
      fromDate: this.fromDate() || undefined,
      toDate: this.toDate() || undefined,
    };
    this.finance.getTransactions(query).subscribe({
      next: (result) => {
        this.transactions.set(result.items);
        this.totalCount.set(result.totalCount);
        this.page.set(result.page);
        this.pageSize.set(result.pageSize);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити операції');
        this.isLoading.set(false);
      },
    });
  }

  onFilterChange(): void {
    this.page.set(1);
    this.loadTransactions();
  }

  // Every toolbar control applies its change at once: selects fire change on
  // pick, date pickers fire change once a day is chosen.
  onTypeChange(event: Event): void {
    this.typeFilter.set((event.target as HTMLSelectElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onCategoryChange(event: Event): void {
    this.categoryFilter.set((event.target as HTMLSelectElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onFromDateChange(event: Event): void {
    this.fromDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  onToDateChange(event: Event): void {
    this.toDate.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.onFilterChange();
  }

  resetFilters(): void {
    this.typeFilter.set('');
    this.categoryFilter.set('');
    this.fromDate.set('');
    this.toDate.set('');
    this.onFilterChange();
  }

  onPage(page: number): void {
    this.page.set(page);
    this.loadTransactions();
  }

  money(value: number): string {
    return formatMoney(value);
  }

  createTransaction(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    // Validate type/category combination matches backend rules
    const type = Number(this.form.controls.type.value) as TransactionType;
    const category = Number(this.form.controls.category.value) as TransactionCategory;

    const incomeCategories = [TransactionCategory.Sales, TransactionCategory.Other];
    const expenseCategories = [
      TransactionCategory.Rent,
      TransactionCategory.Salary,
      TransactionCategory.Purchase,
      TransactionCategory.Refund,
      TransactionCategory.Other,
    ];
    const validCategories = type === TransactionType.Income ? incomeCategories : expenseCategories;

    if (!validCategories.includes(category)) {
      this.saveError.set(
        `Для типу "${this.typeLabel(type)}" категорія "${this.categoryLabel(category)}" недійсна.`,
      );
      return;
    }

    const dto: CreateFinancialTransactionDto = {
      type: Number(this.form.controls.type.value) as TransactionType,
      category: Number(this.form.controls.category.value) as TransactionCategory,
      amount: this.form.controls.amount.value,
      currency: this.form.controls.currency.value || 'UAH',
      exchangeRate: this.form.controls.exchangeRate.value || 1,
      occurredAt: this.form.controls.occurredAt.value || undefined,
      description: this.form.controls.description.value || undefined,
      invoiceId: this.form.controls.invoiceId.value || undefined,
      sourceKey: this.form.controls.sourceKey.value || undefined,
    };
    this.isSaving.set(true);
    this.saveError.set(null);
    this.finance.createTransaction(dto).subscribe({
      next: (created) => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.transactions.update((items) => [created, ...items]);
        this.totalCount.update((c) => c + 1);
        this.form.reset({ type: '', category: '', amount: 0, currency: 'UAH', exchangeRate: 1, occurredAt: '', description: '', invoiceId: null, sourceKey: '' });
        this.toasts.show(`Операцію створено: ${formatMoney(created.amount)} ${created.currency}`);
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err, 'Не вдалося створити операцію'));
      },
    });
  }

  typeOptions(): { value: TransactionType; label: string }[] {
    return [
      { value: TransactionType.Income, label: TRANSACTION_TYPE_LABELS[TransactionType.Income] },
      { value: TransactionType.Expense, label: TRANSACTION_TYPE_LABELS[TransactionType.Expense] },
    ];
  }

  categoryOptions(): { value: TransactionCategory; label: string }[] {
    return [
      { value: TransactionCategory.Sales, label: 'Продажі' },
      { value: TransactionCategory.Rent, label: 'Оренда' },
      { value: TransactionCategory.Salary, label: 'Зарплата' },
      { value: TransactionCategory.Purchase, label: 'Закупівля' },
      { value: TransactionCategory.Refund, label: 'Повернення' },
      { value: TransactionCategory.Other, label: 'Інше' },
    ];
  }

  openCreateModal(): void {
    const now = new Date();
    const localNow = new Date(now.getTime() - now.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    this.form.reset({ type: '', category: '', amount: 0, currency: 'UAH', exchangeRate: 1, occurredAt: localNow, description: '', invoiceId: null, sourceKey: '' });
    this.saveError.set(null);
    this.showModal.set(true);
  }

  closeModal(): void {
    this.showModal.set(false);
    this.saveError.set(null);
    this.form.reset({ type: '', category: '', amount: 0, currency: 'UAH', exchangeRate: 1, occurredAt: '', description: '', invoiceId: null, sourceKey: '' });
  }

  fetchRate(): void {
    const currency = this.form.controls.currency.value;
    if (currency === 'UAH') {
      this.form.controls.exchangeRate.setValue(1);
      this.updateAmountBase();
      return;
    }
    const occurredAt = this.form.controls.occurredAt.value || new Date().toISOString().split('T')[0];
    this.finance.getRate(currency, occurredAt).subscribe({
      next: (rate) => {
        this.form.controls.exchangeRate.setValue(rate);
        this.updateAmountBase();
      },
      error: () => {
        this.saveError.set(`Не вдалося отримати курс для ${currency}`);
      },
    });
  }

  updateAmountBase(): void {
    // amountBasePreview getter computes amount * rate dynamically,
    // no need to setValue (which would trigger valueChanges loop)
  }

  get amountBasePreview(): number {
    const amount = this.form.controls.amount.value;
    const rate = this.form.controls.exchangeRate.value;
    return amount * rate;
  }
}

function readErrorMessage(err: unknown, fallback: string): string {
  const error = (err as { error?: unknown } | null)?.error;
  if (typeof error === 'string' && error) return error;
  if (typeof error === 'object' && error !== null) {
    const problem = error as { title?: unknown; detail?: unknown; errors?: unknown };
    if (problem.errors && typeof problem.errors === 'object') {
      const first = Object.values(problem.errors as Record<string, unknown>).flat()[0];
      if (typeof first === 'string' && first) return first;
    }
    if (typeof problem.detail === 'string' && problem.detail) return problem.detail;
    if (typeof problem.title === 'string' && problem.title) return problem.title;
  }
  return fallback;
}
