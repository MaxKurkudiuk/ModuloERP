import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { of, throwError } from 'rxjs';

import { AuthService } from '../../../../core/services/auth.service';
import { Login } from './login';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;
  let redirectedTo: (string | undefined)[];

  const authUser = {
    token: 'jwt-test',
    firstName: 'Адмін',
    lastName: 'Тестовий',
    email: 'admin@erp.local',
    role: 'Admin',
  };
  let loginResponse: 'ok' | 'unauthorized' | 'pending' = 'ok';

  beforeEach(async () => {
    redirectedTo = [];
    loginResponse = 'ok';
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        {
          provide: AuthService,
          useValue: {
            login: () =>
              loginResponse === 'ok'
                ? of(authUser)
                : throwError(() => ({
                    status: loginResponse === 'pending' ? 403 : 401,
                  })),
            redirectAfterAuth: (returnUrl?: string) => {
              redirectedTo.push(returnUrl);
            },
          },
        },
        { provide: ActivatedRoute, useValue: { snapshot: {} } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('delegates post-login navigation to AuthService', () => {
    component.form.setValue({ email: 'admin@erp.local', password: 'Erp_Test123!' });
    component.submit();

    expect(redirectedTo).toEqual([undefined]);
    expect(component.error()).toBeNull();
  });

  it('forwards returnUrl to AuthService', () => {
    fixture.componentRef.setInput('returnUrl', '/inventory');
    component.form.setValue({ email: 'admin@erp.local', password: 'Erp_Test123!' });
    component.submit();

    expect(redirectedTo).toEqual(['/inventory']);
  });

  it('shows an error on 401 without navigating', () => {
    loginResponse = 'unauthorized';
    component.form.setValue({ email: 'admin@erp.local', password: 'wrongpass1' });
    component.submit();

    expect(component.error()).toBe('Невірний email або пароль');
    expect(redirectedTo).toEqual([]);
  });

  it('shows a pending-approval message on 403 without navigating', () => {
    loginResponse = 'pending';
    component.form.setValue({ email: 'ivan@erp.local', password: 'Secret123!' });
    component.submit();

    expect(component.error()).toBe('Акаунт очікує підтвердження адміністратором');
    expect(redirectedTo).toEqual([]);
  });

  it('does not submit an invalid form', () => {
    component.form.setValue({ email: 'not-an-email', password: 'short' });
    component.submit();

    expect(redirectedTo).toEqual([]);
    expect(component.error()).toBeNull();
  });
});
