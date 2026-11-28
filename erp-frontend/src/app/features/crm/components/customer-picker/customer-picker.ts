import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  OnInit,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  Subject,
  catchError,
  debounceTime,
  finalize,
  map,
  of,
  switchMap,
} from 'rxjs';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import {
  formatMoney,
  formatPhone,
  formatQuantity,
  validateUkrainianPhone,
} from '../../../../shared/utils/format';
import {
  Customer,
  CustomerDetails,
  LoyaltyTier,
  LoyaltyTierInfo,
  CustomerStatus,
} from '../../models/crm.models';
import { CrmService } from '../../services/crm';
import {
  customerStatusBadgeClass,
  customerStatusLabel,
  loyaltyTierBadgeClass,
  loyaltyTierLabel,
} from '../../utils/crm-labels';

const EMAIL_PATTERN = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

// Customer search/select control shared with the Sales order form (Stage 21.9).
// Binds to a FormControl<number | null> that holds the customer id, so the host
// form owns validation/persistence while the picker owns lookup and display.
// Quick-create is offered to Admin/Manager; the API enforces the same rule and
// answers 409 for a duplicate phone/email.
@Component({
  selector: 'app-customer-picker',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './customer-picker.html',
  styleUrl: './customer-picker.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerPicker implements OnInit {
  private readonly crm = inject(CrmService);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);

  @Input() control = new FormControl<number | null>(null);
  @Input() label = 'Клієнт';
  // Prefix for the generated HTML ids (tests target e.g. "order-customer-search").
  @Input() id = 'customer-picker';
  @Output() customerSelected = new EventEmitter<CustomerDetails | null>();

  readonly canManage = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role === 'Admin' || role === 'Manager';
  });

  readonly search = signal('');
  readonly results = signal<Customer[]>([]);
  readonly isSearching = signal(false);
  readonly searchError = signal<string | null>(null);
  readonly showDropdown = signal(false);

  readonly selected = signal<CustomerDetails | null>(null);
  readonly isLoadingDetails = signal(false);
  readonly tiers = signal<LoyaltyTierInfo[]>([]);

  readonly showCreate = signal(false);
  readonly isSaving = signal(false);
  readonly createError = signal<string | null>(null);

  readonly createForm = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    phone: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, validateUkrainianPhone],
    }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.pattern(EMAIL_PATTERN), Validators.maxLength(200)],
    }),
  });

  private readonly searchInput$ = new Subject<string>();
  // Id whose card is currently loaded/loading; prevents a select from firing
  // the control.valueChanges lookup a second time.
  private loadedCustomerId: number | null = null;

  constructor() {
    this.searchInput$
      .pipe(
        debounceTime(250),
        switchMap((term) =>
          this.crm
            .getCustomers({ query: term.trim() || null, page: 1, pageSize: 10 })
            .pipe(
              map((paged) => paged.items),
              catchError(() => of(null)),
            ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((items) => {
        this.isSearching.set(false);
        if (items === null) {
          this.results.set([]);
          this.searchError.set('Не вдалося завантажити клієнтів.');
          return;
        }
        this.results.set(items);
      });
  }

  ngOnInit(): void {
    this.crm.getLoyaltyTiers().subscribe({
      next: (tiers) => this.tiers.set(tiers),
      error: () => this.tiers.set([]),
    });

    this.control.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => this.syncSelection(id));

    this.syncSelection(this.control.value ?? null);
  }

  onFocus(): void {
    if (this.showCreate()) {
      return;
    }
    this.showDropdown.set(true);
    this.isSearching.set(true);
    this.searchError.set(null);
    this.searchInput$.next(this.search());
  }

  onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement | null)?.value ?? '';
    this.search.set(value);
    this.showDropdown.set(true);
    this.isSearching.set(true);
    this.searchError.set(null);
    this.searchInput$.next(value);
  }

  // Clicking a result runs on mousedown (and preventDefault keeps focus), so a
  // plain blur means the user moved on — close the dropdown.
  onBlur(): void {
    this.showDropdown.set(false);
  }

  // mousedown fires before the input's blur, so the row is still in the DOM.
  select(customer: Customer, event?: Event): void {
    event?.preventDefault();
    this.search.set('');
    this.results.set([]);
    this.searchError.set(null);
    this.showDropdown.set(false);
    this.isSearching.set(false);
    this.loadedCustomerId = customer.id;
    this.control.setValue(customer.id);
    this.control.markAsTouched();
    this.loadDetails(customer.id);
  }

  clearSelection(): void {
    this.loadedCustomerId = null;
    this.selected.set(null);
    this.isLoadingDetails.set(false);
    this.control.setValue(null, { emitEvent: false });
    this.control.markAsTouched();
    this.customerSelected.emit(null);
    this.search.set('');
    this.results.set([]);
    this.showDropdown.set(false);
  }

  openCreate(): void {
    this.createError.set(null);
    this.createForm.reset({ name: '', phone: '', email: '' });
    this.showCreate.set(true);
  }

  saveCustomer(): void {
    if (this.isSaving()) {
      return;
    }
    if (this.createForm.invalid) {
      this.createForm.markAllAsTouched();
      return;
    }

    const value = this.createForm.getRawValue();
    this.isSaving.set(true);
    this.createError.set(null);

    this.crm
      .createCustomer({
        name: value.name.trim(),
        phone: value.phone.trim(),
        email: value.email.trim() || null,
        address: null,
        notes: null,
      })
      .pipe(finalize(() => this.isSaving.set(false)))
      .subscribe({
        next: (created) => {
          this.showCreate.set(false);
          this.toasts.show('Клієнта створено.');
          // Mark as loaded before the control update so valueChanges does not
          // trigger a second getCustomer call.
          this.loadedCustomerId = created.id;
          this.control.setValue(created.id);
          this.control.markAsTouched();
          this.selected.set(created);
          this.customerSelected.emit(created);
        },
        error: (err: unknown) => {
          this.createError.set(
            isHttpError(err, 409)
              ? 'Клієнт з таким телефоном або email уже існує.'
              : readErrorMessage(err, 'Не вдалося створити клієнта.'),
          );
        },
      });
  }

  // --- Presentation helpers ----------------------------------------------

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

  customerTier(customer: CustomerDetails): LoyaltyTier {
    return customer.loyalty?.tier ?? LoyaltyTier.Bronze;
  }

  customerTierLabel(customer: CustomerDetails): string {
    return loyaltyTierLabel(this.customerTier(customer));
  }

  customerTierBadge(customer: CustomerDetails): string {
    return loyaltyTierBadgeClass(this.customerTier(customer));
  }

  // Base tier discount from the backend catalog (a better discount rule can
  // still win at quote time; the picker only labels the tier benefit).
  baseDiscountPercent(customer: CustomerDetails): number {
    const tier = this.customerTier(customer);
    return this.tiers().find((t) => t.tier === tier)?.discountPercent ?? 0;
  }

  pointsBalance(customer: CustomerDetails): string {
    return formatQuantity(customer.loyalty?.pointsBalance ?? 0);
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  phone(value: string | null): string {
    return value ? formatPhone(value) : '—';
  }

  // --- Loading -------------------------------------------------------------

  private syncSelection(id: number | null): void {
    if (id === null) {
      this.loadedCustomerId = null;
      this.selected.set(null);
      this.isLoadingDetails.set(false);
      this.customerSelected.emit(null);
      return;
    }
    if (id === this.loadedCustomerId) {
      return;
    }
    this.loadedCustomerId = id;
    this.loadDetails(id);
  }

  private loadDetails(id: number): void {
    this.isLoadingDetails.set(true);
    this.crm.getCustomer(id).subscribe({
      next: (details) => {
        this.isLoadingDetails.set(false);
        if (this.control.value !== details.id) {
          return;
        }
        this.selected.set(details);
        this.customerSelected.emit(details);
      },
      error: () => {
        this.isLoadingDetails.set(false);
        this.loadedCustomerId = null;
        this.selected.set(null);
        // The id no longer resolves (deleted/unknown): clear it so the host
        // form cannot submit a dangling reference.
        this.control.setValue(null, { emitEvent: false });
        this.customerSelected.emit(null);
      },
    });
  }
}
