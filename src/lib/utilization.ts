// Project utilization: which products each member works on each day, and the monthly days per product.
// Pure (no database, no Next.js), so every rule is unit-tested.
import { isWorkingDay, type WorkCalendar } from "./capacity";
import { addDays, toISODate } from "./dates";

/** Types of work on a product, in the order of the workbook's columns. */
export const WORK_TYPES = [
  { kind: "RND", label: "R&D" },
  { kind: "ADDON", label: "Add-On" },
  { kind: "SUPPORT", label: "Support" },
] as const;

/** Days that are not spent on a product (the workbook's "Misc." columns). */
export const MISC_KINDS = [
  { kind: "LEAVE", label: "Leaves" },
  { kind: "TRAINING", label: "Training" },
  { kind: "OTHER", label: "Other" },
] as const;

export type WorkKind = (typeof WORK_TYPES)[number]["kind"];
export type MiscKind = (typeof MISC_KINDS)[number]["kind"];
export type Selection = { productId: string; kind: WorkKind } | { productId: null; kind: MiscKind };

const WORK = new Set<string>(WORK_TYPES.map((w) => w.kind));
const MISC = new Set<string>(MISC_KINDS.map((m) => m.kind));

export const kindLabel = (kind: string) =>
  [...WORK_TYPES, ...MISC_KINDS].find((k) => k.kind === kind)?.label ?? kind;

/** How a selection travels in a form: "p:<productId>:RND" or "m:LEAVE". */
export function selectionValue(s: Selection): string {
  return s.productId ? `p:${s.productId}:${s.kind}` : `m:${s.kind}`;
}

/** Reads form values back into selections. Unknown products or kinds are refused; repeats count once. */
export function parseSelections(values: string[], knownProducts: ReadonlySet<string>): { ok: true; selections: Selection[] } | { ok: false; error: string } {
  const out = new Map<string, Selection>();
  for (const v of values) {
    const parts = v.split(":");
    if (parts[0] === "p" && parts.length === 3 && knownProducts.has(parts[1]) && WORK.has(parts[2])) {
      out.set(v, { productId: parts[1], kind: parts[2] as WorkKind });
    } else if (parts[0] === "m" && parts.length === 2 && MISC.has(parts[1])) {
      out.set(v, { productId: null, kind: parts[1] as MiscKind });
    } else {
      return { ok: false, error: "One of the selections is not a known product or type. Reload the page and try again." };
    }
  }
  return { ok: true, selections: [...out.values()] };
}

/** A member's day is split equally between that day's selections. */
export function shareOfDay(selectionsThatDay: number): number {
  return selectionsThatDay > 0 ? 1 / selectionsThatDay : 0;
}

export type MonthInfo = {
  /** First day of the month (UTC midnight) */
  start: Date;
  /** First day of the next month */
  end: Date;
  /** Calendar days in the month */
  monthlyDays: number;
  /** Days that are not working days in Settings (weekends) */
  daysOff: number;
  /** Public holidays that fall on a working weekday */
  holidays: number;
  /** monthlyDays − daysOff − holidays */
  workingDays: number;
  /** The working days themselves, as YYYY-MM-DD */
  workingDates: string[];
};

/** "2026-11" → the month's numbers. Returns null for anything that is not a month. */
export function monthInfo(month: string, cal: WorkCalendar): MonthInfo | null {
  const m = /^(\d{4})-(\d{2})$/.exec(month);
  if (!m) return null;
  const year = Number(m[1]);
  const mon = Number(m[2]);
  if (mon < 1 || mon > 12 || year < 2000 || year > 2100) return null;
  const start = new Date(Date.UTC(year, mon - 1, 1));
  const end = new Date(Date.UTC(year, mon, 1));
  let daysOff = 0;
  let holidays = 0;
  const workingDates: string[] = [];
  for (let d = start; d < end; d = addDays(d, 1)) {
    const weekday = cal.workingDays.includes(d.getUTCDay());
    if (!weekday) daysOff += 1;
    else if (cal.holidays.has(toISODate(d))) holidays += 1;
    else workingDates.push(toISODate(d));
  }
  const monthlyDays = Math.round((end.getTime() - start.getTime()) / 86_400_000);
  return { start, end, monthlyDays, daysOff, holidays, workingDays: workingDates.length, workingDates };
}

/** Only working days (Settings working days, not public holidays) can be recorded. */
export function canRecord(day: Date, cal: WorkCalendar): boolean {
  return isWorkingDay(day, cal);
}

export type UtilEntry = { memberId: string; date: Date; productId: string | null; kind: string };

export type MemberMonth = {
  memberId: string;
  /** Days per "<productId>|<kind>" for products, or "MISC|<kind>" */
  days: Record<string, number>;
  utilized: number;
  unutilized: number;
};

export const cellKey = (productId: string | null, kind: string) => `${productId ?? "MISC"}|${kind}`;

/**
 * Days per member, product and type of work for one month. Every recorded day counts once, split equally between
 * its selections. Un-utilized days are the month's working days not covered (never below zero).
 */
export function summarizeMonth(memberIds: string[], entries: UtilEntry[], workingDays: number): { rows: MemberMonth[]; totals: Record<string, number>; totalUtilized: number; totalUnutilized: number } {
  const perDay = new Map<string, UtilEntry[]>();
  for (const e of entries) {
    const k = `${e.memberId}|${toISODate(e.date)}`;
    const list = perDay.get(k);
    if (list) list.push(e);
    else perDay.set(k, [e]);
  }
  const byMember = new Map<string, Record<string, number>>(memberIds.map((id) => [id, {}]));
  for (const list of perDay.values()) {
    const days = byMember.get(list[0].memberId);
    if (!days) continue;
    const share = shareOfDay(list.length);
    for (const e of list) days[cellKey(e.productId, e.kind)] = (days[cellKey(e.productId, e.kind)] ?? 0) + share;
  }
  const round = (n: number) => Math.round(n * 100) / 100;
  const totals: Record<string, number> = {};
  let totalUtilized = 0;
  let totalUnutilized = 0;
  const rows = memberIds.map((memberId) => {
    const days = byMember.get(memberId)!;
    let utilized = 0;
    for (const [k, v] of Object.entries(days)) {
      utilized += v;
      totals[k] = (totals[k] ?? 0) + v;
      days[k] = round(v);
    }
    const unutilized = Math.max(0, workingDays - utilized);
    totalUtilized += utilized;
    totalUnutilized += unutilized;
    return { memberId, days, utilized: round(utilized), unutilized: round(unutilized) };
  });
  for (const k of Object.keys(totals)) totals[k] = round(totals[k]);
  return { rows, totals, totalUtilized: round(totalUtilized), totalUnutilized: round(totalUnutilized) };
}

/** Sheet order: by team (members with no team last), then by name. */
export function byTeamThenName(a: { team: string; name: string }, b: { team: string; name: string }): number {
  if (!a.team !== !b.team) return a.team ? -1 : 1;
  return a.team.localeCompare(b.team) || a.name.localeCompare(b.name);
}
