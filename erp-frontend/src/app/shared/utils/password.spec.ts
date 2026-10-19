import { FormControl, FormGroup, Validators } from '@angular/forms';
import { matchPasswordValidator, passwordStrengthValidator } from './password';

describe('password validators', () => {
  it('accepts a password with a digit and a special character', () => {
    const control = new FormControl('Erp_New456!', [passwordStrengthValidator]);

    expect(control.errors).toBeNull();
  });

  it('flags a missing digit', () => {
    const control = new FormControl('abcdefgh!', [passwordStrengthValidator]);

    expect(control.errors).toEqual({ passwordDigit: true });
  });

  it('flags a missing special character', () => {
    const control = new FormControl('abcdefgh1', [passwordStrengthValidator]);

    expect(control.errors).toEqual({ passwordSpecial: true });
  });

  it('lets required/minLength own empty and short values', () => {
    expect(new FormControl('', [passwordStrengthValidator]).errors).toBeNull();
  });

  it('requires the confirmation to match the new password', () => {
    const newPassword = new FormControl('Erp_New456!', { nonNullable: true });
    const form = new FormGroup({
      newPassword,
      confirm: new FormControl('Erp_New456!', [
        Validators.required,
        matchPasswordValidator(newPassword),
      ]),
    });

    expect(form.controls.confirm.errors).toBeNull();

    form.controls.confirm.setValue('Erp_New456?');
    expect(form.controls.confirm.errors).toEqual({ passwordMismatch: true });

    form.controls.newPassword.setValue('Erp_New456?');
    form.controls.confirm.updateValueAndValidity();
    expect(form.controls.confirm.errors).toBeNull();
  });
});
