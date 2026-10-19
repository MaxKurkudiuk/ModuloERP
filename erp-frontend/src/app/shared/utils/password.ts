import type { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

// Mirrors ChangePasswordValidator (backend): min length is handled by
// Validators.minLength; this validator covers composition rules. Empty values
// pass — Validators.required owns that case.
export function passwordStrengthValidator(control: AbstractControl): ValidationErrors | null {
  const value = (control.value ?? '') as string;
  if (value === '') {
    return null;
  }
  const errors: ValidationErrors = {};
  if (!/\d/.test(value)) {
    errors['passwordDigit'] = true;
  }
  if (!/[^a-zA-Z0-9]/.test(value)) {
    errors['passwordSpecial'] = true;
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

// Confirmation must equal the other field once it has content.
export function matchPasswordValidator(other: AbstractControl): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = (control.value ?? '') as string;
    if (value === '') {
      return null;
    }
    return value === ((other.value ?? '') as string) ? null : { passwordMismatch: true };
  };
}
