import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { AUTH_TOKEN_KEY } from '../interceptors/auth.interceptor';
import { AuthUser, LoginRequest, RegisterRequest, RegisterResult } from '../models/auth.models';
import { ApiService } from './api.service';

const AUTH_USER_KEY = 'erp_auth_user';

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  readonly currentUser = signal<AuthUser | null>(readStoredUser());
  readonly isAuthenticated = computed(() => this.currentUser() !== null);

  login(request: LoginRequest): Observable<AuthUser> {
    return this.api
      .post<AuthUser>('auth/login', request)
      .pipe(tap((user) => this.setSession(user)));
  }

  register(request: RegisterRequest): Observable<RegisterResult> {
    // Registration does not start a session: the account is pending admin
    // approval. Login remains the only path to a token.
    return this.api.post<RegisterResult>('auth/register', request);
  }

  logout(): void {
    localStorage.removeItem(AUTH_TOKEN_KEY);
    localStorage.removeItem(AUTH_USER_KEY);
    this.currentUser.set(null);
    void this.router.navigate(['/login']);
  }

  /**
   * Shared post-login/registration landing: honors ?returnUrl=... when it is a
   * same-origin path, otherwise falls back to the dashboard. Centralized here
   * (with the leading-slash check) so auth pages cannot introduce open redirects.
   */
  redirectAfterAuth(returnUrl?: string): void {
    this.router.navigateByUrl(returnUrl && returnUrl.startsWith('/') ? returnUrl : '/dashboard');
  }

  updateProfileInfo(firstName: string | null, lastName: string | null, email: string): void {
    const current = this.currentUser();
    if (current === null) {
      return;
    }
    localStorage.setItem(
      AUTH_USER_KEY,
      JSON.stringify({ firstName, lastName, email, role: current.role }),
    );
    this.currentUser.set({ ...current, firstName, lastName, email });
  }

  private setSession(user: AuthUser): void {
    // The token lives under AUTH_TOKEN_KEY as a raw JWT string — that is the exact
    // key/value shape authInterceptor reads when attaching the Bearer header.
    localStorage.setItem(AUTH_TOKEN_KEY, user.token);
    localStorage.setItem(
      AUTH_USER_KEY,
      JSON.stringify({
        firstName: user.firstName,
        lastName: user.lastName,
        email: user.email,
        role: user.role,
      }),
    );
    this.currentUser.set(user);
  }
}

function readStoredUser(): AuthUser | null {
  const token = localStorage.getItem(AUTH_TOKEN_KEY);
  const profile = localStorage.getItem(AUTH_USER_KEY);
  if (!token || !profile) {
    return null;
  }
  try {
    const raw = JSON.parse(profile) as Record<string, unknown>;
    const role = raw['role'];
    if (typeof role !== 'string') {
      return null;
    }

    // Legacy sessions (pre-18.6) stored { username, role }; keep them signed in
    // by mapping the old username to the first-name slot.
    const legacyName = typeof raw['username'] === 'string' ? raw['username'] : null;
    const firstName =
      typeof raw['firstName'] === 'string' ? raw['firstName'] : legacyName;
    const lastName = typeof raw['lastName'] === 'string' ? raw['lastName'] : null;
    const email = typeof raw['email'] === 'string' ? raw['email'] : '';

    if (firstName === null && lastName === null && email === '') {
      return null;
    }
    return { token, firstName, lastName, email, role };
  } catch {
    return null;
  }
}
