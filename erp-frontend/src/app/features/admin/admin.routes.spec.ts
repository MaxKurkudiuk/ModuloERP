import { ADMIN_ROUTES } from './admin.routes';

// Locks the /admin route table; the outbox page is added in Stage 25 Step 6.
describe('ADMIN_ROUTES', () => {
  function route(path: string) {
    return ADMIN_ROUTES.find((r) => r.path === path);
  }

  it('mounts the user list under /admin/users', () => {
    const users = route('users');
    expect(users).toBeDefined();
    expect(users?.title).toBe('Користувачі');
    expect(users?.component).toBeDefined();
  });

  it('mounts the outbox page under /admin/outbox', () => {
    const outbox = route('outbox');
    expect(outbox).toBeDefined();
    expect(outbox?.title).toBe('Черга повідомлень');
    expect(outbox?.component).toBeDefined();
  });

  it('redirects /admin to the user list', () => {
    const empty = route('');
    expect(empty?.redirectTo).toBe('users');
    expect(empty?.pathMatch).toBe('full');
  });
});
