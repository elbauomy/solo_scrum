import Link from "next/link";
import { requirePageAccess } from "@/lib/auth";
import { db } from "@/lib/db";
import { getWorkCalendar } from "@/lib/settings";
import { addDays, formatDate, toISODate, todayUTC, WEEKDAYS } from "@/lib/dates";
import { dateParam, selectCls, applyCls, toQuery } from "@/lib/filters";
import { byTeamThenName, canRecord, selectionValue, type Selection } from "@/lib/utilization";
import { LocalDateDefault } from "@/components/standup-form";
import { UtilizationDayForm, type DayValues } from "@/components/utilization-day-form";
import { UtilizationTabs } from "@/components/utilization-tabs";
import { Card, Empty, PageHeader } from "@/components/ui";

type Q = { date?: string; squad?: string };

const valueOf = (e: { productId: string | null; kind: string }) => selectionValue(e as Selection);

export default async function UtilizationPage({ searchParams }: PageProps<"/utilization">) {
  const me = await requirePageAccess("utilization.view");
  const f = (await searchParams) as Q;
  const date = dateParam(f.date) ?? todayUTC();
  const [squads, cal, members] = await Promise.all([
    db.squad.findMany({ orderBy: { name: "asc" }, select: { id: true, name: true } }),
    getWorkCalendar(),
    db.member.findMany({
      where: { active: true, ...(f.squad ? { memberships: { some: { squadId: f.squad } } } : {}) },
      orderBy: [{ team: "asc" }, { name: "asc" }],
      select: { id: true, name: true, team: true, memberships: { select: { squad: { select: { name: true } } }, orderBy: { squad: { name: "asc" } } } },
    }),
  ]);
  members.sort(byTeamThenName);
  const ids = members.map((m) => m.id);
  const working = canRecord(date, cal);
  // The day's selections, and each member's last recorded day before it (for "Same as previous day").
  const [saved, earlier, products] = await Promise.all([
    db.utilizationEntry.findMany({ where: { date, memberId: { in: ids } }, select: { memberId: true, productId: true, kind: true } }),
    db.utilizationEntry.findMany({
      where: { memberId: { in: ids }, date: { lt: date, gte: addDays(date, -45) } },
      select: { memberId: true, productId: true, kind: true, date: true, product: { select: { active: true } } },
      orderBy: { date: "desc" },
    }),
    db.product.findMany({ orderBy: [{ sortOrder: "asc" }, { name: "asc" }], select: { id: true, name: true, active: true } }),
  ]);
  const initial: DayValues = {};
  for (const e of saved) (initial[e.memberId] ??= []).push(valueOf(e));
  const previous: Record<string, { label: string; values: string[] }> = {};
  const lastDate = new Map<string, number>();
  for (const e of earlier) {
    const t = e.date.getTime();
    if (!lastDate.has(e.memberId)) lastDate.set(e.memberId, t);
    if (lastDate.get(e.memberId) !== t || (e.product && !e.product.active)) continue;
    const p = (previous[e.memberId] ??= { label: `${WEEKDAYS[e.date.getUTCDay()]} ${formatDate(e.date).slice(0, 6)}`, values: [] });
    p.values.push(valueOf(e));
  }
  for (const [k, v] of Object.entries(previous)) if (v.values.length === 0) delete previous[k];
  // Switched-off products stay listed for a day that already uses them.
  const usedToday = new Set(saved.map((e) => e.productId));
  const shown = products.filter((p) => p.active || usedToday.has(p.id));

  // Previous and next working days, for quick stepping.
  const step = (dir: 1 | -1) => {
    let d = addDays(date, dir);
    for (let i = 0; i < 14 && !canRecord(d, cal); i++) d = addDays(d, dir);
    return toISODate(d);
  };
  const dateLabel = `${WEEKDAYS[date.getUTCDay()]} ${formatDate(date)}`;
  const readOnly = !me.permissions.has("utilization.edit");

  return (
    <>
      <PageHeader
        title="Utilization"
        description="After the standup, record which products each member works on today. At the end of the month, export the department's utilization sheet."
      />
      {!f.date && <LocalDateDefault serverDate={toISODate(date)} query={toQuery({ squad: f.squad })} path="/utilization" />}
      <UtilizationTabs current="day" />

      <Card className="mb-4">
        <form className="flex flex-wrap items-end gap-2">
          <label className="text-xs text-slate-500">
            Day
            <input type="date" name="date" defaultValue={toISODate(date)} className={`${selectCls} ml-1`} aria-label="Day" />
          </label>
          <select name="squad" defaultValue={f.squad ?? ""} className={selectCls} aria-label="Squad">
            <option value="">All squads</option>
            {squads.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select>
          <button className={applyCls}>Show</button>
          <span className="ml-auto flex gap-3 text-sm">
            <Link href={`/utilization${toQuery({ squad: f.squad, date: step(-1) })}`} className="text-orange-700 hover:underline">← Previous working day</Link>
            <Link href={`/utilization${toQuery({ squad: f.squad, date: step(1) })}`} className="text-orange-700 hover:underline">Next working day →</Link>
          </span>
        </form>
      </Card>

      {!working ? (
        <Card><Empty>{dateLabel} is not a working day (weekend or public holiday), so nothing is recorded for it.</Empty></Card>
      ) : members.length === 0 ? (
        <Card><Empty>No active members{f.squad ? " in this squad" : ""}.</Empty></Card>
      ) : shown.length === 0 ? (
        <Card><Empty>There are no products yet. Add them in <Link href="/settings" className="text-orange-700 underline">Settings → Products</Link>.</Empty></Card>
      ) : (
        <UtilizationDayForm
          key={`${toISODate(date)}|${f.squad ?? ""}`}
          date={toISODate(date)}
          dateLabel={dateLabel}
          members={members.map((m) => ({ id: m.id, name: m.name, team: m.team, squads: m.memberships.map((x) => x.squad.name) }))}
          products={shown.map((p) => ({ id: p.id, name: p.name }))}
          initial={initial}
          previous={readOnly ? {} : previous}
          readOnly={readOnly}
        />
      )}
    </>
  );
}
