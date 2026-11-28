import { FormControl } from '@angular/forms';
import {
  formatCurrency,
  formatDate,
  formatDateOnly,
  formatDateTime,
  formatMoney,
  formatPhone,
  formatQuantity,
  maskPhoneInput,
  normalizePhoneDigits,
  validateUkrainianPhone,
} from './format';

// uk-UA grouping uses a non-breaking space — normalize before comparing.
function normalizeSpaces(value: string): string {
  return value.replace(/ /g, ' ');
}

describe('format utils', () => {
  it('formats money with thousand separators and hryvnia sign', () => {
    expect(normalizeSpaces(formatMoney(25999))).toBe('25 999 ₴');
    expect(normalizeSpaces(formatMoney(12999.5))).toBe('12 999,5 ₴');
    expect(normalizeSpaces(formatMoney(0))).toBe('0 ₴');
  });

  it('passes non-numeric money through', () => {
    expect(formatMoney('—')).toBe('—');
  });

  it('formats currency with thousand separators and currency code', () => {
    expect(normalizeSpaces(formatCurrency(12999.5, 'USD'))).toBe('12 999,50 USD');
    expect(normalizeSpaces(formatCurrency(25999, 'UAH'))).toBe('25 999,00 ₴');
    expect(normalizeSpaces(formatCurrency(100, 'EUR'))).toBe('100,00 EUR');
    expect(normalizeSpaces(formatCurrency(50, 'PLN'))).toBe('50,00 PLN');
  });

  it('passes non-numeric currency through', () => {
    expect(formatCurrency('—', 'USD')).toBe('—');
  });

  it('formats quantities grouped with up to three decimals', () => {
    expect(normalizeSpaces(formatQuantity(1200))).toBe('1 200');
    expect(normalizeSpaces(formatQuantity(12.5))).toBe('12,5');
    expect(normalizeSpaces(formatQuantity(0.125))).toBe('0,125');
    expect(normalizeSpaces(formatQuantity(0))).toBe('0');
  });

  it('passes non-numeric quantities through', () => {
    expect(formatQuantity('—')).toBe('—');
  });

  it('formats DateOnly strings as dd.MM.yyyy', () => {
    expect(formatDateOnly('2026-11-18')).toBe('18.11.2026');
    expect(formatDateOnly('2026-01-05')).toBe('05.01.2026');
  });

  it('anchors DateOnly to local midnight (no UTC day shift)', () => {
    // `new Date("2026-03-01")` is UTC midnight, i.e. 28.02 in negative offsets.
    expect(formatDateOnly('2026-03-01')).toBe('01.03.2026');
  });

  it('renders a placeholder for an empty DateOnly and passes junk through', () => {
    expect(formatDateOnly(null)).toBe('—');
    expect(formatDateOnly(undefined)).toBe('—');
    expect(formatDateOnly('')).toBe('—');
    expect(formatDateOnly('not-a-date')).toBe('not-a-date');
  });

  it('formats ISO timestamps as a local calendar date', () => {
    const iso = '2026-11-18T14:30:00Z';
    const date = new Date(iso);
    const pad = (part: number) => String(part).padStart(2, '0');
    expect(formatDate(iso)).toBe(
      `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()}`,
    );
  });

  it('renders a placeholder for an empty timestamp date and passes junk through', () => {
    expect(formatDate(null)).toBe('—');
    expect(formatDate(undefined)).toBe('—');
    expect(formatDate('')).toBe('—');
    expect(formatDate('not-a-date')).toBe('not-a-date');
  });

  it('formats ISO timestamps as dd.MM.yyyy, HH:mm in local time', () => {
    // Expected parts come from the same Date, so the assertion holds in any zone.
    const iso = '2026-11-18T14:30:00Z';
    const date = new Date(iso);
    const pad = (part: number) => String(part).padStart(2, '0');
    const expected =
      `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()}, ` +
      `${pad(date.getHours())}:${pad(date.getMinutes())}`;
    expect(formatDateTime(iso)).toBe(expected);
  });

  it('renders a placeholder for an empty timestamp and passes junk through', () => {
    expect(formatDateTime(null)).toBe('—');
    expect(formatDateTime(undefined)).toBe('—');
    expect(formatDateTime('')).toBe('—');
    expect(formatDateTime('not-a-date')).toBe('not-a-date');
  });

  it('normalizes every Ukrainian mobile notation to one mask', () => {
    const expected = '+38 (084) 342-23-12';
    for (const phone of [
      '0843422312',
      '+380843422312',
      '+38 (084) 342 23 12',
      '084 342-23-12',
    ]) {
      expect(formatPhone(phone)).toBe(expected);
    }
  });

  it('passes non-Ukrainian phones through untouched', () => {
    expect(formatPhone('+12125551234')).toBe('+12125551234');
    expect(formatPhone('—')).toBe('—');
  });

  it('builds the live mask progressively', () => {
    expect(maskPhoneInput('')).toBe('');
    expect(maskPhoneInput('084')).toBe('+38 (084');
    expect(maskPhoneInput('084342')).toBe('+38 (084) 342');
    expect(maskPhoneInput('08434223')).toBe('+38 (084) 342-23');
    expect(maskPhoneInput('0843422312')).toBe('+38 (084) 342-23-12');
    expect(maskPhoneInput('0843422312999')).toBe('+38 (084) 342-23-12');
  });

  it('normalizes pasted digits for the mask', () => {
    expect(normalizePhoneDigits('+380843422312')).toBe('0843422312');
    expect(maskPhoneInput(normalizePhoneDigits('+38 (084) 342 23 12'))).toBe(
      '+38 (084) 342-23-12',
    );
  });

  it('validates phone completeness separately from validity', () => {
    const check = (value: string) =>
      validateUkrainianPhone(new FormControl(value));
    expect(check('')).toBeNull();
    expect(check('+38 (084) 342-23')).toEqual({ phoneIncomplete: true });
    expect(check('234234')).toEqual({ phoneIncomplete: true });
    expect(check('+38 (454) 343-45-43')).toEqual({ phoneInvalid: true });
    expect(check('+38 (084) 342-23-12')).toBeNull();
  });
});
