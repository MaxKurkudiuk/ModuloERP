import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, Validators } from '@angular/forms';

import { UiInput } from './ui-input';

describe('UiInput', () => {
  let component: UiInput;
  let fixture: ComponentFixture<UiInput>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [UiInput],
    }).compileComponents();

    fixture = TestBed.createComponent(UiInput);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('shows min and max messages for numeric bounds', () => {
    component.control = new FormControl(-5, [Validators.min(1)]);
    component.control.markAsTouched();
    expect(component.errorMessage).toBe('Мінімум 1');

    component.control = new FormControl(100, [Validators.max(45)]);
    component.control.markAsTouched();
    expect(component.errorMessage).toBe('Максимум 45');
  });

  it('distinguishes incomplete from invalid phone numbers', () => {
    component.control = new FormControl('+38 (084) 342-23');
    component.control.markAsTouched();
    component.control.setErrors({ phoneIncomplete: true });
    expect(component.errorMessage).toBe('Номер неповний: введіть усі 10 цифр');

    component.control.setErrors({ phoneInvalid: true });
    expect(component.errorMessage).toBe('Невалідний номер телефону');
  });

  it('explains password composition and mismatch errors', () => {
    component.control = new FormControl('');
    component.control.markAsTouched();

    component.control.setErrors({ passwordDigit: true });
    expect(component.errorMessage).toBe('Пароль повинен містити щонайменше одну цифру');

    component.control.setErrors({ passwordSpecial: true });
    expect(component.errorMessage).toBe('Пароль повинен містити щонайменше один спецсимвол');

    component.control.setErrors({ passwordMismatch: true });
    expect(component.errorMessage).toBe('Паролі не збігаються');
  });
});
