import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { of, throwError } from 'rxjs';

import { RegisterRequest } from '../../../../core/models/auth.models';
import { AuthService } from '../../../../core/services/auth.service';
import { Register } from './register';

describe('Register', () => {
  let component: Register;
  let fixture: ComponentFixture<Register>;
  let redirectedTo: (string | undefined)[];
  let registeredWith: RegisterRequest[];

  const authUser = { token: 'jwt-test', username: 'ivan', role: 'Manager' };
  let registerResponse: 'ok' | 'conflict' = 'ok';

  beforeEach(async () => {
    redirectedTo = [];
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
                ? of(authUser)
                : throwError(() => ({ status: 409 }));
            },
            redirectAfterAuth: (returnUrl?: string) => {
              redirectedTo.push(returnUrl);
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

  it('registers with the selected role and delegates navigation', () => {
    component.form.setValue({ username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!' });
    component.role.set(1);
    component.submit();

    expect(registeredWith).toEqual([
      { username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!', role: 1 },
    ]);
    expect(redirectedTo).toEqual([undefined]);
    expect(component.error()).toBeNull();
  });

  it('shows an error on 409 without navigating', () => {
    registerResponse = 'conflict';
    component.form.setValue({ username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!' });
    component.submit();

    expect(component.error()).toBe('Цей email вже зареєстровано');
    expect(redirectedTo).toEqual([]);
  });

  it('does not submit an invalid form', () => {
    component.form.setValue({ username: '', email: 'not-an-email', password: 'short' });
    component.submit();

    expect(registeredWith).toEqual([]);
    expect(redirectedTo).toEqual([]);
  });
});
