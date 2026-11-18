import { describe, expect, it } from 'vitest';

import { isHttpError, readErrorMessage } from './http-error';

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

describe('readErrorMessage', () => {
  it('prefers a plain-text body', () => {
    expect(readErrorMessage({ error: 'Постачальника не знайдено.' }, 'fallback')).toBe(
      'Постачальника не знайдено.',
    );
  });

  it('reads the first ValidationProblemDetails entry', () => {
    const err = {
      error: {
        errors: {
          Code: ['Код обовʼязковий.'],
          Name: ['Назва обовʼязкова.'],
        },
      },
    };
    expect(readErrorMessage(err, 'fallback')).toBe('Код обовʼязковий.');
  });

  it('falls back to detail, then title', () => {
    expect(readErrorMessage({ error: { detail: 'Деталі' } }, 'fallback')).toBe('Деталі');
    expect(readErrorMessage({ error: { title: 'Заголовок' } }, 'fallback')).toBe('Заголовок');
  });

  it('uses the caller message when nothing readable is present', () => {
    expect(readErrorMessage(null, 'Не вдалося.')).toBe('Не вдалося.');
    expect(readErrorMessage({}, 'Не вдалося.')).toBe('Не вдалося.');
    expect(readErrorMessage({ error: '' }, 'Не вдалося.')).toBe('Не вдалося.');
    expect(readErrorMessage({ error: { errors: {} } }, 'Не вдалося.')).toBe('Не вдалося.');
  });
});
