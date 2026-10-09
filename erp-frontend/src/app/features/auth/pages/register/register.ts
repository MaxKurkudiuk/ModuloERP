import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';

interface RoleOption {
  value: number;
  label: string;
}

const ROLE_OPTIONS: RoleOption[] = [
  { value: 0, label: 'Адмін' },
  { value: 1, label: 'Менеджер' },
  { value: 2, label: 'Працівник складу' },
];

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput],
  templateUrl: './register.html',
  styleUrl: './register.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Register {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  // Bound from ?returnUrl=... via withComponentInputBinding (app.config.ts).
  readonly returnUrl = input<string>();

  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);
  readonly roleOptions = ROLE_OPTIONS;
  readonly role = signal<number>(2);

  readonly form = new FormGroup({
    username: new FormControl('', {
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
        email: this.form.controls.email.value.trim(),
        password: this.form.controls.password.value,
        role: this.role(),
      })
      .subscribe({
        next: () => {
          this.isLoading.set(false);
          const target = this.returnUrl();
          this.router.navigateByUrl(target && target.startsWith('/') ? target : '/dashboard');
        },
        error: (err: unknown) => {
          this.isLoading.set(false);
          this.error.set(isConflict(err) ? 'Цей email вже зареєстровано' : 'Не вдалося зареєструватися');
        },
      });
  }
}

function isConflict(err: unknown): boolean {
  return (
    typeof err === 'object' &&
    err !== null &&
    'status' in err &&
    (err as { status: unknown }).status === 409
  );
}
