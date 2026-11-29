import "server-only";
import { db } from "./db";
import { getWorkCalendar } from "./settings";
import { byTeamThenName, monthInfo, summarizeMonth, type MonthInfo, type MemberMonth } from "./utilization";

export type UtilMember = { id: string; name: string; employeeCode: string; company: string; team: string; hiringDate: Date | null; squads: string[] };
export type UtilProduct = { id: string; name: string; active: boolean };

export type UtilizationMonth = {
  month: string;
  info: MonthInfo;
  members: UtilMember[];
  /** Active products, plus switched-off products that have days in this month, in sheet order */
  products: UtilProduct[];
  rows: MemberMonth[];
  totals: Record<string, number>;
  totalUtilized: number;
  totalUnutilized: number;
};

/**
 * One month of utilization. Members: the active members of the squad (or of every squad), plus anyone else who has
 * days recorded in the month (for example a member made inactive after it).
 */
export async function loadUtilizationMonth(month: string, squadId?: string): Promise<UtilizationMonth | null> {
  const cal = await getWorkCalendar();
  const info = monthInfo(month, cal);
  if (!info) return null;
  const inSquad = squadId ? { memberships: { some: { squadId } } } : {};
  const [entries, products, listed] = await Promise.all([
    db.utilizationEntry.findMany({
      where: { date: { gte: info.start, lt: info.end }, ...(squadId ? { member: inSquad } : {}) },
      select: { memberId: true, date: true, productId: true, kind: true },
    }),
    db.product.findMany({ orderBy: [{ sortOrder: "asc" }, { name: "asc" }], select: { id: true, name: true, active: true } }),
    db.member.findMany({ where: { active: true, ...inSquad }, select: { id: true } }),
  ]);
  const ids = [...new Set([...listed.map((m) => m.id), ...entries.map((e) => e.memberId)])];
  const memberRows = await db.member.findMany({
    where: { id: { in: ids } },
    orderBy: [{ team: "asc" }, { name: "asc" }],
    select: {
      id: true, name: true, employeeCode: true, company: true, team: true, hiringDate: true,
      memberships: { select: { squad: { select: { name: true } } }, orderBy: { squad: { name: "asc" } } },
    },
  });
  const members: UtilMember[] = memberRows.map((m) => ({ ...m, squads: m.memberships.map((x) => x.squad.name) })).sort(byTeamThenName);
  const used = new Set(entries.map((e) => e.productId).filter(Boolean));
  const summary = summarizeMonth(members.map((m) => m.id), entries, info.workingDays);
  return { month, info, members, products: products.filter((p) => p.active || used.has(p.id)), ...summary };
}
