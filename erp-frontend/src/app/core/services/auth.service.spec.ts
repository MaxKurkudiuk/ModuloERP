import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { AUTH_TOKEN_KEY } from '../interceptors/auth.interceptor';
import { AuthService } from './auth.service';
import { ApiService } from './api.service';

describe('AuthService', () => {
  const seedUser = {
    token: 'jwt-test',
    firstName: 'Адмін',
    lastName: 'Тестовий',
    email: 'admin@erp.local',
    role: 'Admin',
  };
  const navigated: unknown[][] = [];
  const navigatedByUrl: unknown[][] = [];

  beforeEach(() => {
    localStorage.clear();
    navigated.length = 0;
    navigatedByUrl.length = 0;
    TestBed.configureTestingModule({
      providers: [
        { provide: ApiService, useValue: { post: () => of(seedUser) } },
        {
          provide: Router,
          useValue: {
            navigate: (...args: unknown[]) => {
              navigated.push(args);
              return Promise.resolve(true);
            },
            navigateByUrl: (...args: unknown[]) => {
              navigatedByUrl.push(args);
              return Promise.resolve(true);
            },
          },
        },
      ],
    });
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('should be created logged out when storage is empty', () => {
    const service = TestBed.inject(AuthService);
    expect(service).toBeTruthy();
    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('login stores the session and authenticates', () => {
    const service = TestBed.inject(AuthService);
    service.login({ email: 'admin@erp.local', password: 'Erp_Test123!' }).subscribe();

    expect(localStorage.getItem(AUTH_TOKEN_KEY)).toBe('jwt-test');
    expect(service.currentUser()).toEqual(seedUser);
    expect(service.isAuthenticated()).toBe(true);
  });

  it('register does not create a session while approval is pending', () => {
    const service = TestBed.inject(AuthService);

    service
      .register({
        firstName: 'Іван',
        lastName: 'Петренко',
        email: 'ivan@erp.local',
        password: 'Secret123!',
        role: 2,
      })
      .subscribe();

    expect(localStorage.getItem(AUTH_TOKEN_KEY)).toBeNull();
    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('restores the session from localStorage', () => {
    localStorage.setItem(AUTH_TOKEN_KEY, 'jwt-test');
    localStorage.setItem(
      'erp_auth_user',
      JSON.stringify({
        firstName: 'Адмін',
        lastName: 'Тестовий',
        email: 'admin@erp.local',
        role: 'Admin',
      }),
    );

    const service = TestBed.inject(AuthService);
    expect(service.currentUser()).toEqual(seedUser);
    expect(service.isAuthenticated()).toBe(true);
  });

  it('migrates a legacy username session to first name', () => {
    localStorage.setItem(AUTH_TOKEN_KEY, 'jwt-test');
    localStorage.setItem('erp_auth_user', JSON.stringify({ username: 'admin', role: 'Admin' }));

    const service = TestBed.inject(AuthService);
    expect(service.currentUser()).toEqual({
      token: 'jwt-test',
      firstName: 'admin',
      lastName: null,
      email: '',
      role: 'Admin',
    });
  });

  it('updates the displayed profile info and persists it', () => {
    const service = TestBed.inject(AuthService);
    service.login({ email: 'admin@erp.local', password: 'Erp_Test123!' }).subscribe();

    service.updateProfileInfo('Олена', 'Коваль', 'olena@erp.local');

    expect(service.currentUser()).toEqual({
      ...seedUser,
      firstName: 'Олена',
      lastName: 'Коваль',
      email: 'olena@erp.local',
    });
    expect(JSON.parse(localStorage.getItem('erp_auth_user')!)).toEqual({
      firstName: 'Олена',
      lastName: 'Коваль',
      email: 'olena@erp.local',
      role: 'Admin',
    });
  });

  it('logout clears the session and navigates to /login', () => {
    const service = TestBed.inject(AuthService);
    service.login({ email: 'admin@erp.local', password: 'Erp_Test123!' }).subscribe();

    service.logout();

    expect(localStorage.getItem(AUTH_TOKEN_KEY)).toBeNull();
    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(navigated).toEqual([[['/login']]]);
  });

  it('redirectAfterAuth honors same-origin returnUrl and defaults to dashboard', () => {
    const service = TestBed.inject(AuthService);

    service.redirectAfterAuth('/inventory');
    service.redirectAfterAuth('https://evil.example/phish');
    service.redirectAfterAuth(undefined);

    expect(navigatedByUrl).toEqual([['/inventory'], ['/dashboard'], ['/dashboard']]);
  });
});
