import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { isHttpError } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { AuthCard } from '../../components/auth-card/auth-card';

interface RoleOption {
  value: number;
  label: string;
}

const ROLE_OPTIONS: RoleOption[] = [
  { value: 0, label: 'Адмін' },
  { value: 1, label: 'Менеджер' },
  { value: 2, label: 'Працівник складу' },
];

/** Default role for self-registration (matches RegisterRequestDto.Role). */
const DEFAULT_ROLE = 2;

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, AuthCard],
  templateUrl: './register.html',
  styleUrl: './register.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Register {
  private readonly auth = inject(AuthService);

  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);
  // Set after successful sign-up: no session is started, the account is pending.
  readonly success = signal<string | null>(null);
  readonly roleOptions = ROLE_OPTIONS;
  readonly role = signal<number>(DEFAULT_ROLE);

  readonly form = new FormGroup({
    username: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    firstName: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    lastName: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100)],
    }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.email],
    }),
    password: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.minLength(8)],
    }),
  });

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.isLoading.set(true);
    this.error.set(null);
    this.auth
      .register({
        username: this.form.controls.username.value.trim(),
        firstName: this.form.controls.firstName.value.trim(),
        lastName: this.form.controls.lastName.value.trim(),
        email: this.form.controls.email.value.trim(),
        password: this.form.controls.password.value,
        role: this.role(),
      })
      .subscribe({
        next: () => {
          this.isLoading.set(false);
          // Drop the password from component state and show the pending notice.
          this.form.reset();
          this.success.set('Акаунт створено. Очікуйте підтвердження адміністратором.');
        },
        error: (err: unknown) => {
          this.isLoading.set(false);
          this.error.set(
            isHttpError(err, 409) ? 'Цей email вже зареєстровано' : 'Не вдалося зареєструватися',
          );
        },
      });
  }
}
