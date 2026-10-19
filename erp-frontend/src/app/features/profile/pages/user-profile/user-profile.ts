import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import {
  matchPasswordValidator,
  passwordStrengthValidator,
} from '../../../../shared/utils/password';
import { Profile, UpdateProfileRequest } from '../../models/profile.models';
import { ProfileService } from '../../services/profile';

// Ukrainian role labels — same wording as the registration form.
const ROLE_LABELS: Record<number, string> = {
  0: 'Адмін',
  1: 'Менеджер',
  2: 'Працівник складу',
};

// Role badge palette, mirroring the order-status badges (blue for Manager).
const ROLE_BADGE_CLASSES: Record<number, string> = {
  0: 'bg-purple-100 text-purple-800',
  1: 'bg-blue-100 text-blue-800',
  2: 'bg-slate-200 text-slate-700',
};

type PersonalFormValue = {
  username: string;
  firstName: string;
  lastName: string;
  email: string;
};

@Component({
  selector: 'app-user-profile',
  imports: [ReactiveFormsModule, UiButton, UiInput, UiModal],
  templateUrl: './user-profile.html',
  styleUrl: './user-profile.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserProfile implements OnInit {
  private readonly profileService = inject(ProfileService);
  private readonly toasts = inject(ToastService);
  private readonly auth = inject(AuthService);

  readonly profile = signal<Profile | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly isSavingProfile = signal(false);
  readonly personalError = signal<string | null>(null);

  // Changing the login email requires the current password (Stage 18.4).
  readonly isEmailConfirmOpen = signal(false);
  readonly isConfirmingEmail = signal(false);
  readonly emailConfirmError = signal<string | null>(null);
  readonly pendingEmail = signal<string | null>(null);
  readonly emailPassword = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required],
  });
  private pendingUpdate: UpdateProfileRequest | null = null;

  readonly isPasswordFormOpen = signal(false);
  readonly isSavingPassword = signal(false);
  readonly passwordError = signal<string | null>(null);

  // Editable personal data (Stage 18.3). Role stays read-only.
  readonly personalForm = new FormGroup({
    username: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    firstName: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(100)],
    }),
    lastName: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(100)],
    }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.email, Validators.maxLength(254)],
    }),
  });

  private readonly personalValue = toSignal(
    this.personalForm.valueChanges as Observable<PersonalFormValue>,
    { initialValue: this.personalForm.getRawValue() },
  );

  // The save button activates on an actual edit, not merely on focus/blur.
  readonly hasPersonalChanges = computed(() => {
    const profile = this.profile();
    if (profile === null) {
      return false;
    }
    const value = this.personalValue();
    return (
      (value.username.trim() || null) !== (profile.username || null) ||
      (value.firstName.trim() || null) !== (profile.firstName ?? null) ||
      (value.lastName.trim() || null) !== (profile.lastName ?? null) ||
      value.email.trim().toLowerCase() !== profile.email.toLowerCase()
    );
  });

  // Mirrors ChangePasswordValidator: current required, new ≥ 8 with a digit and
  // a special character, confirmation equal to the new password.
  private readonly newPassword = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.minLength(8), passwordStrengthValidator],
  });

  private readonly confirmPassword = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, matchPasswordValidator(this.newPassword)],
  });

  readonly passwordForm = new FormGroup({
    currentPassword: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required],
    }),
    newPassword: this.newPassword,
    confirmNewPassword: this.confirmPassword,
  });

  constructor() {
    // Re-check the confirmation whenever the new password changes; otherwise
    // "match" would stay valid against the old value.
    this.newPassword.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.confirmPassword.updateValueAndValidity({ emitEvent: false });
    });
  }

  ngOnInit(): void {
    this.loadProfile();
  }

  loadProfile(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.profileService.getMe().subscribe({
      next: (profile) => {
        this.profile.set(profile);
        this.fillPersonalForm(profile);
        this.isLoading.set(false);
      },
      error: () => {
        this.profile.set(null);
        this.loadError.set('Не вдалося завантажити профіль.');
        this.isLoading.set(false);
      },
    });
  }

  savePersonalData(): void {
    // Trim before validating so accidental surrounding spaces do not make a
    // valid email look invalid; the trimmed values are what gets displayed too.
    const controls = this.personalForm.controls;
    controls.username.setValue(controls.username.value.trim(), { emitEvent: false });
    controls.firstName.setValue(controls.firstName.value.trim(), { emitEvent: false });
    controls.lastName.setValue(controls.lastName.value.trim(), { emitEvent: false });
    controls.email.setValue(controls.email.value.trim(), { emitEvent: false });

    if (this.personalForm.invalid) {
      this.personalForm.markAllAsTouched();
      return;
    }

    const value = this.personalForm.getRawValue();
    const request: UpdateProfileRequest = {
      username: value.username,
      firstName: value.firstName || null,
      lastName: value.lastName || null,
      email: value.email,
    };

    // Email is the login identity: ask for the current password first.
    if (value.email.toLowerCase() !== (this.profile()?.email ?? '').toLowerCase()) {
      this.pendingUpdate = request;
      this.pendingEmail.set(value.email);
      this.emailPassword.reset();
      this.emailConfirmError.set(null);
      this.isEmailConfirmOpen.set(true);
      return;
    }

    this.submitProfileUpdate(request, false);
  }

  confirmEmailChange(): void {
    if (this.emailPassword.invalid) {
      this.emailPassword.markAsTouched();
      return;
    }
    const pending = this.pendingUpdate;
    if (pending === null) {
      return;
    }
    this.submitProfileUpdate(
      { ...pending, currentPassword: this.emailPassword.value },
      true,
    );
  }

  cancelEmailChange(): void {
    this.isEmailConfirmOpen.set(false);
    this.pendingUpdate = null;
    this.pendingEmail.set(null);
    this.emailPassword.reset();
    this.emailConfirmError.set(null);
  }

  private submitProfileUpdate(request: UpdateProfileRequest, fromModal: boolean): void {
    const loading = fromModal ? this.isConfirmingEmail : this.isSavingProfile;
    const error = fromModal ? this.emailConfirmError : this.personalError;
    loading.set(true);
    error.set(null);

    this.profileService.updateInfo(request).subscribe({
      next: (profile) => {
        loading.set(false);
        this.profile.set(profile);
        this.auth.updateUsername(profile.username);
        this.fillPersonalForm(profile);
        if (fromModal) {
          this.isEmailConfirmOpen.set(false);
          this.pendingUpdate = null;
          this.pendingEmail.set(null);
          this.emailPassword.reset();
        }
        this.toasts.show('Дані профілю оновлено.');
      },
      error: (err: unknown) => {
        loading.set(false);
        error.set(readErrorMessage(err, 'Не вдалося оновити дані профілю.'));
      },
    });
  }

  togglePasswordForm(): void {
    this.isPasswordFormOpen.update((open) => !open);
    if (!this.isPasswordFormOpen()) {
      this.passwordError.set(null);
    }
  }

  changePassword(): void {
    if (this.passwordForm.invalid) {
      this.passwordForm.markAllAsTouched();
      return;
    }

    this.isSavingPassword.set(true);
    this.passwordError.set(null);
    this.profileService.changePassword(this.passwordForm.getRawValue()).subscribe({
      next: () => {
        this.isSavingPassword.set(false);
        this.passwordForm.reset();
        this.isPasswordFormOpen.set(false);
        this.toasts.show('Пароль успішно змінено.');
      },
      error: (err: unknown) => {
        this.isSavingPassword.set(false);
        this.passwordError.set(readErrorMessage(err, 'Не вдалося змінити пароль.'));
      },
    });
  }

  roleLabel(role: number): string {
    return ROLE_LABELS[role] ?? '—';
  }

  roleBadgeClass(role: number): string {
    return ROLE_BADGE_CLASSES[role] ?? 'bg-slate-100 text-slate-600';
  }

  private fillPersonalForm(profile: Profile): void {
    // reset() (instead of patchValue) clears dirty/touched so "Зберегти зміни"
    // starts disabled after every load or successful save.
    this.personalForm.reset({
      username: profile.username,
      firstName: profile.firstName ?? '',
      lastName: profile.lastName ?? '',
      email: profile.email,
    });
  }
}

// Surfaces backend ValidationProblem messages (e.g. email already taken);
// falls back to the caller's generic Ukrainian message.
function readErrorMessage(err: unknown, fallback: string): string {
  const error = (err as { error?: unknown } | null)?.error;
  if (typeof error === 'object' && error !== null) {
    const problem = error as { detail?: unknown; errors?: unknown };
    if (problem.errors && typeof problem.errors === 'object') {
      const first = Object.values(problem.errors as Record<string, unknown>).flat()[0];
      if (typeof first === 'string' && first) {
        return first;
      }
    }
    if (typeof problem.detail === 'string' && problem.detail) {
      return problem.detail;
    }
  }
  return fallback;
}
