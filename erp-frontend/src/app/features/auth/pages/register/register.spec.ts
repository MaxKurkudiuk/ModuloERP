import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { of, throwError } from 'rxjs';

import { RegisterRequest, RegisterResult } from '../../../../core/models/auth.models';
import { AuthService } from '../../../../core/services/auth.service';
import { Register } from './register';

describe('Register', () => {
  let component: Register;
  let fixture: ComponentFixture<Register>;
  let registeredWith: RegisterRequest[];

  const registerResult: RegisterResult = {
    username: 'ivan',
    role: 'Manager',
    status: 'PendingApproval',
  };
  let registerResponse: 'ok' | 'conflict' = 'ok';

  beforeEach(async () => {
    registeredWith = [];
    registerResponse = 'ok';
    await TestBed.configureTestingModule({
      imports: [Register],
      providers: [
        {
          provide: AuthService,
          useValue: {
            register: (request: RegisterRequest) => {
              registeredWith.push(request);
              return registerResponse === 'ok'
                ? of(registerResult)
                : throwError(() => ({ status: 409 }));
            },
          },
        },
        { provide: ActivatedRoute, useValue: { snapshot: {} } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Register);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('registers with names, the selected role and trimmed values', () => {
    component.form.setValue({
      username: '  ivan  ',
      firstName: '  Іван  ',
      lastName: '  Петренко  ',
      email: 'ivan@erp.local',
      password: 'Secret123!',
    });
    component.role.set(1);
    component.submit();

    expect(registeredWith).toEqual([
      {
        username: 'ivan',
        firstName: 'Іван',
        lastName: 'Петренко',
        email: 'ivan@erp.local',
        password: 'Secret123!',
        role: 1,
      },
    ]);
    expect(component.error()).toBeNull();
  });

  it('shows the pending-approval notice instead of starting a session', () => {
    component.form.setValue({
      username: 'ivan',
      firstName: 'Іван',
      lastName: 'Петренко',
      email: 'ivan@erp.local',
      password: 'Secret123!',
    });

    component.submit();

    expect(component.success()).toBe(
      'Акаунт створено. Очікуйте підтвердження адміністратором.',
    );
    expect(component.form.controls.password.value).toBe('');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('До входу');
  });

  it('shows an error on 409', () => {
    registerResponse = 'conflict';
    component.form.setValue({
      username: 'ivan',
      firstName: 'Іван',
      lastName: 'Петренко',
      email: 'ivan@erp.local',
      password: 'Secret123!',
    });
    component.submit();

    expect(component.error()).toBe('Цей email вже зареєстровано');
    expect(component.success()).toBeNull();
  });

  it('does not submit an invalid form', () => {
    component.form.setValue({
      username: '',
      firstName: '',
      lastName: '',
      email: 'not-an-email',
      password: 'short',
    });
    component.submit();

    expect(registeredWith).toEqual([]);
    expect(component.form.controls.firstName.touched).toBe(true);
    expect(component.form.controls.lastName.touched).toBe(true);
  });
});
