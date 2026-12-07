// Ukrainian labels and badge variants for the admin user enums. The backend
// sends both enums as numbers, so every page maps them through these helpers
// instead of hard-coding strings in templates.

import { UserRole, UserStatus } from '../models/user.models';

// Dropdown order matches the backend enum declarations.
export const USER_ROLES: readonly UserRole[] = [
  UserRole.Admin,
  UserRole.Manager,
  UserRole.WarehouseWorker,
];

export const USER_STATUSES: readonly UserStatus[] = [
  UserStatus.Active,
  UserStatus.PendingApproval,
  UserStatus.Blocked,
];

export function userRoleLabel(role: UserRole): string {
  switch (role) {
    case UserRole.Admin:
      return 'Адміністратор';
    case UserRole.Manager:
      return 'Менеджер';
    case UserRole.WarehouseWorker:
      return 'Комірник';
    default:
      return '—';
  }
}

export function userRoleBadgeClass(role: UserRole): string {
  switch (role) {
    case UserRole.Admin:
      return 'erp-badge--purple';
    case UserRole.Manager:
      return 'erp-badge--info';
    case UserRole.WarehouseWorker:
      return 'erp-badge--neutral';
    default:
      return 'erp-badge--neutral';
  }
}

export function userStatusLabel(status: UserStatus): string {
  switch (status) {
    case UserStatus.Active:
      return 'Активний';
    case UserStatus.PendingApproval:
      return 'Очікує підтвердження';
    case UserStatus.Blocked:
      return 'Заблокований';
    default:
      return '—';
  }
}

export function userStatusBadgeClass(status: UserStatus): string {
  switch (status) {
    case UserStatus.Active:
      return 'erp-badge--success';
    case UserStatus.PendingApproval:
      return 'erp-badge--warning';
    case UserStatus.Blocked:
      return 'erp-badge--danger';
    default:
      return 'erp-badge--neutral';
  }
}
