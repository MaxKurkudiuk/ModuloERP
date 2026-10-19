// Mirrors ProfileDto (GET /api/profile/me). Role is the numeric UserRole enum:
// 0 = Admin, 1 = Manager, 2 = WarehouseWorker. Names are null for accounts
// created before Stage 17.
export interface Profile {
  email: string;
  username: string;
  firstName: string | null;
  lastName: string | null;
  role: number;
  createdAt: string;
}

// Mirrors ChangePasswordDto (POST /api/profile/change-password).
export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
  confirmNewPassword: string;
}

// Mirrors UpdateProfileDto (PUT /api/profile/update-info). Blank names are sent
// as null so the backend stores them consistently.
export interface UpdateProfileRequest {
  username: string;
  firstName: string | null;
  lastName: string | null;
  email: string;
  // Only sent when the email changes (Stage 18.4).
  currentPassword?: string | null;
}
