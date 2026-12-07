import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot } from '@angular/router';

import { AuthUser } from '../models/auth.models';
import { AuthService } from '../services/auth.service';
import { adminGuard } from './admin.guard';

describe('adminGuard', () => {
  const route = {} as ActivatedRouteSnapshot;
  const state = { url: '/admin/users' } as RouterStateSnapshot;

  function setup(role: string | null) {
    const user: AuthUser | null =
      role === null
        ? null
        : {
            token: 'test-token',
            firstName: null,
            lastName: null,
            email: 'user@example.com',
            role,
          };

    const trees: unknown[][] = [];
    TestBed.configureTestingModule({
      providers: [
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => user !== null,
            currentUser: () => user,
          },
        },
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

  it('allows an administrator through', () => {
    setup('Admin');
    const result = TestBed.runInInjectionContext(() => adminGuard(route, state));
    expect(result).toBe(true);
  });

  it('redirects a manager to the dashboard', () => {
    const { trees } = setup('Manager');
    const result = TestBed.runInInjectionContext(() => adminGuard(route, state));

    expect(result).toEqual({ redirected: true });
    expect(trees).toEqual([[['/dashboard']]]);
  });

  it('redirects a warehouse worker to the dashboard', () => {
    const { trees } = setup('WarehouseWorker');
    TestBed.runInInjectionContext(() => adminGuard(route, state));

    expect(trees).toEqual([[['/dashboard']]]);
  });

  it('redirects a logged-out user to /login with returnUrl', () => {
    const { trees } = setup(null);
    TestBed.runInInjectionContext(() => adminGuard(route, state));

    expect(trees).toEqual([[['/login'], { queryParams: { returnUrl: '/admin/users' } }]]);
  });
});
