// Shared presentation formatters — the single design code for money,
// quantities and phone numbers across the app (order list, order builder, …).
import type { AbstractControl, ValidationErrors } from '@angular/forms';

const UAH_FORMAT = new Intl.NumberFormat('uk-UA', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 2,
});

// 25999 → "25 999 ₴", 12999.5 → "12 999,5 ₴".
export function formatMoney(value: number | string): string {
  const amount = Number(value);
  if (!isFinite(amount)) {
    return String(value);
  }
  return `${UAH_FORMAT.format(amount)} ₴`;
}

const QUANTITY_FORMAT = new Intl.NumberFormat('uk-UA', {
  maximumFractionDigits: 3,
});

// 1200 → "1 200", 12.5 → "12,5", 0.125 → "0,125".
// Quantities are grouped but never padded, so whole numbers stay clean.
export function formatQuantity(value: number | string): string {
  const amount = Number(value);
  if (!isFinite(amount)) {
    return String(value);
  }
  return QUANTITY_FORMAT.format(amount);
}

// 12999.5 USD → "12 999,50 USD", 100 EUR → "100,00 EUR".
export function formatCurrency(value: number | string, currency: string): string {
  const amount = Number(value);
  if (!isFinite(amount)) {
    return String(value);
  }
  const fmt = new Intl.NumberFormat('uk-UA', {
    style: 'currency',
    currency: currency.toUpperCase(),
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
  return fmt.format(amount);
}

// DateOnly values arrive as "yyyy-MM-dd" (no time, no zone). Parsing them with
// `new Date(value)` treats them as UTC midnight, which renders as the previous
// day west of Greenwich — so anchor them to local midnight instead.
// 2026-11-18 → "18.11.2026"; null/empty → "—".
export function formatDateOnly(value: string | null | undefined): string {
  if (value == null || value === '') {
    return '—';
  }
  const date = new Date(`${value}T00:00:00`);
  if (isNaN(date.getTime())) {
    return value;
  }
  const day = String(date.getDate()).padStart(2, '0');
  const month = String(date.getMonth() + 1).padStart(2, '0');
  return `${day}.${month}.${date.getFullYear()}`;
}

// Timestamps rendered as a local calendar date (no time). Used where the day is
// what matters — discount rule periods — so "valid to 18.11" keeps its day
// regardless of the browser's zone.
// "2026-11-18T14:30:00Z" → "18.11.2026"; null/empty → "—".
export function formatDate(value: string | null | undefined): string {
  if (value == null || value === '') {
    return '—';
  }
  const date = new Date(value);
  if (isNaN(date.getTime())) {
    return value;
  }
  const day = String(date.getDate()).padStart(2, '0');
  const month = String(date.getMonth() + 1).padStart(2, '0');
  return `${day}.${month}.${date.getFullYear()}`;
}

// Timestamps arrive as ISO strings with a zone ("2026-11-18T14:30:00Z") and are
// rendered in the browser's local time, unlike DateOnly above.
// "2026-11-18T14:30:00Z" → "18.11.2026, 16:30" (Kyiv); null/empty → "—".
export function formatDateTime(value: string | null | undefined): string {
  if (value == null || value === '') {
    return '—';
  }
  const date = new Date(value);
  if (isNaN(date.getTime())) {
    return value;
  }
  const pad = (part: number) => String(part).padStart(2, '0');
  const day = pad(date.getDate());
  const month = pad(date.getMonth() + 1);
  const hours = pad(date.getHours());
  const minutes = pad(date.getMinutes());
  return `${day}.${month}.${date.getFullYear()}, ${hours}:${minutes}`;
}

// Normalizes any Ukrainian mobile notation to "+38 (0XX) XXX-XX-XX".
// Accepts "0843422312", "+380843422312", "+38 (084) 342 23 12", "084 342-23-12".
// Anything that is not a 10-digit local number (after 380→0 reduction)
// passes through untouched.
export function formatPhone(phone: string): string {
  const digits = phone.replace(/\D/g, '');
  const local =
    digits.length === 12 && digits.startsWith('380') ? `0${digits.slice(3)}` : digits;
  if (/^0\d{9}$/.test(local)) {
    return `+38 (${local.slice(0, 3)}) ${local.slice(3, 6)}-${local.slice(6, 8)}-${local.slice(8, 10)}`;
  }
  return phone;
}

// Complete Ukrainian mobile mask — the single source of truth for the
// phone field: "+38 (084) 342-23-12".
export const PHONE_MASK_PATTERN = /^\+38 \(0\d{2}\) \d{3}-\d{2}-\d{2}$/;

// Reactive-forms validator for the phone field. Distinguishes "too short"
// from "complete but not a Ukrainian mobile", so the UI can show
// "incomplete" vs "invalid" messages instead of one generic text.
// Empty values pass (Validators.required owns that case).
export function validateUkrainianPhone(
  control: AbstractControl,
): ValidationErrors | null {
  const raw = (control.value ?? '') as string;
  if (raw.trim() === '') {
    return null;
  }
  const digits = normalizePhoneDigits(raw);
  if (digits.length < 10) {
    return { phoneIncomplete: true };
  }
  return PHONE_MASK_PATTERN.test(maskPhoneInput(digits)) ? null : { phoneInvalid: true };
}

// Digits for the live mask: strips separators, reduces pasted "+380..."
// to the local "0..." form, caps at 10 digits.
// A leading "38" can only be the country code (local mobiles start with 0),
// so it is stripped at any length — this keeps partially typed "+38 (084…"
// stable instead of devouring the prefix as typed digits.
export function normalizePhoneDigits(value: string): string {
  let digits = value.replace(/\D/g, '');
  if (digits.startsWith('38') && digits.length > 2) {
    digits = digits.slice(2);
  } else if (digits.length > 10) {
    digits = digits.slice(-10);
  }
  return digits;
}

// Progressive live mask: "084" → "+38 (084", "084342" → "+38 (084) 342", …
// Empty in → empty out (the placeholder shows the template instead).
export function maskPhoneInput(digits: string): string {
  const d = digits.slice(0, 10);
  if (d === '') {
    return '';
  }
  let out = `+38 (${d.slice(0, 3)}`;
  if (d.length > 3) {
    out += `) ${d.slice(3, 6)}`;
  }
  if (d.length > 6) {
    out += `-${d.slice(6, 8)}`;
  }
  if (d.length > 8) {
    out += `-${d.slice(8, 10)}`;
  }
  return out;
}
