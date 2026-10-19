import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { Theme, ThemeService } from '../../../../core/services/theme.service';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import {
  matchPasswordValidator,
  passwordStrengthValidator,
} from '../../../../shared/utils/password';
import { Profile } from '../../models/profile.models';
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

const THEME_OPTIONS: { value: Theme; label: string; emoji: string }[] = [
  { value: 'light', label: 'Світла', emoji: '☀️' },
  { value: 'dark', label: 'Темна', emoji: '🌙' },
];

@Component({
  selector: 'app-user-profile',
  imports: [ReactiveFormsModule, UiButton, UiInput],
  templateUrl: './user-profile.html',
  styleUrl: './user-profile.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserProfile implements OnInit {
  private readonly profileService = inject(ProfileService);
  private readonly toasts = inject(ToastService);
  private readonly themeService = inject(ThemeService);

  readonly theme = this.themeService.theme;
  readonly themeOptions = THEME_OPTIONS;

  readonly profile = signal<Profile | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly isSavingPassword = signal(false);
  readonly passwordError = signal<string | null>(null);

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
        this.isLoading.set(false);
      },
      error: () => {
        this.profile.set(null);
        this.loadError.set('Не вдалося завантажити профіль.');
        this.isLoading.set(false);
      },
    });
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
        this.toasts.show('Пароль успішно змінено.');
      },
      error: (err: unknown) => {
        this.isSavingPassword.set(false);
        this.passwordError.set(readErrorMessage(err));
      },
    });
  }

  roleLabel(role: number): string {
    return ROLE_LABELS[role] ?? '—';
  }

  roleBadgeClass(role: number): string {
    return ROLE_BADGE_CLASSES[role] ?? 'bg-slate-100 text-slate-600';
  }

  // Names are optional (accounts from before Stage 17) — show a dash instead
  // of blank space.
  displayName(value: string | null): string {
    return value !== null && value.trim() !== '' ? value : '—';
  }

  setTheme(theme: Theme): void {
    this.themeService.setTheme(theme);
  }

  themeOptionClass(theme: Theme): string {
    const base = 'flex cursor-pointer items-center gap-2 rounded-md border px-4 py-2 text-sm';
    return this.theme() === theme
      ? `${base} border-blue-500 bg-blue-50 font-medium text-blue-700`
      : `${base} border-slate-300 text-slate-700 hover:bg-slate-50`;
  }
}

// Surfaces backend ValidationProblem messages (e.g. wrong current password);
// falls back to a generic Ukrainian message.
function readErrorMessage(err: unknown): string {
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
  return 'Не вдалося змінити пароль.';
}
