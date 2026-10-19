import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { isHttpError } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiInput } from '../../../../shared/components/ui-input/ui-input';
import { AuthCard } from '../../components/auth-card/auth-card';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, UiButton, UiInput, AuthCard],
  templateUrl: './login.html',
  styleUrl: './login.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Login {
  private readonly auth = inject(AuthService);

  // Bound from ?returnUrl=... via withComponentInputBinding (app.config.ts).
  readonly returnUrl = input<string>();

  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);

  readonly form = new FormGroup({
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
      .login({
        email: this.form.controls.email.value.trim(),
        password: this.form.controls.password.value,
      })
      .subscribe({
        next: () => {
          this.isLoading.set(false);
          this.auth.redirectAfterAuth(this.returnUrl());
        },
        error: (err: unknown) => {
          this.isLoading.set(false);
          if (isHttpError(err, 401)) {
            this.error.set('Невірний email або пароль');
          } else if (isHttpError(err, 403)) {
            // Stage 18.5: self-registered accounts stay pending until approved.
            this.error.set('Акаунт очікує підтвердження адміністратором');
          } else {
            this.error.set('Не вдалося увійти');
          }
        },
      });
  }
}
