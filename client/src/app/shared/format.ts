// Date and number helpers, matching the previous version's formats.

export const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
export const WEEKDAYS_SHORT = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "2026-11-01" (or an ISO date-time) → "01 Nov 2026". Empty for nothing. */
export function formatDate(value: string | null | undefined): string {
  if (!value) return '';
  const [y, m, d] = value.slice(0, 10).split('-').map(Number);
  if (!y || !m || !d) return '';
  return `${String(d).padStart(2, '0')} ${MONTHS[m - 1]} ${y}`;
}

/** Weekday of a "YYYY-MM-DD" date (UTC, so the day never moves). */
export function weekday(value: string): string {
  return WEEKDAYS[new Date(`${value.slice(0, 10)}T00:00:00Z`).getUTCDay()];
}

/** Today on this computer's clock, "YYYY-MM-DD". */
export function localToday(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** "YYYY-MM-DD" plus n days. */
export function addDays(value: string, n: number): string {
  const d = new Date(`${value.slice(0, 10)}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}

/** Hours: "12.5h", "—" for nothing. */
export function fmtH(n: number | null | undefined): string {
  if (n == null) return '—';
  return `${Math.round(n * 10) / 10}h`;
}

/** A number with at most two decimals, empty for 0 or nothing. */
export function fmtDays(n: number | null | undefined): string {
  return n ? String(Math.round(n * 100) / 100) : '';
}
