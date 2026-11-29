// Reads the squads ticked on the "Add member" form, each with its own hours per week. Pure, so it is unit-tested.
import { z } from "zod";

export const weeklyHoursSchema = z.coerce
  .number({ message: "Hours per week must be a number" })
  .min(0, "Hours per week cannot be negative")
  .max(168, "Hours per week cannot exceed 168");

/** Name of the hours box for one squad on the form. */
export const squadHoursField = (squadId: string) => `hours_${squadId}`;

export type SquadHours = { squadId: string; weeklyHours: number };

/**
 * `squadIds` are the ticked squads; `hoursOf` reads a form field. Each ticked squad needs its hours; a squad ticked
 * twice counts once. `names` turns an id into the squad name for messages.
 */
export function parseSquadHours(
  squadIds: string[],
  hoursOf: (field: string) => FormDataEntryValue | null,
  names: (squadId: string) => string = (id) => id,
): { ok: true; rows: SquadHours[] } | { ok: false; error: string } {
  const rows: SquadHours[] = [];
  for (const squadId of [...new Set(squadIds.filter(Boolean))]) {
    const raw = hoursOf(squadHoursField(squadId));
    if (raw == null || String(raw).trim() === "") return { ok: false, error: `Enter the hours per week in ${names(squadId)}.` };
    const parsed = weeklyHoursSchema.safeParse(raw);
    if (!parsed.success) return { ok: false, error: `${names(squadId)}: ${parsed.error.issues[0].message}.` };
    rows.push({ squadId, weeklyHours: parsed.data });
  }
  return { ok: true, rows };
}
