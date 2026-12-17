import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { createDebouncer } from '../../../../shared/utils/debounce';
import {
  SaveSupplierRequest,
  Supplier,
  SupplierDetails,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';

type ActiveFilter = 'all' | 'active' | 'inactive';

// Mirrors SaveSupplierValidator so the modal blocks what the API would reject.
// Phone is a plain text pattern, not the Ukrainian mobile mask: suppliers often
// publish landlines ("044 …") and the backend accepts any 5–50 phone characters.
const EMAIL_PATTERN = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;
const PHONE_PATTERN = /^[0-9+\-()\s]{5,50}$/;

const CURRENCIES = ['UAH', 'USD', 'EUR', 'PLN'] as const;

@Component({
  selector: 'app-supplier-list',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, UiModal],
  templateUrl: './supplier-list.html',
  styleUrl: './supplier-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierList implements OnInit, OnDestroy {
  private readonly purchasing = inject(PurchasingService);
  private readonly toasts = inject(ToastService);

  readonly currencies = CURRENCIES;

  readonly rows = signal<Supplier[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return '';
    }
    const from = (this.page() - 1) * this.pageSize + 1;
    const to = Math.min(this.page() * this.pageSize, total);
    return `${from}–${to} з ${total}`;
  });

  readonly search = signal('');
  readonly activeFilter = signal<ActiveFilter>('all');

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () => this.search().trim() !== '' || this.activeFilter() !== 'all',
  );

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);
  readonly showModal = signal(false);
  readonly editingId = signal<number | null>(null);

  readonly deleteTarget = signal<Supplier | null>(null);
  readonly showDeleteModal = signal(false);
  readonly isDeleting = signal(false);

  readonly form = new FormGroup({
    code: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(32)],
    }),
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    contactPerson: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(200)],
    }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.pattern(EMAIL_PATTERN), Validators.maxLength(200)],
    }),
    phone: new FormControl('', {
      nonNullable: true,
      validators: [Validators.pattern(PHONE_PATTERN)],
    }),
    address: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(300)],
    }),
    paymentTermsDays: new FormControl<number | null>(0, {
      validators: [Validators.required, Validators.min(0)],
    }),
    deliveryTerms: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(200)],
    }),
    minOrderAmount: new FormControl<number | null>(0, {
      validators: [Validators.required, Validators.min(0)],
    }),
    currency: new FormControl<string>('UAH', {
      nonNullable: true,
      validators: [Validators.required],
    }),
    leadTimeDays: new FormControl<number | null>(0, {
      validators: [Validators.required, Validators.min(0)],
    }),
    notes: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(1000)],
    }),
  });

  // The toolbar applies every filter change at once; the text search is a
  // server-side query, so keystrokes are batched into a single request. The
  // window is cancelled when an instant control (select, reset) takes over,
  // so no stale request lands after it.
  private readonly searchDebouncer = createDebouncer(() => this.applyFilters(), 300);

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.searchDebouncer.cancel();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.purchasing
      .getSuppliers({
        query: this.search().trim() || null,
        active: this.activeFilter() === 'all' ? null : this.activeFilter() === 'active',
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (paged) => {
          this.rows.set(paged.items);
          this.totalCount.set(paged.totalCount);
          this.isLoading.set(false);
        },
        error: () => {
          this.loadError.set('Не вдалося завантажити постачальників.');
          this.isLoading.set(false);
        },
      });
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  resetFilters(): void {
    this.searchDebouncer.cancel();
    this.search.set('');
    this.activeFilter.set('all');
    this.applyFilters();
  }

  onSearchInput(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.searchDebouncer.schedule();
  }

  onActiveChange(event: Event): void {
    this.searchDebouncer.cancel();
    this.activeFilter.set(((event.target as HTMLSelectElement | null)?.value ?? 'all') as ActiveFilter);
    this.applyFilters();
  }

  previousPage(): void {
    if (this.page() <= 1) {
      return;
    }
    this.page.update((p) => p - 1);
    this.load();
  }

  nextPage(): void {
    if (this.page() >= this.totalPages()) {
      return;
    }
    this.page.update((p) => p + 1);
    this.load();
  }

  openCreate(): void {
    this.editingId.set(null);
    this.form.reset({
      code: '',
      name: '',
      contactPerson: '',
      email: '',
      phone: '',
      address: '',
      paymentTermsDays: 0,
      deliveryTerms: '',
      minOrderAmount: 0,
      currency: 'UAH',
      leadTimeDays: 0,
      notes: '',
    });
    this.saveError.set(null);
    this.showModal.set(true);
  }

  // Edit needs the full card (address/notes/terms are not in the list row).
  openEdit(supplier: Supplier): void {
    this.saveError.set(null);
    this.purchasing.getSupplier(supplier.id).subscribe({
      next: (details) => {
        this.fillForm(details);
        this.editingId.set(details.id);
        this.showModal.set(true);
      },
      error: (err: unknown) => {
        this.toasts.show(readErrorMessage(err, 'Не вдалося завантажити постачальника.'));
      },
    });
  }

  save(): void {
    // Trim first: pasted values with padding would otherwise fail the email /
    // phone patterns even though the payload is trimmed anyway.
    this.trimTextControls();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const request: SaveSupplierRequest = {
      code: value.code.trim(),
      name: value.name.trim(),
      contactPerson: value.contactPerson.trim(),
      email: value.email.trim(),
      phone: value.phone.trim(),
      address: value.address.trim(),
      paymentTermsDays: Number(value.paymentTermsDays ?? 0),
      deliveryTerms: value.deliveryTerms.trim(),
      minOrderAmount: Number(value.minOrderAmount ?? 0),
      currency: value.currency,
      leadTimeDays: Number(value.leadTimeDays ?? 0),
      notes: value.notes.trim(),
    };

    const id = this.editingId();
    this.isSaving.set(true);
    this.saveError.set(null);
    const request$ =
      id === null
        ? this.purchasing.createSupplier(request)
        : this.purchasing.updateSupplier(id, request);

    request$.subscribe({
      next: () => {
        this.isSaving.set(false);
        this.showModal.set(false);
        this.toasts.show(id === null ? 'Постачальника створено.' : 'Постачальника оновлено.');
        if (id === null) {
          // The list is ordered by name, so a new row can land on any page.
          this.page.set(1);
        }
        this.load();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(readErrorMessage(err, 'Не вдалося зберегти постачальника.'));
      },
    });
  }

  askDelete(supplier: Supplier): void {
    this.deleteTarget.set(supplier);
    this.showDeleteModal.set(true);
  }

  confirmDelete(): void {
    const target = this.deleteTarget();
    if (target === null || this.isDeleting()) {
      return;
    }
    this.isDeleting.set(true);
    this.purchasing.deactivateSupplier(target.id).subscribe({
      next: () => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        this.toasts.show('Постачальника деактивовано.');
        this.load();
      },
      error: (err: unknown) => {
        this.isDeleting.set(false);
        this.showDeleteModal.set(false);
        this.toasts.show(readErrorMessage(err, 'Не вдалося деактивувати постачальника.'));
      },
    });
  }

  // Text fields are trimmed before validation so pasted padding cannot fail
  // the email/phone patterns (the payload is trimmed either way).
  private trimTextControls(): void {
    const keys = [
      'code',
      'name',
      'contactPerson',
      'email',
      'phone',
      'address',
      'deliveryTerms',
      'notes',
    ] as const;
    for (const key of keys) {
      const control = this.form.controls[key];
      const value = control.value;
      if (value !== value.trim()) {
        control.setValue(value.trim());
      }
    }
  }

  private fillForm(details: SupplierDetails): void {
    this.form.reset({
      code: details.code,
      name: details.name,
      contactPerson: details.contactPerson,
      email: details.email,
      phone: details.phone,
      address: details.address,
      paymentTermsDays: details.paymentTermsDays,
      deliveryTerms: details.deliveryTerms,
      minOrderAmount: details.minOrderAmount,
      currency: details.currency,
      leadTimeDays: details.leadTimeDays,
      notes: details.notes,
    });
  }
}
