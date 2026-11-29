"use client";

import { useEffect, useRef, useState } from "react";
import { squadHoursField } from "@/lib/member-squads";
import { Input, cn } from "@/components/ui";

type Squad = { id: string; name: string };

/**
 * The squads on the "Add member" form: tick every squad the member works in and give each its hours per week.
 * A newly ticked squad starts with the hours not yet given to the other squads (of a full week).
 */
export function SquadHoursPicker({ squads, fullWeek, preselected }: { squads: Squad[]; fullWeek: number; preselected?: string }) {
  const start = () => (preselected && squads.some((s) => s.id === preselected) ? { [preselected]: String(fullWeek) } : {});
  const [hours, setHours] = useState<Record<string, string>>(start);
  const box = useRef<HTMLDivElement>(null);

  // The form is cleared after "Add member" succeeds: start again.
  useEffect(() => {
    const form = box.current?.closest("form");
    if (!form) return;
    const onReset = () => setHours(start());
    form.addEventListener("reset", onReset);
    return () => form.removeEventListener("reset", onReset);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [preselected]);

  const total = Object.values(hours).reduce((sum, v) => sum + (Number(v) > 0 ? Number(v) : 0), 0);
  const round = (n: number) => Math.round(n * 100) / 100;

  function toggle(id: string, on: boolean) {
    setHours((prev) => {
      const next = { ...prev };
      if (on) {
        const left = round(fullWeek - total);
        next[id] = left > 0 ? String(left) : "";
      } else delete next[id];
      return next;
    });
  }

  if (squads.length === 0) return <p className="text-xs text-slate-500">Add a squad first to give the member hours in it.</p>;

  return (
    <div ref={box} className="space-y-2">
      <span className="text-[13px] font-medium text-slate-700">Squads and hours per week</span>
      <ul className="divide-y divide-slate-100 rounded-lg border border-slate-200">
        {squads.map((s) => {
          const on = s.id in hours;
          return (
            <li key={s.id} className={cn("flex items-center gap-2 px-3 py-2", on && "bg-orange-50/60")}>
              <label className="flex min-w-0 flex-1 items-center gap-2 text-sm">
                <input type="checkbox" name="squadId" value={s.id} checked={on} onChange={(e) => toggle(s.id, e.target.checked)} className="h-4 w-4 accent-orange-500" />
                <span className="truncate">{s.name}</span>
              </label>
              {on && (
                <span className="flex items-center gap-1 text-xs text-slate-500">
                  <Input
                    type="number"
                    name={squadHoursField(s.id)}
                    step="0.5"
                    min="0"
                    max="168"
                    required
                    value={hours[s.id]}
                    onChange={(e) => setHours((prev) => ({ ...prev, [s.id]: e.target.value }))}
                    className="w-20"
                    aria-label={`Hours per week in ${s.name}`}
                  />
                  h
                </span>
              )}
            </li>
          );
        })}
      </ul>
      <p className={cn("text-xs", total > fullWeek ? "text-amber-700" : "text-slate-500")} aria-live="polite">
        {Object.keys(hours).length === 0
          ? "No squad yet. You can also add squads later from the member's page."
          : `Total ${round(total)} h/week${total > fullWeek ? `, more than a full week (${fullWeek} h). Check the hours.` : ` of a full week (${fullWeek} h).`}`}
      </p>
    </div>
  );
}
