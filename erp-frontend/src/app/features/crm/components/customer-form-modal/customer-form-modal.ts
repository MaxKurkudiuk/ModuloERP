import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  OnChanges,
  Output,
  SimpleChanges,
  inject,
  signal,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { isHttpError, readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatPhone, validateUkrainianPhone } from '../../../../shared/utils/format';
import { CustomerDetails, SaveCustomerRequest } from '../../models/crm.models';
import { CrmService } from '../../services/crm';

// Create/edit customer dialog shared by the list and the card (Stage 21.7).
// Validation mirrors SaveCustomerValidator so the modal blocks what the API
// would reject; the API stays authoritative (409 for a duplicate phone/email).
@Component({
  selector: 'app-customer-form-modal',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './customer-form-modal.html',
  styleUrl: './customer-form-modal.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerFormModal implements OnChanges {
  private readonly crm = inject(CrmService);
  private readonly toasts = inject(ToastService);

  @Input() isOpen = false;
  @Output() isOpenChange = new EventEmitter<boolean>();
  // null = create; a loaded card = edit (the row alone lacks address/notes).
  @Input() customer: CustomerDetails | null = null;
  @Output() saved = new EventEmitter<CustomerDetails>();

  readonly isSaving = signal(false);
  readonly saveError = signal<string | null>(null);

  readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    phone: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, validateUkrainianPhone, Validators.maxLength(32)],
    }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.email, Validators.maxLength(200)],
    }),
    address: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(500)],
    }),
    notes: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(1000)],
    }),
  });

  get isEdit(): boolean {
    return this.customer !== null;
  }

  ngOnChanges(changes: SimpleChanges): void {
    // Re-seed on every open so a cancelled edit does not leak into the next one.
    if (changes['isOpen'] && this.isOpen) {
      this.fillForm(this.customer);
      this.saveError.set(null);
    }
  }

  close(): void {
    this.isOpenChange.emit(false);
  }

  save(): void {
    if (this.isSaving()) {
      return;
    }
    // Trim before validating: pasted padding must not fail the patterns.
    this.trimTextControls();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request: SaveCustomerRequest = {
      name: value.name.trim(),
      phone: value.phone.trim(),
      email: value.email.trim() || null,
      address: value.address.trim() || null,
      notes: value.notes.trim() || null,
    };

    const id = this.customer?.id ?? null;
    this.isSaving.set(true);
    this.saveError.set(null);

    const request$ =
      id === null
        ? this.crm.createCustomer(request)
        : this.crm.updateCustomer(id, request);

    request$.subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.toasts.show(id === null ? 'Клієнта створено.' : 'Клієнта оновлено.');
        this.saved.emit(saved);
        this.close();
      },
      error: (err: unknown) => {
        this.isSaving.set(false);
        this.saveError.set(
          isHttpError(err, 409)
            ? readErrorMessage(err, 'Клієнт з таким телефоном або email уже існує.')
            : readErrorMessage(err, 'Не вдалося зберегти клієнта.'),
        );
      },
    });
  }

  private fillForm(customer: CustomerDetails | null): void {
    this.form.reset({
      name: customer?.name ?? '',
      // Stored phones are normalized (+380…); the mask shows the local form.
      phone: customer?.phone ? formatPhone(customer.phone) : '',
      email: customer?.email ?? '',
      address: customer?.address ?? '',
      notes: customer?.notes ?? '',
    });
  }

  private trimTextControls(): void {
    const keys = ['name', 'phone', 'email', 'address', 'notes'] as const;
    for (const key of keys) {
      const control = this.form.controls[key];
      const value = control.value;
      if (value !== value.trim()) {
        control.setValue(value.trim());
      }
    }
  }
}
