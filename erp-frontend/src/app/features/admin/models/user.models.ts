// Admin user-management models (Stage 25). Mirror the DTOs in
// ERP.Core/DTOs/UserAdminDtos.cs. The API serializes them to camelCase and has
// no JsonStringEnumConverter, so both enums arrive as numbers.

// Mirrors UserRole. 0 = Admin, 1 = Manager, 2 = WarehouseWorker.
export enum UserRole {
  Admin = 0,
  Manager = 1,
  WarehouseWorker = 2,
}

// Mirrors UserStatus. Blocked was added in Stage 25.1; login rejects it with 403.
export enum UserStatus {
  Active = 0,
  PendingApproval = 1,
  Blocked = 2,
}

// Row of GET /api/users (UserListDto). DisplayName falls back to the email for
// legacy accounts that never stored a name.
export interface UserListItem {
  id: number;
  email: string;
  displayName: string;
  role: UserRole;
  status: UserStatus;
  createdAt: string;
}

// Result of every mutation (UserDetailsDto). The list reloads after a write, so
// only its presence matters here.
export interface UserDetails {
  id: number;
  firstName: string | null;
  lastName: string | null;
  email: string;
  role: UserRole;
  status: UserStatus;
  createdAt: string;
}

// Query string of GET /api/users; null filters mean "no filter".
export interface UserQuery {
  search?: string | null;
  status?: UserStatus | null;
  role?: UserRole | null;
  page?: number;
  pageSize?: number;
}

// Body of PATCH /api/users/{id}/role (UpdateUserRoleDto).
export interface UpdateUserRoleRequest {
  role: UserRole;
}

// Mirrors PagedResult<T> — the shared envelope of every paged endpoint.
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}
