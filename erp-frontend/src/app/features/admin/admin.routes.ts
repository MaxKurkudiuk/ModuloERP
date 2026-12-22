import { Routes } from '@angular/router';
import { MessagingList } from './pages/messaging-list/messaging-list';
import { OutboxList } from './pages/outbox-list/outbox-list';
import { UserList } from './pages/user-list/user-list';

// Mounted lazily under /admin by app.routes.ts; that route carries adminGuard.
export const ADMIN_ROUTES: Routes = [
  { path: '', redirectTo: 'users', pathMatch: 'full' },
  { path: 'users', title: 'Користувачі', component: UserList },
  { path: 'outbox', title: 'Черга повідомлень', component: OutboxList },
  // Stage 30 Крок 8: RabbitMQ queue/DLQ monitor (api/core/messaging/*).
  { path: 'messaging', title: 'Черги RabbitMQ', component: MessagingList },
];
