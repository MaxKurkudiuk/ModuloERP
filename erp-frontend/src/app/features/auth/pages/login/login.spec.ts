import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { AuthService } from '../../../../core/services/auth.service';
import { Login } from './login';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;
  let navigatedByUrl: string[];

  const authUser = { token: 'jwt-test', username: 'admin', role: 'Admin' };
  let loginResponse: 'ok' | 'unauthorized' = 'ok';

  beforeEach(async () => {
    navigatedByUrl = [];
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
                : throwError(() => ({ status: 401 })),
          },
        },
        {
          provide: Router,
          useValue: {
            navigateByUrl: (url: string) => {
              navigatedByUrl.push(url);
              return Promise.resolve(true);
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

  it('navigates to dashboard after successful login', () => {
    component.form.setValue({ email: 'admin@erp.local', password: 'Erp_Test123!' });
    component.submit();

    expect(navigatedByUrl).toEqual(['/dashboard']);
    expect(component.error()).toBeNull();
  });

  it('returns to returnUrl when provided', () => {
    fixture.componentRef.setInput('returnUrl', '/inventory');
    component.form.setValue({ email: 'admin@erp.local', password: 'Erp_Test123!' });
    component.submit();

    expect(navigatedByUrl).toEqual(['/inventory']);
  });

  it('shows an error on 401 without navigating', () => {
    loginResponse = 'unauthorized';
    component.form.setValue({ email: 'admin@erp.local', password: 'wrongpass1' });
    component.submit();

    expect(component.error()).toBe('Невірний email або пароль');
    expect(navigatedByUrl).toEqual([]);
  });

  it('does not submit an invalid form', () => {
    component.form.setValue({ email: 'not-an-email', password: 'short' });
    component.submit();

    expect(navigatedByUrl).toEqual([]);
    expect(component.error()).toBeNull();
  });
});
