import { describe, expect, it } from "vitest";
import { parseSquadHours, squadHoursField } from "./member-squads";

const form = (m: Record<string, string>) => (f: string) => m[f] ?? null;
const names = (id: string) => ({ a: "Sonata", b: "Beta" })[id] ?? id;

describe("squads on the Add member form", () => {
  it("reads every ticked squad with its own hours", () => {
    const r = parseSquadHours(["a", "b"], form({ [squadHoursField("a")]: "24", [squadHoursField("b")]: "16.5" }), names);
    expect(r).toEqual({ ok: true, rows: [{ squadId: "a", weeklyHours: 24 }, { squadId: "b", weeklyHours: 16.5 }] });
  });

  it("allows no squad at all", () => {
    expect(parseSquadHours([], form({}))).toEqual({ ok: true, rows: [] });
  });

  it("ignores hours typed for a squad that is not ticked, and a squad ticked twice", () => {
    const r = parseSquadHours(["a", "a"], form({ [squadHoursField("a")]: "8", [squadHoursField("b")]: "40" }), names);
    expect(r).toEqual({ ok: true, rows: [{ squadId: "a", weeklyHours: 8 }] });
  });

  it("names the squad when its hours are missing or wrong", () => {
    expect(parseSquadHours(["b"], form({}), names)).toEqual({ ok: false, error: "Enter the hours per week in Beta." });
    expect(parseSquadHours(["a"], form({ [squadHoursField("a")]: "200" }), names)).toEqual({ ok: false, error: "Sonata: Hours per week cannot exceed 168." });
    expect(parseSquadHours(["a"], form({ [squadHoursField("a")]: "-1" }), names)).toMatchObject({ ok: false });
    expect(parseSquadHours(["a"], form({ [squadHoursField("a")]: "abc" }), names)).toMatchObject({ ok: false });
  });
});
