import { describe, expect, it } from "vitest";
import type { WorkCalendar } from "./capacity";
import { byTeamThenName, canRecord, cellKey, monthInfo, parseSelections, selectionValue, shareOfDay, summarizeMonth } from "./utilization";

// Sunday to Thursday, like ACT; 22 Nov 2026 (a Sunday) is a public holiday for the tests.
const cal: WorkCalendar = { workingDays: [0, 1, 2, 3, 4], holidays: new Set(["2026-11-22"]) };
const d = (iso: string) => new Date(`${iso}T00:00:00Z`);

describe("working days of a month", () => {
  it("counts weekends, holidays on working days and working days", () => {
    const m = monthInfo("2026-11", cal)!;
    expect(m.monthlyDays).toBe(30);
    expect(m.daysOff).toBe(8); // 4 Fridays + 4 Saturdays
    expect(m.holidays).toBe(1);
    expect(m.workingDays).toBe(21);
    expect(m.workingDates[0]).toBe("2026-11-01");
    expect(m.workingDates).not.toContain("2026-11-22");
    expect(m.start.toISOString()).toBe("2026-11-01T00:00:00.000Z");
    expect(m.end.toISOString()).toBe("2026-12-01T00:00:00.000Z");
  });

  it("matches the reference workbook for September 2026 (30 days, 8 off, 22 working)", () => {
    const m = monthInfo("2026-09", { workingDays: [0, 1, 2, 3, 4], holidays: new Set() })!;
    expect([m.monthlyDays, m.daysOff, m.holidays, m.workingDays]).toEqual([30, 8, 0, 22]);
  });

  it("a holiday on a weekend is not counted twice; February and bad input", () => {
    const m = monthInfo("2026-11", { workingDays: [0, 1, 2, 3, 4], holidays: new Set(["2026-11-06"]) })!; // a Friday
    expect([m.daysOff, m.holidays, m.workingDays]).toEqual([8, 0, 22]);
    expect(monthInfo("2028-02", cal)!.monthlyDays).toBe(29);
    for (const bad of ["2026-13", "2026-1", "nov", "", "1999-01"]) expect(monthInfo(bad, cal)).toBeNull();
  });

  it("only working days can be recorded", () => {
    expect(canRecord(d("2026-11-23"), cal)).toBe(true); // Monday
    expect(canRecord(d("2026-11-27"), cal)).toBe(false); // Friday
    expect(canRecord(d("2026-11-22"), cal)).toBe(false); // holiday
  });
});

describe("selections", () => {
  const known = new Set(["sonata", "actpro"]);

  it("round-trips through the form and drops repeats", () => {
    const values = [selectionValue({ productId: "sonata", kind: "RND" }), selectionValue({ productId: null, kind: "LEAVE" }), "p:sonata:RND"];
    expect(values[0]).toBe("p:sonata:RND");
    expect(parseSelections(values, known)).toEqual({ ok: true, selections: [{ productId: "sonata", kind: "RND" }, { productId: null, kind: "LEAVE" }] });
    expect(parseSelections([], known)).toEqual({ ok: true, selections: [] });
  });

  it("refuses unknown products, kinds and shapes", () => {
    for (const bad of ["p:other:RND", "p:sonata:LEAVE", "m:RND", "m:HOLIDAY", "x", "p:sonata"]) {
      expect(parseSelections([bad], known).ok).toBe(false);
    }
  });

  it("splits a day equally", () => {
    expect(shareOfDay(1)).toBe(1);
    expect(shareOfDay(2)).toBe(0.5);
    expect(shareOfDay(3)).toBeCloseTo(1 / 3);
    expect(shareOfDay(0)).toBe(0);
  });
});

describe("month summary", () => {
  it("adds up each member's days per product and type, with equal splits, totals and un-utilized days", () => {
    const e = (memberId: string, date: string, productId: string | null, kind: string) => ({ memberId, date: d(date), productId, kind });
    const entries = [
      // Ahmed: 1 full day Sonata R&D, 1 day split Sonata R&D / ACT PRO Support, 1 day split in three
      e("ahmed", "2026-11-01", "sonata", "RND"),
      e("ahmed", "2026-11-02", "sonata", "RND"),
      e("ahmed", "2026-11-02", "actpro", "SUPPORT"),
      e("ahmed", "2026-11-03", "sonata", "ADDON"),
      e("ahmed", "2026-11-03", "actpro", "SUPPORT"),
      e("ahmed", "2026-11-03", null, "TRAINING"),
      // Sara: one day of leave
      e("sara", "2026-11-01", null, "LEAVE"),
      // someone not listed is ignored
      e("ghost", "2026-11-01", "sonata", "RND"),
    ];
    const s = summarizeMonth(["ahmed", "sara", "omar"], entries, 21);
    const [ahmed, sara, omar] = s.rows;
    expect(ahmed.days[cellKey("sonata", "RND")]).toBe(1.5);
    expect(ahmed.days[cellKey("actpro", "SUPPORT")]).toBe(0.83);
    expect(ahmed.days[cellKey("sonata", "ADDON")]).toBe(0.33);
    expect(ahmed.days[cellKey(null, "TRAINING")]).toBe(0.33);
    expect(ahmed.utilized).toBe(3);
    expect(ahmed.unutilized).toBe(18);
    expect(sara.days[cellKey(null, "LEAVE")]).toBe(1);
    expect([sara.utilized, sara.unutilized]).toEqual([1, 20]);
    expect([omar.utilized, omar.unutilized, Object.keys(omar.days).length]).toEqual([0, 21, 0]);
    expect(s.totals[cellKey("sonata", "RND")]).toBe(1.5);
    expect(s.totalUtilized).toBe(4);
    expect(s.totalUnutilized).toBe(59);
  });

  it("never shows negative un-utilized days", () => {
    const entries = Array.from({ length: 3 }, (_, i) => ({ memberId: "a", date: d(`2026-11-0${i + 1}`), productId: "p", kind: "RND" }));
    expect(summarizeMonth(["a"], entries, 2).rows[0].unutilized).toBe(0);
  });
});

describe("sheet order", () => {
  it("groups by team, members with no team last, then by name", () => {
    const list = [{ team: "", name: "Omar" }, { team: "QC", name: "Sara" }, { team: "Back-End", name: "Hend" }, { team: "Back-End", name: "Ahmed" }];
    expect([...list].sort(byTeamThenName).map((m) => m.name)).toEqual(["Ahmed", "Hend", "Sara", "Omar"]);
  });
});
