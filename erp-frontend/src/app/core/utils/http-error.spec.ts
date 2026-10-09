import { describe, expect, it } from 'vitest';

import { isHttpError } from './http-error';

describe('isHttpError', () => {
  it('matches the given status', () => {
    expect(isHttpError({ status: 401 }, 401)).toBe(true);
  });

  it('rejects a different status', () => {
    expect(isHttpError({ status: 401 }, 409)).toBe(false);
  });

  it('handles non-error values', () => {
    expect(isHttpError(null, 401)).toBe(false);
    expect(isHttpError(undefined, 401)).toBe(false);
    expect(isHttpError('Unauthorized', 401)).toBe(false);
    expect(isHttpError({}, 401)).toBe(false);
  });
});
