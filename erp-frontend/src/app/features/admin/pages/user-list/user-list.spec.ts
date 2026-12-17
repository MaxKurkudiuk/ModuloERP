import { WritableSignal, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { AuthUser } from '../../../../core/models/auth.models';
import { AuthService } from '../../../../core/services/auth.service';
import {
  UserDetails,
  UserListItem,
  UserQuery,
  UserRole,
  UserStatus,
} from '../../models/user.models';
import { AdminUsersService } from '../../services/admin-users';
import { UserList } from './user-list';

const SELF: UserListItem = {
  id: 1,
  email: 'admin@erp.local',
  displayName: 'Головний адміністратор',
  role: UserRole.Admin,
  status: UserStatus.Active,
  createdAt: '2026-01-01T09:00:00Z',
};

const PENDING: UserListItem = {
  id: 2,
  email: 'pending@erp.local',
  displayName: 'Новий менеджер',
  role: UserRole.Manager,
  status: UserStatus.PendingApproval,
  createdAt: '2026-02-01T09:00:00Z',
};

const BLOCKED: UserListItem = {
  id: 3,
  email: 'blocked@erp.local',
  displayName: 'Заблокований комірник',
  role: UserRole.WarehouseWorker,
  status: UserStatus.Blocked,
  createdAt: '2026-03-01T09:00:00Z',
};

const ACTIVE: UserListItem = {
  id: 4,
  email: 'active@erp.local',
  displayName: 'Активний менеджер',
  role: UserRole.Manager,
  status: UserStatus.Active,
  createdAt: '2026-04-01T09:00:00Z',
};

function details(row: UserListItem): UserDetails {
  return {
    id: row.id,
    firstName: row.displayName,
    lastName: null,
    email: row.email,
    role: row.role,
    status: row.status,
    createdAt: row.createdAt,
  };
}

describe('UserList', () => {
  let component: UserList;
  let fixture: ComponentFixture<UserList>;
  let currentUser: WritableSignal<AuthUser | null>;

  let rows: UserListItem[] = [];
  let totalCount = 0;
  let loadFailure: Error | null = null;
  let loadCount = 0;
  let lastQuery: UserQuery | null = null;
  let activatedId: number | null = null;
  let blockedId: number | null = null;
  let unblockedId: number | null = null;
  let roleUpdate: { id: number; role: UserRole } | null = null;

  let stub: {
    getUsers: (query: UserQuery) => Observable<{
      items: UserListItem[];
      totalCount: number;
      page: number;
      pageSize: number;
    }>;
    activate: (id: number) => Observable<UserDetails>;
    block: (id: number) => Observable<UserDetails>;
    unblock: (id: number) => Observable<UserDetails>;
    updateRole: (id: number, role: UserRole) => Observable<UserDetails>;
  };

  beforeEach(async () => {
    rows = [SELF, PENDING, BLOCKED, ACTIVE];
    totalCount = rows.length;
    loadFailure = null;
    loadCount = 0;
    lastQuery = null;
    activatedId = null;
    blockedId = null;
    unblockedId = null;
    roleUpdate = null;

    stub = {
      getUsers: (query) => {
        loadCount += 1;
        lastQuery = query;
        return loadFailure
          ? throwError(() => loadFailure)
          : of({
              items: rows,
              totalCount,
              page: query.page ?? 1,
              pageSize: query.pageSize ?? 20,
            });
      },
      activate: (id) => {
        activatedId = id;
        return of(details(rows.find((row) => row.id === id) ?? SELF));
      },
      block: (id) => {
        blockedId = id;
        return of(details(rows.find((row) => row.id === id) ?? SELF));
      },
      unblock: (id) => {
        unblockedId = id;
        return of(details(rows.find((row) => row.id === id) ?? SELF));
      },
      updateRole: (id, role) => {
        roleUpdate = { id, role };
        return of(details(rows.find((row) => row.id === id) ?? SELF));
      },
    };

    currentUser = signal<AuthUser | null>({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'admin@erp.local',
      role: 'Admin',
    });

    await TestBed.configureTestingModule({
      imports: [UserList],
      providers: [
        { provide: AdminUsersService, useValue: stub },
        { provide: AuthService, useValue: { currentUser } },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(UserList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  function normalize(text: string): string {
    return text.replace(/\u00a0/g, ' ');
  }

  function change(value: string): Event {
    return { target: { value } } as unknown as Event;
  }

  it('loads and renders every account with Ukrainian labels', () => {
    expect(component.rows()).toHaveLength(4);

    const table = fixture.nativeElement.querySelector('#table-users') as HTMLElement;
    const text = normalize(table.textContent ?? '');
    expect(text).toContain('admin@erp.local');
    expect(text).toContain('Головний адміністратор');
    expect(text).toContain('Адміністратор');
    expect(text).toContain('Очікує підтвердження');
    expect(text).toContain('Заблокований');
    expect(text).toContain('Комірник');
    expect(text).toContain('Менеджер');
    expect(fixture.nativeElement.querySelector('#status-user-2')).not.toBeNull();
  });

  it('debounces the search before hitting the API', () => {
    vi.useFakeTimers();
    try {
      const before = loadCount;
      component.onSearchInput(change('admin'));
      expect(loadCount).toBe(before);

      vi.advanceTimersByTime(300);
      expect(loadCount).toBe(before + 1);
      expect(lastQuery?.search).toBe('admin');
    } finally {
      vi.useRealTimers();
    }
  });

  it('cancels a pending search when an instant control takes over', () => {
    vi.useFakeTimers();
    try {
      component.onSearchInput(change('admin'));
      const before = loadCount;

      component.onStatusChange(change('0'));
      expect(loadCount).toBe(before + 1);
      expect(lastQuery).toEqual({ search: 'admin', status: 0, role: null, page: 1, pageSize: 20 });

      vi.advanceTimersByTime(300);
      expect(loadCount).toBe(before + 1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('derives hasActiveFilters and resets every filter', () => {
    vi.useFakeTimers();
    try {
      expect(component.hasActiveFilters()).toBe(false);

      component.onSearchInput(change('admin'));
      expect(component.hasActiveFilters()).toBe(true);

      component.resetFilters();
      expect(component.search()).toBe('');
      expect(component.statusFilter()).toBeNull();
      expect(component.roleFilter()).toBeNull();
      expect(component.hasActiveFilters()).toBe(false);
      expect(lastQuery).toEqual({ search: null, status: null, role: null, page: 1, pageSize: 20 });
    } finally {
      vi.useRealTimers();
    }
  });

  it('shows the empty state when there are no accounts', () => {
    rows = [];
    totalCount = 0;
    component.load();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#empty-users')).not.toBeNull();
  });

  it('surfaces a load error', () => {
    loadFailure = new Error('boom');
    component.load();
    fixture.detectChanges();

    expect(
      (fixture.nativeElement.querySelector('#error-users') as HTMLElement).textContent,
    ).toContain('Не вдалося завантажити користувачів');
  });

  it('sends the status filter and resets to the first page', () => {
    component.page.set(2);

    component.onStatusChange(change(String(UserStatus.PendingApproval)));

    expect(lastQuery?.status).toBe(UserStatus.PendingApproval);
    expect(lastQuery?.page).toBe(1);
  });

  it('sends the role filter and resets to the first page', () => {
    component.page.set(2);

    component.onRoleFilterChange(change(String(UserRole.WarehouseWorker)));

    expect(lastQuery?.role).toBe(UserRole.WarehouseWorker);
    expect(lastQuery?.page).toBe(1);
  });

  it('pages through the list and reports the range', () => {
    totalCount = 45;
    component.load();
    fixture.detectChanges();

    expect(component.totalPages()).toBe(3);
    expect(component.rangeLabel()).toBe('1–20 з 45');

    component.nextPage();
    expect(component.page()).toBe(2);
    expect(lastQuery?.page).toBe(2);
    expect(component.rangeLabel()).toBe('21–40 з 45');

    component.previousPage();
    expect(component.page()).toBe(1);
  });

  it('activates a pending account and reloads the list', () => {
    const loadsBefore = loadCount;

    component.activate(PENDING);

    expect(activatedId).toBe(2);
    expect(loadCount).toBe(loadsBefore + 1);
  });

  it('blocks an active account only after confirmation', () => {
    component.askBlock(ACTIVE);
    fixture.detectChanges();
    expect(component.showBlockModal()).toBe(true);
    expect(fixture.nativeElement.querySelector('#modal-user-block')).not.toBeNull();

    component.confirmBlock();

    expect(blockedId).toBe(4);
    expect(component.showBlockModal()).toBe(false);
  });

  it('unblocks a blocked account directly', () => {
    component.unblock(BLOCKED);

    expect(unblockedId).toBe(3);
  });

  it('changes a role after choosing it in the modal', () => {
    component.openRole(ACTIVE);
    expect(component.selectedRole()).toBe(UserRole.Manager);

    component.onRoleSelect(change(String(UserRole.Admin)));
    component.confirmRole();

    expect(roleUpdate).toEqual({ id: 4, role: UserRole.Admin });
    expect(component.showRoleModal()).toBe(false);
  });

  it('does not call the API when the role is unchanged', () => {
    component.openRole(ACTIVE);
    component.confirmRole();

    expect(roleUpdate).toBeNull();
    expect(component.showRoleModal()).toBe(false);
  });

  it('locks the actions on the current admin row', () => {
    expect(fixture.nativeElement.querySelector('#btn-user-block-1')).toBeNull();
    expect(fixture.nativeElement.querySelector('#btn-user-role-1')).toBeNull();
    expect(fixture.nativeElement.querySelector('#self-user-1')).not.toBeNull();
  });
});
