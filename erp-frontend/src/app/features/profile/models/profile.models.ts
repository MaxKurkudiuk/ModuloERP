// Mirrors ProfileDto (GET /api/profile/me). Role is the numeric UserRole enum:
// 0 = Admin, 1 = Manager, 2 = WarehouseWorker. Names are null for legacy
// accounts created before Stage 17; Username no longer exists (Stage 18.6).
export interface Profile {
  email: string;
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

// Mirrors UpdateProfileDto (PUT /api/profile/update-info). Names are required
// from Stage 18.6 because they are the only display identity.
export interface UpdateProfileRequest {
  firstName: string;
  lastName: string;
  email: string;
  // Only sent when the email changes (Stage 18.4).
  currentPassword?: string | null;
}
