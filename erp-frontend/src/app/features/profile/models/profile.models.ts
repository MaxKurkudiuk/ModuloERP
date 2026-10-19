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
