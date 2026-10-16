import { compareValues, sortRows } from './sort';

describe('sort utils', () => {
  it('compares numbers numerically', () => {
    expect(compareValues(2, 10)).toBeLessThan(0);
    expect(compareValues(10, 2)).toBeGreaterThan(0);
    expect(compareValues(5, 5)).toBe(0);
  });

  it('orders SKU-style strings naturally', () => {
    expect(compareValues('SKU-2', 'SKU-10')).toBeLessThan(0);
    expect(compareValues('б', 'а')).toBeGreaterThan(0);
  });

  it('sinks null, undefined, and empty to the bottom', () => {
    expect(compareValues(null, 'а')).toBeGreaterThan(0);
    expect(compareValues('а', undefined)).toBeLessThan(0);
    expect(compareValues('', 'а')).toBeGreaterThan(0);
    expect(compareValues(null, null)).toBe(0);
  });

  it('sorts ISO dates chronologically as strings', () => {
    expect(compareValues('2026-10-12T10:00:00Z', '2026-10-13T10:00:00Z')).toBeLessThan(0);
  });

  it('sortRows returns a new array and never mutates the input', () => {
    const rows = [{ n: 2 }, { n: 1 }];
    const sorted = sortRows(rows, (r) => r.n, 'asc');

    expect(sorted.map((r) => r.n)).toEqual([1, 2]);
    expect(rows.map((r) => r.n)).toEqual([2, 1]);
    expect(sortRows(rows, (r) => r.n, 'desc').map((r) => r.n)).toEqual([2, 1]);
  });
});
