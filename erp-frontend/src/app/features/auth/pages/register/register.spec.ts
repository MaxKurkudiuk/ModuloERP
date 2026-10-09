import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { RegisterRequest } from '../../../../core/models/auth.models';
import { AuthService } from '../../../../core/services/auth.service';
import { Register } from './register';

describe('Register', () => {
  let component: Register;
  let fixture: ComponentFixture<Register>;
  let navigatedByUrl: string[];
  let registeredWith: RegisterRequest[];

  const authUser = { token: 'jwt-test', username: 'ivan', role: 'Manager' };
  let registerResponse: 'ok' | 'conflict' = 'ok';

  beforeEach(async () => {
    navigatedByUrl = [];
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

    fixture = TestBed.createComponent(Register);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('registers with the selected role and navigates to dashboard', () => {
    component.form.setValue({ username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!' });
    component.role.set(1);
    component.submit();

    expect(registeredWith).toEqual([
      { username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!', role: 1 },
    ]);
    expect(navigatedByUrl).toEqual(['/dashboard']);
    expect(component.error()).toBeNull();
  });

  it('shows an error on 409 without navigating', () => {
    registerResponse = 'conflict';
    component.form.setValue({ username: 'ivan', email: 'ivan@erp.local', password: 'Secret123!' });
    component.submit();

    expect(component.error()).toBe('Цей email вже зареєстровано');
    expect(navigatedByUrl).toEqual([]);
  });

  it('does not submit an invalid form', () => {
    component.form.setValue({ username: '', email: 'not-an-email', password: 'short' });
    component.submit();

    expect(registeredWith).toEqual([]);
    expect(navigatedByUrl).toEqual([]);
  });
});
