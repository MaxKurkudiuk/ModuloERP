import { PURCHASING_ROUTES } from './purchasing.routes';

// Locks the route table before Stages 20.7–20.9 fill the pages in.
describe('PURCHASING_ROUTES', () => {
  function route(path: string) {
    return PURCHASING_ROUTES.find((r) => r.path === path);
  }

  it('redirects /purchasing to the order list', () => {
    const root = route('');
    expect(root?.redirectTo).toBe('orders');
    expect(root?.pathMatch).toBe('full');
  });

  it('mounts every page under its planned path', () => {
    const expected: Array<[string, string]> = [
      ['orders', 'Замовлення на закупівлю'],
      ['orders/create', 'Нове замовлення на закупівлю'],
      ['orders/:id/edit', 'Редагування замовлення на закупівлю'],
      ['suppliers', 'Постачальники'],
      ['suppliers/:id', 'Постачальник'],
      ['reorder', 'Поповнення запасів'],
    ];

    for (const [path, title] of expected) {
      const r = route(path);
      expect(r, `missing route ${path}`).toBeDefined();
      expect(r?.title).toBe(title);
      expect(r?.component).toBeDefined();
    }
  });

  it('declares orders/create before the orders list', () => {
    const paths = PURCHASING_ROUTES.map((r) => r.path);
    expect(paths.indexOf('orders/create')).toBeLessThan(paths.indexOf('orders'));
  });

  it('declares the draft editor before the orders list', () => {
    const paths = PURCHASING_ROUTES.map((r) => r.path);
    expect(paths.indexOf('orders/:id/edit')).toBeLessThan(paths.indexOf('orders'));
  });
});
