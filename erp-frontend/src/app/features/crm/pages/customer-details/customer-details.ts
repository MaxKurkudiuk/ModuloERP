import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import {
  formatDateTime,
  formatMoney,
  formatPhone,
  formatQuantity,
} from '../../../../shared/utils/format';
import { CustomerOrderRow, OrderStatus } from '../../../sales/models/sales.models';
import { SalesService } from '../../../sales/services/sales';
import { CustomerFormModal } from '../../components/customer-form-modal/customer-form-modal';
import {
  CustomerDetails as CustomerDetailsModel,
  CustomerInteraction,
  CustomerStatus,
  DiscountRule,
  InteractionType,
  LoyaltyLedger,
  LoyaltyTier,
  LoyaltyTierInfo,
  LoyaltyTransaction,
  LoyaltyTransactionType,
  RfmSegment,
} from '../../models/crm.models';
import { CrmService } from '../../services/crm';
import {
  INTERACTION_TYPES,
  customerStatusBadgeClass,
  customerStatusLabel,
  discountRulePeriodLabel,
  discountRuleValueLabel,
  interactionTypeIcon,
  interactionTypeLabel,
  loyaltyTierBadgeClass,
  loyaltyTierLabel,
  loyaltyTransactionBadgeClass,
  loyaltyTransactionSignedPoints,
  loyaltyTransactionTypeLabel,
  rfmSegmentBadgeClass,
  rfmSegmentLabel,
} from '../../utils/crm-labels';

// Order labels live here until Stage 21.9 moves them into a shared Sales helper
// (order-list.ts keeps its own private copy for now).
const ORDER_STATUS_LABELS: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'Очікує',
  [OrderStatus.Paid]: 'Оплачено',
  [OrderStatus.Shipped]: 'Відвантажено',
  [OrderStatus.Cancelled]: 'Скасовано',
};

const ORDER_STATUS_BADGES: Record<OrderStatus, string> = {
  [OrderStatus.Pending]: 'erp-badge--warning',
  [OrderStatus.Paid]: 'erp-badge--success',
  [OrderStatus.Shipped]: 'erp-badge--info',
  [OrderStatus.Cancelled]: 'erp-badge--danger',
};

// A manual correction must be a non-zero whole number of points (the API
// rejects 0); the sign chooses credit or debit.
function nonZeroInteger(control: AbstractControl): ValidationErrors | null {
  const value = Number(control.value);
  return Number.isInteger(value) && value !== 0 ? null : { nonZeroInteger: true };
}

// Customer card (Stage 21.7): metrics header, contact/notes, interactions
// timeline, Sales order history and the loyalty ledger. CRM only reads Sales.
@Component({
  selector: 'app-customer-details',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, UiModal, CustomerFormModal],
  templateUrl: './customer-details.html',
  styleUrl: './customer-details.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerDetails implements OnInit {
  private readonly crm = inject(CrmService);
  private readonly sales = inject(SalesService);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);

  private readonly customerId = Number(this.route.snapshot.paramMap.get('id'));

  readonly customer = signal<CustomerDetailsModel | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly tiers = signal<LoyaltyTierInfo[]>([]);

  readonly interactions = signal<CustomerInteraction[]>([]);
  readonly interactionsLoading = signal(true);
  readonly interactionsError = signal<string | null>(null);

  readonly ledger = signal<LoyaltyLedger | null>(null);
  readonly ledgerLoading = signal(true);
  readonly ledgerError = signal<string | null>(null);

  readonly orders = signal<CustomerOrderRow[]>([]);
  readonly ordersLoading = signal(true);
  readonly ordersError = signal<string | null>(null);

  // Only Admin/Manager can read the rule catalogue, so the request is skipped
  // for other roles instead of failing with a 403.
  readonly discountRules = signal<DiscountRule[]>([]);
  readonly discountsLoading = signal(false);
  readonly discountsError = signal<string | null>(null);

  readonly interactionTypes = INTERACTION_TYPES;
  readonly statuses: readonly CustomerStatus[] = [
    CustomerStatus.Active,
    CustomerStatus.Inactive,
    CustomerStatus.Blocked,
  ];

  readonly canManage = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role === 'Admin' || role === 'Manager';
  });
  readonly isAdmin = computed(() => this.auth.currentUser()?.role === 'Admin');

  readonly baseDiscountPercent = computed(() => {
    const tier = this.customer()?.loyalty?.tier;
    if (tier === undefined) {
      return 0;
    }
    return this.tiers().find((info) => info.tier === tier)?.discountPercent ?? 0;
  });

  // Preview of the rules that can apply to this customer right now. The
  // subtotal threshold is not checked here (it depends on the basket), so the
  // card lists it as a column instead of filtering. Final selection happens in
  // DiscountService.ResolveAsync when an order is quoted.
  readonly applicableRules = computed(() => {
    const customer = this.customer();
    if (customer === null) {
      return [];
    }
    const tier = customer.loyalty?.tier ?? LoyaltyTier.Bronze;
    const segment = customer.rfmSegment;
    const now = Date.now();
    return this.discountRules().filter((rule) => {
      if (!rule.isActive) {
        return false;
      }
      const from = rule.validFrom ? Date.parse(rule.validFrom) : null;
      const to = rule.validTo ? Date.parse(rule.validTo) : null;
      if (from !== null && !Number.isNaN(from) && now < from) {
        return false;
      }
      if (to !== null && !Number.isNaN(to) && now > to) {
        return false;
      }
      if (rule.appliesToTier !== null && rule.appliesToTier !== tier) {
        return false;
      }
      if (rule.appliesToSegment !== null && rule.appliesToSegment !== segment) {
        return false;
      }
      return true;
    });
  });

  // --- Edit ----------------------------------------------------------------

  readonly showForm = signal(false);

  // --- Status --------------------------------------------------------------

  readonly showStatusModal = signal(false);
  readonly pendingStatus = signal<CustomerStatus | null>(null);
  readonly isSavingStatus = signal(false);

  // Blocking is destructive enough to use the danger button.
  readonly statusConfirmVariant = computed<'primary' | 'danger'>(() =>
    this.pendingStatus() === CustomerStatus.Blocked ? 'danger' : 'primary',
  );

  // --- Points adjustment (Admin) -------------------------------------------

  readonly showAdjustModal = signal(false);
  readonly isAdjusting = signal(false);
  readonly adjustError = signal<string | null>(null);
  readonly adjustForm = new FormGroup({
    points: new FormControl<number | null>(null, {
      validators: [Validators.required, nonZeroInteger],
    }),
    reason: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(500)],
    }),
  });

  readonly isRecalculating = signal(false);

  // --- Interaction ---------------------------------------------------------

  readonly showInteractionModal = signal(false);
  readonly isSavingInteraction = signal(false);
  readonly interactionError = signal<string | null>(null);
  readonly interactionForm = new FormGroup({
    type: new FormControl<InteractionType>(InteractionType.Call, { nonNullable: true }),
    subject: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    notes: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(2000)],
    }),
    // Local datetime-local value; empty means "now" on the server.
    occurredAt: new FormControl('', { nonNullable: true }),
  });

  ngOnInit(): void {
    if (!Number.isInteger(this.customerId) || this.customerId <= 0) {
      this.loadError.set('Клієнта не знайдено.');
      this.isLoading.set(false);
      this.interactionsLoading.set(false);
      this.ledgerLoading.set(false);
      this.ordersLoading.set(false);
      return;
    }

    this.loadCustomer();
    this.loadTiers();
    this.loadInteractions();
    this.loadLedger();
    this.loadOrders();
    if (this.canManage()) {
      this.loadDiscountRules();
    }
  }

  // --- Loading -------------------------------------------------------------

  loadCustomer(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.crm.getCustomer(this.customerId).subscribe({
      next: (customer) => {
        this.customer.set(customer);
        this.isLoading.set(false);
      },
      error: (err: unknown) => {
        this.loadError.set(
          isHttpError(err, 404)
            ? 'Клієнта не знайдено.'
            : 'Не вдалося завантажити клієнта.',
        );
        this.isLoading.set(false);
      },
    });
  }

  loadTiers(): void {
    this.crm.getLoyaltyTiers().subscribe({
      next: (tiers) => this.tiers.set(tiers),
      error: () => this.tiers.set([]),
    });
  }

  loadInteractions(): void {
    this.interactionsLoading.set(true);
    this.interactionsError.set(null);
    this.crm.getInteractions(this.customerId).subscribe({
      next: (items) => {
        this.interactions.set(items);
        this.interactionsLoading.set(false);
      },
      error: () => {
        this.interactionsError.set('Не вдалося завантажити історію взаємодій.');
        this.interactionsLoading.set(false);
      },
    });
  }

  loadLedger(): void {
    this.ledgerLoading.set(true);
    this.ledgerError.set(null);
    this.crm.getLoyalty(this.customerId).subscribe({
      next: (ledger) => {
        this.ledger.set(ledger);
        this.ledgerLoading.set(false);
      },
      error: () => {
        this.ledgerError.set('Не вдалося завантажити історію балів.');
        this.ledgerLoading.set(false);
      },
    });
  }

  loadOrders(): void {
    this.ordersLoading.set(true);
    this.ordersError.set(null);
    this.sales.getCustomerOrders(this.customerId).subscribe({
      next: (orders) => {
        this.orders.set(orders);
        this.ordersLoading.set(false);
      },
      error: () => {
        this.ordersError.set('Не вдалося завантажити замовлення клієнта.');
        this.ordersLoading.set(false);
      },
    });
  }

  loadDiscountRules(): void {
    this.discountsLoading.set(true);
    this.discountsError.set(null);
    this.crm.getDiscountRules().subscribe({
      next: (rules) => {
        this.discountRules.set(rules);
        this.discountsLoading.set(false);
      },
      error: () => {
        this.discountsError.set('Не вдалося завантажити правила знижок.');
        this.discountsLoading.set(false);
      },
    });
  }

  // --- Edit ----------------------------------------------------------------

  openEdit(): void {
    this.showForm.set(true);
  }

  onSaved(customer: CustomerDetailsModel): void {
    this.showForm.set(false);
    this.customer.set(customer);
  }

  // --- Status --------------------------------------------------------------

  askStatus(status: CustomerStatus): void {
    if (this.customer()?.status === status) {
      return;
    }
    this.pendingStatus.set(status);
    this.showStatusModal.set(true);
  }

  statusConfirmMessage(): string {
    switch (this.pendingStatus()) {
      case CustomerStatus.Inactive:
        return 'Клієнта буде деактивовано. Історія замовлень, взаємодій і бали збережуться.';
      case CustomerStatus.Blocked:
        return 'Клієнта буде заблоковано: нові замовлення для нього стануть неможливими. Історія та бали збережуться.';
      case CustomerStatus.Active:
        return 'Клієнта буде знову активовано.';
      default:
        return '';
    }
  }

  confirmStatus(): void {
    const target = this.pendingStatus();
    const customer = this.customer();
    if (target === null || customer === null || this.isSavingStatus()) {
      return;
    }

    this.isSavingStatus.set(true);
    this.crm.updateStatus(customer.id, { status: target }).subscribe({
      next: (updated) => {
        this.isSavingStatus.set(false);
        this.showStatusModal.set(false);
        this.customer.set(updated);
        this.toasts.show('Статус клієнта оновлено.');
      },
      error: (err: unknown) => {
        this.isSavingStatus.set(false);
        this.showStatusModal.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося змінити статус клієнта.'));
      },
    });
  }

  // --- Points adjustment (Admin) -------------------------------------------

  openAdjust(): void {
    this.adjustForm.reset({ points: null, reason: '' });
    this.adjustError.set(null);
    this.showAdjustModal.set(true);
  }

  saveAdjust(): void {
    if (this.isAdjusting()) {
      return;
    }
    if (this.adjustForm.invalid) {
      this.adjustForm.markAllAsTouched();
      return;
    }

    const value = this.adjustForm.getRawValue();
    const customer = this.customer();
    if (customer === null) {
      return;
    }

    this.isAdjusting.set(true);
    this.adjustError.set(null);
    this.crm
      .adjustPoints(customer.id, {
        points: Number(value.points),
        reason: value.reason.trim(),
      })
      .subscribe({
        next: () => {
          this.isAdjusting.set(false);
          this.showAdjustModal.set(false);
          this.toasts.show('Бали скориговано.');
          // Balance, totals and tier can all move with one adjustment.
          this.loadCustomer();
          this.loadLedger();
        },
        error: (err: unknown) => {
          this.isAdjusting.set(false);
          this.adjustError.set(readErrorMessage(err, 'Не вдалося скоригувати бали.'));
        },
      });
  }

  recalculate(): void {
    if (this.isRecalculating()) {
      return;
    }
    this.isRecalculating.set(true);
    this.crm.recalculateCustomerMetrics(this.customerId).subscribe({
      next: () => {
        this.isRecalculating.set(false);
        this.toasts.show('Метрики клієнта перераховано.');
        this.loadCustomer();
      },
      error: (err: unknown) => {
        this.isRecalculating.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося перерахувати метрики.'));
      },
    });
  }

  // --- Interactions --------------------------------------------------------

  openInteraction(): void {
    this.interactionForm.reset({
      type: InteractionType.Call,
      subject: '',
      notes: '',
      occurredAt: '',
    });
    this.interactionError.set(null);
    this.showInteractionModal.set(true);
  }

  saveInteraction(): void {
    if (this.isSavingInteraction()) {
      return;
    }
    if (this.interactionForm.invalid) {
      this.interactionForm.markAllAsTouched();
      return;
    }

    const value = this.interactionForm.getRawValue();
    const occurredAt = value.occurredAt === '' ? null : new Date(value.occurredAt);
    if (occurredAt !== null && occurredAt.getTime() > Date.now() + 5 * 60 * 1000) {
      this.interactionError.set('Дата взаємодії не може бути в майбутньому.');
      return;
    }

    this.isSavingInteraction.set(true);
    this.interactionError.set(null);
    this.crm
      .addInteraction(this.customerId, {
        type: value.type,
        subject: value.subject.trim(),
        notes: value.notes.trim() || null,
        occurredAt: occurredAt === null ? null : occurredAt.toISOString(),
      })
      .subscribe({
        next: (created) => {
          this.isSavingInteraction.set(false);
          this.showInteractionModal.set(false);
          // The API returns newest first; keep that order without a reload.
          this.interactions.update((items) => [created, ...items]);
          this.toasts.show('Взаємодію додано.');
        },
        error: (err: unknown) => {
          this.isSavingInteraction.set(false);
          this.interactionError.set(readErrorMessage(err, 'Не вдалося додати взаємодію.'));
        },
      });
  }

  // --- Presentation helpers ------------------------------------------------

  // Legacy customers may have no loyalty account yet; the card shows Bronze.
  customerTier(customer: CustomerDetailsModel): LoyaltyTier {
    return customer.loyalty?.tier ?? LoyaltyTier.Bronze;
  }

  statusLabel(status: CustomerStatus): string {
    return customerStatusLabel(status);
  }

  statusBadge(status: CustomerStatus): string {
    return customerStatusBadgeClass(status);
  }

  tierLabel(tier: LoyaltyTier): string {
    return loyaltyTierLabel(tier);
  }

  tierBadge(tier: LoyaltyTier): string {
    return loyaltyTierBadgeClass(tier);
  }

  segmentLabel(segment: RfmSegment): string {
    return rfmSegmentLabel(segment);
  }

  segmentBadge(segment: RfmSegment): string {
    return rfmSegmentBadgeClass(segment);
  }

  typeLabel(type: InteractionType): string {
    return interactionTypeLabel(type);
  }

  typeIcon(type: InteractionType): string {
    return interactionTypeIcon(type);
  }

  ledgerTypeLabel(type: LoyaltyTransactionType): string {
    return loyaltyTransactionTypeLabel(type);
  }

  ledgerBadge(type: LoyaltyTransactionType): string {
    return loyaltyTransactionBadgeClass(type);
  }

  // Ledger rows store positive points; only the type (and Adjust's own sign)
  // tells credit from debit.
  ledgerPoints(transaction: LoyaltyTransaction): string {
    const signed = loyaltyTransactionSignedPoints(transaction.type, transaction.points);
    return `${signed > 0 ? '+' : ''}${formatQuantity(signed)}`;
  }

  orderStatusLabel(status: OrderStatus): string {
    return ORDER_STATUS_LABELS[status] ?? String(status);
  }

  orderStatusBadge(status: OrderStatus): string {
    return ORDER_STATUS_BADGES[status] ?? 'erp-badge--neutral';
  }

  phone(value: string | null): string {
    return value ? formatPhone(value) : '—';
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  quantity(value: number): string {
    return formatQuantity(value);
  }

  dateTime(value: string | null): string {
    return formatDateTime(value);
  }

  discountValue(rule: DiscountRule): string {
    return discountRuleValueLabel(rule);
  }

  discountPeriod(rule: DiscountRule): string {
    return discountRulePeriodLabel(rule);
  }

  discountMinOrder(rule: DiscountRule): string {
    return rule.minOrderAmount === null ? 'Без обмежень' : formatMoney(rule.minOrderAmount);
  }
}
