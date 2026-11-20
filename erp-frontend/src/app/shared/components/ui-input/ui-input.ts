import { Component, Input } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { PhoneMaskDirective } from '../../directives/phone-mask.directive';

@Component({
  selector: 'app-ui-input',
  imports: [ReactiveFormsModule, PhoneMaskDirective],
  templateUrl: './ui-input.html',
  styleUrl: './ui-input.css',
})
export class UiInput {
  @Input() control = new FormControl();
  @Input() label = '';
  @Input() type = 'text';
  @Input() placeholder = '';
  @Input() min: number | null = null;
  @Input() id?: string;
  // Live "+38 (0__) ___-__-__" mask for phone fields (no-op for other inputs).
  @Input() phoneMask = false;

  get errorMessage(): string | null {
    const control = this.control;
    if (!control.touched || !control.errors) {
      return null;
    }
    if (control.errors['required']) {
      return "Це поле обов'язкове";
    }
    if (control.errors['email']) {
      return 'Введіть коректний email';
    }
    if (control.errors['phoneIncomplete']) {
      return 'Номер неповний: введіть усі 10 цифр';
    }
    if (control.errors['phoneInvalid']) {
      return 'Невалідний номер телефону';
    }
    if (control.errors['min']) {
      return `Мінімум ${control.errors['min'].min}`;
    }
    if (control.errors['max']) {
      return `Максимум ${control.errors['max'].max}`;
    }
    if (control.errors['minlength']) {
      return `Мінімум ${control.errors['minlength'].requiredLength} символів`;
    }
    if (control.errors['maxlength']) {
      return `Максимум ${control.errors['maxlength'].requiredLength} символів`;
    }
    if (control.errors['passwordDigit']) {
      return 'Пароль повинен містити щонайменше одну цифру';
    }
    if (control.errors['passwordSpecial']) {
      return 'Пароль повинен містити щонайменше один спецсимвол';
    }
    if (control.errors['passwordMismatch']) {
      return 'Паролі не збігаються';
    }
    if (control.errors['positiveInteger']) {
      return 'Введіть ціле число більше 0';
    }
    return 'Некоректне значення';
  }
}
