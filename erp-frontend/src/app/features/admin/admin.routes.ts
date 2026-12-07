import { Routes } from '@angular/router';
import { UserList } from './pages/user-list/user-list';

// Mounted lazily under /admin by app.routes.ts. The Admin-only guard is added
// in Stage 25 Step 5; until then the API rejects non-admins with 403.
export const ADMIN_ROUTES: Routes = [
  { path: '', redirectTo: 'users', pathMatch: 'full' },
  { path: 'users', title: 'Користувачі', component: UserList },
];
