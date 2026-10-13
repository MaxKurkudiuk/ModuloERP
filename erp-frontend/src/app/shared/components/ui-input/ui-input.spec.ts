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
});
