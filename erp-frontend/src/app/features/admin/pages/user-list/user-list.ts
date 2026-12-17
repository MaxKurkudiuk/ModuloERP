import {
  ChangeDetectionStrategy,
  Component,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiModal } from '../../../../shared/components/ui-modal/ui-modal';
import { formatDateTime } from '../../../../shared/utils/format';
import { createDebouncer } from '../../../../shared/utils/debounce';
import {
  UserListItem,
  UserRole,
  UserStatus,
} from '../../models/user.models';
import { AdminUsersService } from '../../services/admin-users';
import {
  USER_ROLES,
  USER_STATUSES,
  userRoleBadgeClass,
  userRoleLabel,
  userStatusBadgeClass,
  userStatusLabel,
} from '../../utils/user-labels';

// Admin user table (Stage 25.4): server-side search/filter/paging, activation of
// pending accounts, blocking/unblocking and role changes. The backend rejects
// these actions on the caller's own account, so the row disables them too.
@Component({
  selector: 'app-user-list',
  imports: [UiButton, UiModal],
  templateUrl: './user-list.html',
  styleUrl: './user-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserList implements OnInit, OnDestroy {
  private readonly users = inject(AdminUsersService);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);

  readonly roles = USER_ROLES;
  readonly statuses = USER_STATUSES;

  readonly rows = signal<UserListItem[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return '';
    }
    const from = (this.page() - 1) * this.pageSize + 1;
    const to = Math.min(this.page() * this.pageSize, total);
    return `${from}–${to} з ${total}`;
  });

  readonly search = signal('');
  readonly statusFilter = signal<UserStatus | null>(null);
  readonly roleFilter = signal<UserRole | null>(null);

  // True when at least one filter deviates from its empty preset; drives the
  // reset button's muted (disabled) vs armed (enabled) styling in the template.
  readonly hasActiveFilters = computed(
    () =>
      this.search().trim() !== '' ||
      this.statusFilter() !== null ||
      this.roleFilter() !== null,
  );

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  // Id of the row whose request is in flight; disables that row's actions only.
  readonly actingId = signal<number | null>(null);

  readonly blockTarget = signal<UserListItem | null>(null);
  readonly showBlockModal = signal(false);

  readonly roleTarget = signal<UserListItem | null>(null);
  readonly showRoleModal = signal(false);
  readonly selectedRole = signal<UserRole | null>(null);

  readonly currentEmail = computed(
    () => this.auth.currentUser()?.email.toLowerCase() ?? '',
  );

  // The toolbar applies every filter change at once; the text search is a
  // server-side query, so keystrokes are batched into a single request. The
  // window is cancelled when an instant control (select, reset) takes over,
  // so no stale request lands after it.
  private readonly searchDebouncer = createDebouncer(() => this.applyFilters(), 300);

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.searchDebouncer.cancel();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.users
      .getUsers({
        search: this.search().trim() || null,
        status: this.statusFilter(),
        role: this.roleFilter(),
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (paged) => {
          this.rows.set(paged.items);
          this.totalCount.set(paged.totalCount);
          this.isLoading.set(false);
        },
        error: () => {
          this.loadError.set('Не вдалося завантажити користувачів.');
          this.isLoading.set(false);
        },
      });
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  resetFilters(): void {
    this.searchDebouncer.cancel();
    this.search.set('');
    this.statusFilter.set(null);
    this.roleFilter.set(null);
    this.applyFilters();
  }

  onSearchInput(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
    this.searchDebouncer.schedule();
  }

  onStatusChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.searchDebouncer.cancel();
    this.statusFilter.set(value === '' ? null : (Number(value) as UserStatus));
    this.applyFilters();
  }

  onRoleFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.searchDebouncer.cancel();
    this.roleFilter.set(value === '' ? null : (Number(value) as UserRole));
    this.applyFilters();
  }

  previousPage(): void {
    if (this.page() <= 1) {
      return;
    }
    this.page.update((page) => page - 1);
    this.load();
  }

  nextPage(): void {
    if (this.page() >= this.totalPages()) {
      return;
    }
    this.page.update((page) => page + 1);
    this.load();
  }

  activate(row: UserListItem): void {
    if (this.actingId() !== null) {
      return;
    }
    this.actingId.set(row.id);
    this.users.activate(row.id).subscribe({
      next: () => {
        this.actingId.set(null);
        this.toasts.show('Користувача активовано.');
        this.load();
      },
      error: (err: unknown) => {
        this.actingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося активувати користувача.'));
      },
    });
  }

  askBlock(row: UserListItem): void {
    this.blockTarget.set(row);
    this.showBlockModal.set(true);
  }

  confirmBlock(): void {
    const target = this.blockTarget();
    if (target === null || this.actingId() !== null) {
      return;
    }
    this.actingId.set(target.id);
    this.showBlockModal.set(false);
    this.users.block(target.id).subscribe({
      next: () => {
        this.actingId.set(null);
        this.toasts.show('Користувача заблоковано.');
        this.load();
      },
      error: (err: unknown) => {
        this.actingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося заблокувати користувача.'));
      },
    });
  }

  unblock(row: UserListItem): void {
    if (this.actingId() !== null) {
      return;
    }
    this.actingId.set(row.id);
    this.users.unblock(row.id).subscribe({
      next: () => {
        this.actingId.set(null);
        this.toasts.show('Користувача розблоковано.');
        this.load();
      },
      error: (err: unknown) => {
        this.actingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося розблокувати користувача.'));
      },
    });
  }

  openRole(row: UserListItem): void {
    this.roleTarget.set(row);
    this.selectedRole.set(row.role);
    this.showRoleModal.set(true);
  }

  onRoleSelect(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.selectedRole.set(value === '' ? null : (Number(value) as UserRole));
  }

  confirmRole(): void {
    const target = this.roleTarget();
    const role = this.selectedRole();
    if (target === null || role === null) {
      return;
    }
    if (role === target.role) {
      this.showRoleModal.set(false);
      return;
    }
    if (this.actingId() !== null) {
      return;
    }

    this.actingId.set(target.id);
    this.showRoleModal.set(false);
    this.users.updateRole(target.id, role).subscribe({
      next: () => {
        this.actingId.set(null);
        this.toasts.show(`Роль змінено на «${userRoleLabel(role)}».`);
        this.load();
      },
      error: (err: unknown) => {
        this.actingId.set(null);
        this.toasts.show(readErrorMessage(err, 'Не вдалося змінити роль.'));
      },
    });
  }

  isSelf(row: UserListItem): boolean {
    return row.email.toLowerCase() === this.currentEmail();
  }

  isActive(row: UserListItem): boolean {
    return row.status === UserStatus.Active;
  }

  isPending(row: UserListItem): boolean {
    return row.status === UserStatus.PendingApproval;
  }

  statusLabel(status: UserStatus): string {
    return userStatusLabel(status);
  }

  statusBadge(status: UserStatus): string {
    return userStatusBadgeClass(status);
  }

  roleLabel(role: UserRole): string {
    return userRoleLabel(role);
  }

  roleBadge(role: UserRole): string {
    return userRoleBadgeClass(role);
  }

  dateTime(value: string | null): string {
    return formatDateTime(value);
  }
}
