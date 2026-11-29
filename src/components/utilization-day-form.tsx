"use client";

import { useState } from "react";
import { ActionForm, SubmitButton } from "@/components/ui/forms";
import { Button, cn } from "@/components/ui";
import { saveUtilizationDay } from "@/lib/actions/utilization";
import { MISC_KINDS, WORK_TYPES } from "@/lib/utilization";

export type DayMember = { id: string; name: string; team: string; squads: string[] };
export type DayProduct = { id: string; name: string };
/** Selections as form values: "p:<productId>:RND" or "m:LEAVE" */
export type DayValues = Record<string, string[]>;

function labelOf(value: string, products: Map<string, string>): string {
  const [t, a, b] = value.split(":");
  if (t === "m") return MISC_KINDS.find((m) => m.kind === a)?.label.replace(/s$/, "") ?? a;
  return `${products.get(a) ?? "?"} · ${WORK_TYPES.find((w) => w.kind === b)?.label ?? b}`;
}

function shareText(n: number): string {
  if (n <= 1) return "full day";
  if (n === 2) return "½ day each";
  if (n === 3) return "⅓ day each";
  return `1/${n} day each`;
}

/**
 * One row per member: pick the products (with the type of work) they work on that day, or Leave / Training / Other.
 * "Same as previous day" copies their last recorded day. Everything is saved with one button.
 */
export function UtilizationDayForm({
  date,
  dateLabel,
  members,
  products,
  initial,
  previous,
  readOnly,
}: {
  date: string;
  dateLabel: string;
  members: DayMember[];
  products: DayProduct[];
  initial: DayValues;
  previous: Record<string, { label: string; values: string[] }>;
  readOnly: boolean;
}) {
  const [values, setValues] = useState<DayValues>(initial);
  const names = new Map(products.map((p) => [p.id, p.name]));
  const filled = members.filter((m) => (values[m.id] ?? []).length > 0).length;
  const set = (id: string, list: string[]) => setValues((v) => ({ ...v, [id]: [...new Set(list)] }));
  const copyAll = () =>
    setValues((v) => {
      const next = { ...v };
      for (const m of members) if (!(next[m.id] ?? []).length && previous[m.id]) next[m.id] = previous[m.id].values;
      return next;
    });
  const canCopyAll = !readOnly && members.some((m) => !(values[m.id] ?? []).length && previous[m.id]);

  return (
    <ActionForm action={saveUtilizationDay} version={`${date}|${members.map((m) => m.id).join(",")}`} resetOnSuccess={false} className="space-y-3">
      <input type="hidden" name="date" value={date} />
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-slate-600" aria-live="polite">
          <strong className="text-slate-900">{filled}</strong> of {members.length} member(s) have projects for {dateLabel}.
        </p>
        {canCopyAll && (
          <Button type="button" variant="secondary" onClick={copyAll}>
            Same as previous day for everyone not filled
          </Button>
        )}
      </div>
      <ul className="divide-y divide-slate-100 rounded-xl border border-slate-200 bg-white">
        {members.map((m) => {
          const list = values[m.id] ?? [];
          const prev = previous[m.id];
          return (
            <li key={m.id} className={cn("flex flex-col gap-2 px-4 py-3 md:flex-row md:items-start", list.length === 0 && "bg-amber-50/40")}>
              <input type="hidden" name="member" value={m.id} />
              {list.map((v) => <input key={v} type="hidden" name={`sel_${m.id}`} value={v} />)}
              <div className="md:w-56 md:shrink-0">
                <div className="font-medium text-slate-900">{m.name}</div>
                <div className="text-xs text-slate-500">{[m.team, m.squads.join(", ")].filter(Boolean).join(" · ") || "No squad"}</div>
              </div>
              <div className="min-w-0 flex-1 space-y-2">
                <div className="flex flex-wrap items-center gap-1.5">
                  {list.length === 0 && <span className="text-sm text-amber-800">Nothing recorded yet</span>}
                  {list.map((v) => (
                    <span key={v} className="inline-flex items-center gap-1 rounded-full bg-orange-100 py-1 pl-2.5 pr-1 text-xs font-medium text-orange-900">
                      {labelOf(v, names)}
                      {!readOnly && (
                        <button type="button" onClick={() => set(m.id, list.filter((x) => x !== v))} className="rounded-full px-1.5 text-orange-700 hover:bg-orange-200" aria-label={`Remove ${labelOf(v, names)} for ${m.name}`}>
                          ×
                        </button>
                      )}
                    </span>
                  ))}
                  {list.length > 0 && <span className="text-xs text-slate-400">{shareText(list.length)}</span>}
                </div>
                {!readOnly && (
                  <div className="flex flex-wrap items-center gap-2">
                    <select
                      value=""
                      onChange={(e) => e.target.value && set(m.id, [...list, e.target.value])}
                      className="min-w-0 max-w-full rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm"
                      aria-label={`Add a project for ${m.name}`}
                    >
                      <option value="">Add a project…</option>
                      {products.map((p) => (
                        <optgroup key={p.id} label={p.name}>
                          {WORK_TYPES.map((w) => {
                            const v = `p:${p.id}:${w.kind}`;
                            return <option key={v} value={v} disabled={list.includes(v)}>{p.name} · {w.label}</option>;
                          })}
                        </optgroup>
                      ))}
                      <optgroup label="Not on a product">
                        {MISC_KINDS.map((k) => {
                          const v = `m:${k.kind}`;
                          return <option key={v} value={v} disabled={list.includes(v)}>{k.label.replace(/s$/, "")}</option>;
                        })}
                      </optgroup>
                    </select>
                    {prev && (
                      <button type="button" onClick={() => set(m.id, prev.values)} className="text-xs font-medium text-orange-700 hover:underline">
                        Same as {prev.label}
                      </button>
                    )}
                    {list.length > 0 && (
                      <button type="button" onClick={() => set(m.id, [])} className="text-xs text-slate-500 hover:underline">
                        Clear
                      </button>
                    )}
                  </div>
                )}
              </div>
            </li>
          );
        })}
      </ul>
      {!readOnly && (
        <div className="sticky bottom-0 -mx-1 flex items-center gap-3 bg-gradient-to-t from-white via-white/95 to-white/0 px-1 pb-2 pt-4">
          <SubmitButton>Save {dateLabel}</SubmitButton>
          <span className="text-xs text-slate-500">A member&apos;s day is split equally between their projects.</span>
        </div>
      )}
    </ActionForm>
  );
}
