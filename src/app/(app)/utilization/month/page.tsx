import Link from "next/link";
import { requirePageAccess } from "@/lib/auth";
import { db } from "@/lib/db";
import { toISODate, todayUTC } from "@/lib/dates";
import { applyCls, selectCls, toQuery } from "@/lib/filters";
import { MISC_KINDS, WORK_TYPES, cellKey } from "@/lib/utilization";
import { loadUtilizationMonth } from "@/lib/utilization-data";
import { UtilizationTabs } from "@/components/utilization-tabs";
import { Card, Empty, PageHeader, cn } from "@/components/ui";

type Q = { month?: string; squad?: string; department?: string };

const fmt = (n: number | undefined) => (n ? String(Math.round(n * 100) / 100) : "");

export default async function UtilizationMonthPage({ searchParams }: PageProps<"/utilization/month">) {
  await requirePageAccess("utilization.view");
  const f = (await searchParams) as Q;
  const month = /^\d{4}-\d{2}$/.test(f.month ?? "") ? f.month! : toISODate(todayUTC()).slice(0, 7);
  const department = (f.department ?? "").trim().slice(0, 100) || "Software Development";
  const [squads, data] = await Promise.all([
    db.squad.findMany({ orderBy: { name: "asc" }, select: { id: true, name: true } }),
    loadUtilizationMonth(month, f.squad || undefined),
  ]);

  // On screen, a product is one column (all types together, the split shown on hover); the Excel has the three types.
  const productCols = (data?.products ?? []).map((p) => ({ id: p.id, name: p.name }));
  const productDays = (days: Record<string, number>, id: string) => WORK_TYPES.reduce((s, w) => s + (days[cellKey(id, w.kind)] ?? 0), 0);
  const productTitle = (days: Record<string, number>, id: string) =>
    WORK_TYPES.map((w) => `${w.label}: ${fmt(days[cellKey(id, w.kind)]) || 0}`).join(" · ");
  const usedCols = productCols.filter((p) => data && productDays(data.totals, p.id) > 0);
  const shownCols = usedCols.length ? usedCols : productCols;

  return (
    <>
      <PageHeader title="Utilization" description="Working days each member gave to each product in the month. Export gives the department's utilization sheet." />
      <UtilizationTabs current="month" />

      <Card className="mb-4">
        <form className="flex flex-wrap items-end gap-2">
          <label className="text-xs text-slate-500">
            Month
            <input type="month" name="month" defaultValue={month} className={`${selectCls} ml-1`} aria-label="Month" />
          </label>
          <select name="squad" defaultValue={f.squad ?? ""} className={selectCls} aria-label="Squad">
            <option value="">All squads</option>
            {squads.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select>
          <label className="text-xs text-slate-500">
            Department (Excel)
            <input name="department" defaultValue={department} maxLength={100} className={`${selectCls} ml-1 w-48`} aria-label="Department" />
          </label>
          <button className={applyCls}>Show</button>
          {data && (
            <a
              href={`/api/export/utilization${toQuery({ month, squad: f.squad, department })}`}
              className="ml-auto rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm font-medium text-slate-700 hover:bg-slate-50"
            >
              Export to Excel
            </a>
          )}
        </form>
      </Card>

      {!data ? (
        <Card><Empty>Choose a month.</Empty></Card>
      ) : (
        <>
          <p className="mb-2 text-sm text-slate-600">
            {data.info.monthlyDays} days · {data.info.daysOff} days off · {data.info.holidays} holiday(s) ·{" "}
            <strong className="text-slate-900">{data.info.workingDays} working days</strong>. Hover a product cell for the R&amp;D / Add-On / Support split.
          </p>
          {data.members.length === 0 ? (
            <Card><Empty>No members{f.squad ? " in this squad" : ""}.</Empty></Card>
          ) : (
            <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white">
              <table className="min-w-full text-sm">
                <thead className="bg-slate-50 text-xs text-slate-600">
                  <tr>
                    <th className="sticky left-0 z-10 bg-slate-50 px-3 py-2 text-left font-semibold">Member</th>
                    {shownCols.map((p) => <th key={p.id} className="px-2 py-2 text-right font-semibold">{p.name}</th>)}
                    {MISC_KINDS.map((k) => <th key={k.kind} className="px-2 py-2 text-right font-semibold text-slate-500">{k.label}</th>)}
                    <th className="px-2 py-2 text-right font-semibold">Utilized</th>
                    <th className="px-2 py-2 text-right font-semibold">Un-utilized</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {data.members.map((m) => {
                    const r = data.rows.find((x) => x.memberId === m.id)!;
                    return (
                      <tr key={m.id}>
                        <td className="sticky left-0 z-10 bg-white px-3 py-2">
                          <Link href={`/members/${m.id}`} className="font-medium text-orange-700 hover:underline">{m.name}</Link>
                          <div className="text-xs text-slate-500">{[m.team, m.squads.join(", ")].filter(Boolean).join(" · ")}</div>
                        </td>
                        {shownCols.map((p) => (
                          <td key={p.id} className="px-2 py-2 text-right tabular-nums" title={productTitle(r.days, p.id)}>{fmt(productDays(r.days, p.id))}</td>
                        ))}
                        {MISC_KINDS.map((k) => <td key={k.kind} className="px-2 py-2 text-right tabular-nums text-slate-500">{fmt(r.days[cellKey(null, k.kind)])}</td>)}
                        <td className="px-2 py-2 text-right font-medium tabular-nums">{fmt(r.utilized) || "0"}</td>
                        <td className={cn("px-2 py-2 text-right tabular-nums", r.unutilized > 0 && "font-medium text-amber-700")}>{fmt(r.unutilized) || "0"}</td>
                      </tr>
                    );
                  })}
                </tbody>
                <tfoot className="bg-orange-50 font-semibold">
                  <tr>
                    <td className="sticky left-0 z-10 bg-orange-50 px-3 py-2">Total</td>
                    {shownCols.map((p) => <td key={p.id} className="px-2 py-2 text-right tabular-nums">{fmt(productDays(data.totals, p.id))}</td>)}
                    {MISC_KINDS.map((k) => <td key={k.kind} className="px-2 py-2 text-right tabular-nums">{fmt(data.totals[cellKey(null, k.kind)])}</td>)}
                    <td className="px-2 py-2 text-right tabular-nums">{fmt(data.totalUtilized) || "0"}</td>
                    <td className="px-2 py-2 text-right tabular-nums">{fmt(data.totalUnutilized) || "0"}</td>
                  </tr>
                </tfoot>
              </table>
            </div>
          )}
          {usedCols.length > 0 && usedCols.length < productCols.length && (
            <p className="mt-2 text-xs text-slate-500">Products with no days this month are left out here; the Excel lists every product.</p>
          )}
        </>
      )}
    </>
  );
}
