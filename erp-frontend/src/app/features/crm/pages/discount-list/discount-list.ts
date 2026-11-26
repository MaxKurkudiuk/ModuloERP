import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatMoney } from '../../../../shared/utils/format';
import {
  DiscountRule,
  DiscountType,
  LoyaltyTier,
  RFM_SEGMENTS,
  RfmSegment,
  SaveDiscountRuleRequest,
} from '../../models/crm.models';
import { CrmService } from '../../services/crm';
import {
  DISCOUNT_TYPES,
  LOYALTY_TIERS,
  discountRulePeriodLabel,
  discountRuleState,
  discountRuleStateBadgeClass,
  discountRuleStateLabel,
  discountRuleValueLabel,
  discountTypeLabel,
  loyaltyTierBadgeClass,
  loyaltyTierLabel,
  rfmSegmentBadgeClass,
  rfmSegmentLabel,
} from '../../utils/crm-labels';

// Group validators: a percent rule cannot exceed 100%, and the window cannot be
// reversed. Kept on the group so the messages render immediately (the Save
// button is disabled while the form is invalid, so touched-only text would be
// unreachable).
function percentWithinLimit(group: AbstractControl): ValidationErrors | null {
  const type = group.get('type')?.value;
  const value = Number(group.get('value')?.value);
  return type === DiscountType.Percent && Number.isFinite(value) && value > 100
    ? { percentOver100: true }
    : null;
}

function validToNotBeforeFrom(group: AbstractControl): ValidationErrors | null {
  const from = (group.get('validFrom')?.value ?? '') as string;
  const to = (group.get('validTo')?.value ?? '') as string;
  // yyyy-MM-dd strings compare lexicographically.
  return from !== '' && to !== '' && to < from ? { validToBeforeFrom: true } : null;
}

// Discount rules (Stage 21.8, Admin). The endpoint is unpaged and already sorted
// by priority, so the page renders the whole list and filters nothing locally.
@Component({
  selector: 'app-discount-list',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './discount-list.html',
  styleUrl: './discount-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiscountList implements OnInit {
  private readonly crm = inject(CrmService);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);

  readonly types = DISCOUNT_TYPES;
  readonly tiers = LOYALTY_TIERS;
  readonly segments = RFM_SEGMENTS;

  readonly rows = signal<DiscountRule[]>([]);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  // Only Admin can change rules; a Manager reaching the route directly sees the
  // same table read-only (the API enforces the write policy).
  readonly isAdmin = computed(() => this.auth.currentUser()?.role === 'Admin');

  readonly showModal = signal(false);
  readonly editingId = signal<number | null>(null);
  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);

  readonly deactivateTarget = signal<DiscountRule | null>(null);
  readonly showDeactivateModal = signal(false);
  readonly isDeactivating = signal(false);
  readonly reactivatingId = signal<number | null>(null);

  // Mirrors SaveDiscountRuleValidator (name ≤200, value >0, percent ≤100,
  // minOrderAmount ≥0, priority ≥0, validTo ≥ validFrom).
  readonly form = new FormGroup(
    {
      name: new FormControl('', {
        nonNullable: true,
        validators: [Validators.required, Validators.maxLength(200)],
      }),
      type: new FormControl<DiscountType>(DiscountType.Percent, { nonNullable: true }),
      value: new FormControl<number | null>(null, {
        validators: [Validators.required, Validators.min(0.01)],
      }),
      appliesToTier: new FormControl<LoyaltyTier | null>(null),
      appliesToSegment: new FormControl<RfmSegment | null>(null),
      minOrderAmount: new FormControl<number | null>(null, {
        validators: [Validators.min(0)],
      }),
      validFrom: new FormControl('', { nonNullable: true }),
      validTo: new FormControl('', { nonNullable: true }),
      priority: new FormControl<number | null>(0, {
        validators: [Validators.required, Validators.min(0)],
      }),
      isActive: new FormControl(true, { nonNullable: true }),
    },
    { validators: [percentWithinLimit, validToNotBeforeFrom] },
  );

  ngOnInit(): void {
    this.load();
  }

  // Template helpers for the conditional labels/errors.
  get isPercent(): boolean {
    return this.form.controls.type.value === DiscountType.Percent;
  }

  get hasPercentError(): boolean {
    return this.form.hasError('percentOver100');
  }

  get hasDateError(): boolean {
    return this.form.hasError('validToBeforeFrom');
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.crm.getDiscountRules().subscribe({
      next: (rules) => {
        this.rows.set(rules);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити правила знижок.');
        this.isLoading.set(false);
      },
    });
  }

  openCreate(): void {
    this.form.reset({
      name: '',
      type: DiscountType.Percent,
      value: null,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: '',
      validTo: '',
      priority: 0,
      isActive: true,
    });
    this.editingId.set(null);
    this.saveError.set(null);
    this.showModal.set(true);
  }

  // The list row already carries every editable field, so edit needs no fetch.
  openEdit(rule: DiscountRule): void {
    this.form.reset({
      name: rule.name,
      type: rule.type,
      value: rule.value,
      appliesToTier: rule.appliesToTier,
      appliesToSegment: rule.appliesToSegment,
      minOrderAmount: rule.minOrderAmount,
      validFrom: this.toDateInput(rule.validFrom),
      validTo: this.toDateInput(rule.validTo),
      priority: rule.priority,
      isActive: rule.isActive,
    });
    this.editingId.set(rule.id);
    this.saveError.set(null);
    this.showModal.set(true);
  }

  save(): void {
    if (this.isSaving()) {
      return;
    }
    // Trim before validating so pasted padding cannot fail the length check.
    const name = this.form.controls.name;
    if (name.value !== name.value.trim()) {
      name.setValue(name.value.trim());
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request: SaveDiscountRuleRequest = {
      name: value.name.trim(),
      type: value.type,
      value: Number(value.value),
      appliesToTier: value.appliesToTier,
      appliesToSegment: value.appliesToSegment,
      minOrderAmount: value.minOrderAmount === null ? null : Number(value.minOrderAmount),
      validFrom: this.startOfDayIso(value.validFrom),
      validTo: this.endOfDayIso(value.validTo),
      priority: Number(value.priority ?? 0),
      isActive: value.isActive,
    };

    const id = this.editingId();
    this.isSaving.set(true);
    this.saveError.set(null);
    const request$ =
      id === null
        ? this.crm.createDiscountRule(request)
        : this.crm.updateDiscountRule(id, request);

    request$.subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.toasts.show(
          id === null ? 'Правило знижки створено.' : 'Правило знижки оновлено.',
        );
        this.load();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err, 'Не вдалося зберегти правило знижки.'));
      },
    });
  }

  askDeactivate(rule: DiscountRule): void {
    this.deactivateTarget.set(rule);
    this.showDeactivateModal.set(true);
  }

  confirmDeactivate(): void {
    const target = this.deactivateTarget();
    if (target === null || this.isDeactivating()) {
      return;
    }
    this.isDeactivating.set(true);
    this.crm.deactivateDiscountRule(target.id).subscribe({
      next: () => {
        this.isDeactivating.set(false);
        this.showDeactivateModal.set(false);
        this.toasts.show('Правило знижки вимкнено.');
        this.load();
      },
      error: (err: unknown) => {
        this.isDeactivating.set(false);
        this.showDeactivateModal.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося вимкнути правило.'));
      },
    });
  }

  // Reactivation is a full PUT with the row's own values, so nothing is edited.
  reactivate(rule: DiscountRule): void {
    if (this.reactivatingId() !== null) {
      return;
    }
    this.reactivatingId.set(rule.id);
    this.crm.updateDiscountRule(rule.id, this.toRequest(rule, true)).subscribe({
      next: () => {
        this.reactivatingId.set(null);
        this.toasts.show('Правило знижки знову активне.');
        this.load();
      },
      error: (err: unknown) => {
        this.reactivatingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося активувати правило.'));
      },
    });
  }

  // --- Presentation --------------------------------------------------------

  typeLabel(type: DiscountType): string {
    return discountTypeLabel(type);
  }

  valueLabel(rule: DiscountRule): string {
    return discountRuleValueLabel(rule);
  }

  periodLabel(rule: DiscountRule): string {
    return discountRulePeriodLabel(rule);
  }

  stateLabel(rule: DiscountRule): string {
    return discountRuleStateLabel(discountRuleState(rule));
  }

  stateBadge(rule: DiscountRule): string {
    return discountRuleStateBadgeClass(discountRuleState(rule));
  }

  tierLabel(tier: LoyaltyTier | null): string {
    return tier === null ? 'Усі рівні' : loyaltyTierLabel(tier);
  }

  tierBadge(tier: LoyaltyTier | null): string {
    return tier === null ? 'erp-badge--neutral' : loyaltyTierBadgeClass(tier);
  }

  segmentLabel(segment: RfmSegment | null): string {
    return segment === null ? 'Усі сегменти' : rfmSegmentLabel(segment);
  }

  segmentBadge(segment: RfmSegment | null): string {
    return segment === null ? 'erp-badge--neutral' : rfmSegmentBadgeClass(segment);
  }

  minOrderLabel(value: number | null): string {
    return value === null ? '—' : formatMoney(value);
  }

  // --- Date <-> API helpers ------------------------------------------------

  // <input type="date"> works in local calendar days; the API stores timestamptz.
  // Read the stored timestamp back as the local day so the input round-trips.
  private toDateInput(iso: string | null): string {
    if (!iso) {
      return '';
    }
    const date = new Date(iso);
    if (isNaN(date.getTime())) {
      return '';
    }
    const pad = (part: number) => String(part).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
  }

  // A window is inclusive on both ends: "from 25.11" starts at local midnight
  // and "to 25.11" lasts until the end of that local day, then is sent as UTC.
  private startOfDayIso(value: string): string | null {
    if (value === '') {
      return null;
    }
    const date = new Date(`${value}T00:00:00`);
    return isNaN(date.getTime()) ? null : date.toISOString();
  }

  private endOfDayIso(value: string): string | null {
    if (value === '') {
      return null;
    }
    const date = new Date(`${value}T23:59:59.999`);
    return isNaN(date.getTime()) ? null : date.toISOString();
  }

  private toRequest(rule: DiscountRule, isActive: boolean): SaveDiscountRuleRequest {
    return {
      name: rule.name,
      type: rule.type,
      value: rule.value,
      appliesToTier: rule.appliesToTier,
      appliesToSegment: rule.appliesToSegment,
      minOrderAmount: rule.minOrderAmount,
      validFrom: rule.validFrom,
      validTo: rule.validTo,
      priority: rule.priority,
      isActive,
    };
  }
}
