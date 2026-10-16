// Shared table sorting — the single comparator for all list pages
// (warehouses, orders, catalog). Null/empty always sink to the bottom,
// numbers compare numerically, everything else via Ukrainian locale
// (numeric:true keeps "SKU-2" < "SKU-10", ISO dates sort chronologically).
export type SortDirection = 'asc' | 'desc';

export function compareValues(a: unknown, b: unknown): number {
  const aEmpty = a === null || a === undefined || a === '';
  const bEmpty = b === null || b === undefined || b === '';
  if (aEmpty && bEmpty) {
    return 0;
  }
  if (aEmpty) {
    return 1;
  }
  if (bEmpty) {
    return -1;
  }
  if (typeof a === 'number' && typeof b === 'number') {
    return a - b;
  }
  return String(a).localeCompare(String(b), 'uk', { numeric: true });
}

// Non-mutating sort: returns a new array, `rows` untouched.
export function sortRows<T>(
  rows: readonly T[],
  pick: (row: T) => unknown,
  dir: SortDirection,
): T[] {
  const factor = dir === 'asc' ? 1 : -1;
  return [...rows].sort((x, y) => compareValues(pick(x), pick(y)) * factor);
}
