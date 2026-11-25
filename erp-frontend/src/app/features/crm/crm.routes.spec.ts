import { CRM_ROUTES } from './crm.routes';

// Locks the route table before Stages 21.7–21.8 fill the page bodies in.
describe('CRM_ROUTES', () => {
  function route(path: string) {
    return CRM_ROUTES.find((r) => r.path === path);
  }

  it('mounts every page under its planned path', () => {
    const expected: Array<[string, string]> = [
      ['', 'Клієнти'],
      ['discounts', 'Правила знижок'],
      [':id', 'Картка клієнта'],
    ];

    for (const [path, title] of expected) {
      const r = route(path);
      expect(r, `missing route ${path}`).toBeDefined();
      expect(r?.title).toBe(title);
      expect(r?.component).toBeDefined();
    }
  });

  it('declares the discounts page before the :id card', () => {
    const paths = CRM_ROUTES.map((r) => r.path);
    expect(paths.indexOf('discounts')).toBeLessThan(paths.indexOf(':id'));
  });
});
