import "server-only";
import ExcelJS from "exceljs";
import { MISC_KINDS, WORK_TYPES, cellKey } from "./utilization";
import type { UtilizationMonth } from "./utilization-data";

const ORANGE = "FFEA580C";
const LIGHT = "FFFFEDD5";
const GREY = "FFF1F5F9";
const thin = { style: "thin" as const, color: { argb: "FFCBD5E1" } };
const border = { top: thin, left: thin, bottom: thin, right: thin };

/** "2026-11" → "Nov-26", as in the workbook's Setup sheet. */
function monthLabel(month: string): string {
  const [y, m] = month.split("-").map(Number);
  return `${["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][m - 1]}-${String(y).slice(2)}`;
}

/**
 * The department's monthly utilization workbook, in the layout of ACT's "Utilization Report": a Setup sheet and a
 * Utilization_Breakdown sheet (employee details, then R&D / Add-On / Support under each product, then Misc., then
 * utilized and un-utilized days, with a Total row). Totals are written as Excel formulas so the sheet can be edited.
 */
export async function buildUtilizationWorkbook(data: UtilizationMonth, department: string): Promise<Buffer> {
  const wb = new ExcelJS.Workbook();
  wb.creator = "Solo Scrum";
  wb.created = new Date();

  // ---- Setup
  const setup = wb.addWorksheet("Setup");
  const setupRows: [string, string | number][] = [
    ["Department", department],
    ["Month", monthLabel(data.month)],
    ["Monthly Days", data.info.monthlyDays],
    ["No. Day offs", data.info.daysOff],
    ["No. Holidays", data.info.holidays],
    ["Working Days", data.info.workingDays],
  ];
  setupRows.forEach(([k, v], i) => {
    const row = setup.getRow(i + 1);
    row.getCell(1).value = k;
    row.getCell(2).value = v;
    row.getCell(1).font = { bold: true };
    row.getCell(1).fill = { type: "pattern", pattern: "solid", fgColor: { argb: LIGHT } };
    row.getCell(1).border = border;
    row.getCell(2).border = border;
  });
  // Working days follow the other cells, as in the workbook
  setup.getCell("B6").value = { formula: "B3-B4-B5", result: data.info.workingDays };
  setup.getColumn(1).width = 16;
  setup.getColumn(2).width = 24;

  // ---- Utilization_Breakdown
  const ws = wb.addWorksheet("Utilization_Breakdown");
  const fixed = ["Code", "Name", "Property", "Team", "Hiring Date"];
  // Column layout: 5 fixed, a gap, then 3 columns + a gap per product, then Misc. (3) + gap, then the two totals.
  const productStart = fixed.length + 2; // 1-based column of the first product's R&D
  const groups = data.products.map((p, i) => ({ id: p.id as string | null, name: p.name, col: productStart + i * 4, kinds: WORK_TYPES }));
  const miscCol = productStart + data.products.length * 4;
  const utilizedCol = miscCol + 4;
  const unutilizedCol = utilizedCol + 1;
  const lastCol = unutilizedCol;
  const firstData = 3;
  const lastData = firstData + data.members.length - 1;
  const totalRow = lastData + 1;
  const colLetter = (c: number) => ws.getColumn(c).letter;

  const head1 = ws.getRow(1);
  const head2 = ws.getRow(2);
  head1.getCell(1).value = "Employees Master Data";
  ws.mergeCells(1, 1, 1, fixed.length);
  fixed.forEach((h, i) => (head2.getCell(i + 1).value = h));
  for (const g of groups) {
    head1.getCell(g.col).value = g.name;
    ws.mergeCells(1, g.col, 1, g.col + 2);
    g.kinds.forEach((k, i) => (head2.getCell(g.col + i).value = k.label));
  }
  head1.getCell(miscCol).value = "Misc.";
  ws.mergeCells(1, miscCol, 1, miscCol + 2);
  MISC_KINDS.forEach((k, i) => (head2.getCell(miscCol + i).value = k.label));
  head1.getCell(utilizedCol).value = "Total";
  ws.mergeCells(1, utilizedCol, 1, unutilizedCol);
  head2.getCell(utilizedCol).value = "Utilized Days";
  head2.getCell(unutilizedCol).value = "Un-Utilized Days";
  for (const row of [head1, head2]) {
    row.eachCell((cell) => {
      cell.font = { bold: true, color: { argb: "FFFFFFFF" } };
      cell.fill = { type: "pattern", pattern: "solid", fgColor: { argb: ORANGE } };
      cell.alignment = { horizontal: "center", vertical: "middle", wrapText: true };
      cell.border = border;
    });
  }
  head2.height = 30;

  const rowOf = new Map(data.rows.map((r) => [r.memberId, r]));
  const dayCols: number[] = [...groups.flatMap((g) => [g.col, g.col + 1, g.col + 2]), miscCol, miscCol + 1, miscCol + 2];
  data.members.forEach((m, i) => {
    const r = rowOf.get(m.id)!;
    const row = ws.getRow(firstData + i);
    row.getCell(1).value = m.employeeCode || null;
    row.getCell(2).value = m.name;
    row.getCell(3).value = m.company || null;
    row.getCell(4).value = m.team || null;
    if (m.hiringDate) {
      row.getCell(5).value = m.hiringDate;
      row.getCell(5).numFmt = "d-mmm-yyyy";
    }
    for (const g of groups) g.kinds.forEach((k, j) => {
      const v = r.days[cellKey(g.id, k.kind)];
      if (v) row.getCell(g.col + j).value = v;
    });
    MISC_KINDS.forEach((k, j) => {
      const v = r.days[cellKey(null, k.kind)];
      if (v) row.getCell(miscCol + j).value = v;
    });
    const n = firstData + i;
    row.getCell(utilizedCol).value = { formula: `SUM(${colLetter(productStart)}${n}:${colLetter(miscCol + 2)}${n})`, result: r.utilized };
    row.getCell(unutilizedCol).value = { formula: `MAX(0,Setup!$B$6-${colLetter(utilizedCol)}${n})`, result: r.unutilized };
    for (const c of [...dayCols, utilizedCol, unutilizedCol]) {
      row.getCell(c).numFmt = "0.##";
      row.getCell(c).border = border;
    }
    for (let c = 1; c <= fixed.length; c++) row.getCell(c).border = border;
    if (i % 2 === 1) for (let c = 1; c <= lastCol; c++) row.getCell(c).fill = { type: "pattern", pattern: "solid", fgColor: { argb: GREY } };
  });

  // Total row
  const total = ws.getRow(totalRow);
  total.getCell(1).value = "Total";
  if (data.members.length > 0) {
    // Cached results next to the formulas, so viewers that do not recalculate still show the numbers.
    const result = new Map<number, number>([[utilizedCol, data.totalUtilized], [unutilizedCol, data.totalUnutilized]]);
    for (const g of groups) g.kinds.forEach((k, j) => result.set(g.col + j, data.totals[cellKey(g.id, k.kind)] ?? 0));
    MISC_KINDS.forEach((k, j) => result.set(miscCol + j, data.totals[cellKey(null, k.kind)] ?? 0));
    for (const c of [...dayCols, utilizedCol, unutilizedCol]) {
      const L = colLetter(c);
      total.getCell(c).value = { formula: `SUM(${L}${firstData}:${L}${lastData})`, result: result.get(c) ?? 0 };
      total.getCell(c).numFmt = "0.##";
    }
  }
  total.font = { bold: true };
  for (let c = 1; c <= lastCol; c++) {
    total.getCell(c).fill = { type: "pattern", pattern: "solid", fgColor: { argb: LIGHT } };
    total.getCell(c).border = border;
  }

  // Widths and frozen panes
  [10, 32, 18, 16, 13].forEach((w, i) => (ws.getColumn(i + 1).width = w));
  ws.getColumn(fixed.length + 1).width = 2;
  for (const g of groups) {
    for (let j = 0; j < 3; j++) ws.getColumn(g.col + j).width = 9;
    ws.getColumn(g.col + 3).width = 2;
  }
  for (let j = 0; j < 3; j++) ws.getColumn(miscCol + j).width = 9;
  ws.getColumn(miscCol + 3).width = 2;
  ws.getColumn(utilizedCol).width = 11;
  ws.getColumn(unutilizedCol).width = 12;
  ws.views = [{ state: "frozen", xSplit: 2, ySplit: 2 }];

  return Buffer.from(await wb.xlsx.writeBuffer());
}
