"use server";

import { revalidatePath } from "next/cache";
import { z } from "zod";
import { requirePermission } from "@/lib/auth";
import { recordAudit } from "@/lib/audit";
import { changedFields } from "@/lib/audit-entry";
import { db } from "@/lib/db";
import { formatDate, parseDate } from "@/lib/dates";
import { getWorkCalendar } from "@/lib/settings";
import { canRecord, parseSelections } from "@/lib/utilization";
import { type ActionState, isoDate, toActionError } from "@/lib/action-state";

/**
 * Save one day: for every member listed on the form, their selections replace what was saved for that date.
 * A member with nothing ticked has nothing recorded for that day.
 */
export async function saveUtilizationDay(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const me = await requirePermission("utilization.edit");
  try {
    const date = parseDate(isoDate.parse(formData.get("date")));
    if (!canRecord(date, await getWorkCalendar())) return { error: "Only working days can be recorded (not weekends or public holidays)." };
    const memberIds = [...new Set(formData.getAll("member").map(String).filter(Boolean))];
    if (memberIds.length === 0) return { error: "There is nobody to save." };

    const [members, products, saved] = await Promise.all([
      db.member.findMany({ where: { id: { in: memberIds } }, select: { id: true } }),
      db.product.findMany({ select: { id: true, active: true } }),
      db.utilizationEntry.findMany({ where: { date, memberId: { in: memberIds }, productId: { not: null } }, select: { productId: true } }),
    ]);
    if (members.length !== memberIds.length) return { error: "One of the members no longer exists. Reload the page and try again." };
    // Active products, plus a switched-off product that was already saved on this day (so saving again keeps it).
    const known = new Set([...products.filter((p) => p.active).map((p) => p.id), ...saved.map((s) => s.productId!)]);

    const rows: { memberId: string; date: Date; productId: string | null; kind: string; savedById: string }[] = [];
    for (const memberId of memberIds) {
      const parsed = parseSelections(formData.getAll(`sel_${memberId}`).map(String), known);
      if (!parsed.ok) return { error: parsed.error };
      for (const s of parsed.selections) rows.push({ memberId, date, productId: s.productId, kind: s.kind, savedById: me.id });
    }
    await db.$transaction([
      db.utilizationEntry.deleteMany({ where: { date, memberId: { in: memberIds } } }),
      db.utilizationEntry.createMany({ data: rows }),
    ]);
    const recorded = new Set(rows.map((r) => r.memberId)).size;
    revalidatePath("/utilization");
    return { ok: true, message: `Saved ${formatDate(date)}: ${recorded} of ${memberIds.length} member(s) have projects recorded.` };
  } catch (err) {
    return toActionError(err);
  }
}

// ---------- the product list (Settings) ----------

const productName = z.string().trim().min(1, "Product name is required").max(100, "Product name is too long");

export async function addProduct(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const me = await requirePermission("settings.manage");
  try {
    const name = productName.parse(formData.get("name"));
    const last = await db.product.findFirst({ orderBy: { sortOrder: "desc" }, select: { sortOrder: true } });
    const p = await db.product.create({ data: { name, sortOrder: (last?.sortOrder ?? 0) + 1 } });
    await recordAudit({ action: "SETTINGS_CHANGED", user: me, record: { type: "Settings", id: p.id, name: "Products" }, details: { added: name } });
  } catch (err) {
    return toActionError(err);
  }
  revalidatePath("/settings");
  return { ok: true, message: "Product added." };
}

export async function updateProduct(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const me = await requirePermission("settings.manage");
  try {
    const id = String(formData.get("id") ?? "");
    const data = z
      .object({ name: productName, sortOrder: z.coerce.number({ message: "Order must be a number" }).int("Order must be a whole number").min(0).max(999) })
      .parse({ name: formData.get("name"), sortOrder: formData.get("sortOrder") });
    const active = formData.get("active") === "on";
    const before = await db.product.findUnique({ where: { id } });
    if (!before) return { error: "This product no longer exists." };
    await db.product.update({ where: { id }, data: { ...data, active } });
    const diff = changedFields({ name: before.name, sortOrder: before.sortOrder, active: before.active }, { ...data, active });
    if (diff) await recordAudit({ action: "SETTINGS_CHANGED", user: me, record: { type: "Settings", id, name: "Products" }, details: diff });
  } catch (err) {
    return toActionError(err);
  }
  revalidatePath("/settings");
  return { ok: true, message: "Saved." };
}
