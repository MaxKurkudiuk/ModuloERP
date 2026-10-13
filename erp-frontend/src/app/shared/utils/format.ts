// Shared presentation formatters — the single design code for money and
// phone numbers across the app (order list, order builder, …).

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
