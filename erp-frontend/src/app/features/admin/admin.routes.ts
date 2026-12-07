import { Routes } from '@angular/router';
import { OutboxList } from './pages/outbox-list/outbox-list';
import { UserList } from './pages/user-list/user-list';

// Mounted lazily under /admin by app.routes.ts; that route carries adminGuard.
export const ADMIN_ROUTES: Routes = [
  { path: '', redirectTo: 'users', pathMatch: 'full' },
  { path: 'users', title: 'Користувачі', component: UserList },
  { path: 'outbox', title: 'Черга повідомлень', component: OutboxList },
];
