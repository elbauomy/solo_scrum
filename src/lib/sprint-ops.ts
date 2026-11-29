import type { Prisma } from "@prisma/client";

import { actorId } from "./auth";

export class UserError extends Error {}

/**
 * Put a story or bug in a sprint (or back in the backlog with sprintId = null).
 * Its open tasks follow it; tasks that are already Done stay in the sprint where they were finished.
 * Every change is written to the item history.
 */
export async function moveItemToSprint(tx: Prisma.TransactionClient, itemId: string, sprintId: string | null): Promise<void> {
  await moveItemsToSprint(tx, [itemId], sprintId);
}

/**
 * The same for many stories and bugs at once (closing or deleting a sprint): a handful of database calls whatever the
 * number of items, instead of several per item.
 */
export async function moveItemsToSprint(tx: Prisma.TransactionClient, itemIds: string[], sprintId: string | null): Promise<void> {
  if (itemIds.length === 0) return;
  const [items, sprint] = await Promise.all([
    tx.workItem.findMany({
      where: { id: { in: itemIds } },
      select: { id: true, type: true, lobId: true, sprintId: true, children: { where: { type: "TASK" }, select: { id: true, status: true, sprintId: true } } },
    }),
    sprintId ? tx.sprint.findUnique({ where: { id: sprintId }, select: { lobId: true, state: true } }) : Promise.resolve(null),
  ]);
  if (items.length !== new Set(itemIds).size) throw new UserError("This item no longer exists.");
  if (items.some((i) => i.type !== "STORY" && i.type !== "BUG")) throw new UserError("Only user stories and bugs can be planned into a sprint.");
  if (sprintId) {
    if (!sprint) throw new UserError("This sprint no longer exists.");
    if (items.some((i) => i.lobId !== sprint.lobId)) throw new UserError("The sprint belongs to a different line of business.");
    if (sprint.state === "CLOSED") throw new UserError("A closed sprint cannot receive items.");
  }
  const moves = items
    .flatMap((i) => [i, ...i.children.filter((t) => t.status !== "DONE")])
    .filter((m) => m.sprintId !== sprintId);
  if (moves.length === 0) return;
  const by = await actorId();
  await tx.workItem.updateMany({ where: { id: { in: moves.map((m) => m.id) } }, data: { sprintId } });
  await tx.workItemHistory.createMany({
    data: moves.map((m) => ({ workItemId: m.id, field: "sprint", oldValue: m.sprintId, newValue: sprintId, changedById: by })),
  });
}
