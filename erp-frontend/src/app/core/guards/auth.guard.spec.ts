import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot } from '@angular/router';

import { AuthService } from '../services/auth.service';
import { authGuard } from './auth.guard';

describe('authGuard', () => {
  const route = {} as ActivatedRouteSnapshot;
  const state = { url: '/inventory' } as RouterStateSnapshot;

  function setup(isAuthenticated: boolean) {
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
    return { trees };
  }

  it('allows authenticated users through', () => {
    setup(true);
    const result = TestBed.runInInjectionContext(() => authGuard(route, state));
    expect(result).toBe(true);
  });

  it('redirects to /login with returnUrl when logged out', () => {
    const { trees } = setup(false);
    const result = TestBed.runInInjectionContext(() => authGuard(route, state));

    expect(result).toEqual({ redirected: true });
    expect(trees).toEqual([[['/login'], { queryParams: { returnUrl: '/inventory' } }]]);
  });
});
