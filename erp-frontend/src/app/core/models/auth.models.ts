// Auth DTOs shared by AuthService and the auth pages. camelCase to match the
// ASP.NET Core JSON serialization of AuthResponseDto, RegisterRequestDto and
// RegisterResponseDto.

export interface AuthUser {
  token: string;
  firstName: string | null;
  lastName: string | null;
  email: string;
  role: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

// Role is numeric: 0 = Admin, 1 = Manager, 2 = WarehouseWorker
// (ERP.API has no JsonStringEnumConverter).
export interface RegisterRequest {
  firstName: string;
  lastName: string;
  email: string;
  password: string;
  role: number;
}

// Successful self-registration returns no token: the account is pending
// administrator approval (Stage 18.5). Username was removed in Stage 18.6.
export interface RegisterResult {
  firstName: string;
  lastName: string;
  email: string;
  role: string;
  status: string;
}
