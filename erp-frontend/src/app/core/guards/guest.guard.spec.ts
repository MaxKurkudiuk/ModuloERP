import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot } from '@angular/router';

import { AuthService } from '../services/auth.service';
import { guestGuard } from './guest.guard';

describe('guestGuard', () => {
  const state = { url: '/login' } as RouterStateSnapshot;

  function setup(isAuthenticated: boolean, queryParams: Record<string, unknown> = {}) {
    const trees: unknown[][] = [];
    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: { isAuthenticated: () => isAuthenticated } },
        {
          provide: Router,
          useValue: {
            createUrlTree: (...args: unknown[]) => {
              trees.push(args);
              return { redirected: true };
            },
          },
        },
      ],
    });
    const route = { queryParams } as ActivatedRouteSnapshot;
    return { route, trees };
  }

  it('allows logged-out users through', () => {
    const { route } = setup(false);
    const result = TestBed.runInInjectionContext(() => guestGuard(route, state));
    expect(result).toBe(true);
  });

  it('redirects logged-in users to the dashboard', () => {
    const { route, trees } = setup(true);
    const result = TestBed.runInInjectionContext(() => guestGuard(route, state));

    expect(result).toEqual({ redirected: true });
    expect(trees).toEqual([[['/dashboard']]]);
  });

  it('honors a same-origin returnUrl', () => {
    const { route, trees } = setup(true, { returnUrl: '/inventory' });
    TestBed.runInInjectionContext(() => guestGuard(route, state));

    expect(trees).toEqual([[['/inventory']]]);
  });
});
