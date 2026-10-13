import { formatMoney, formatPhone } from './format';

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
});
