import { Component, computed, inject, input, output, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ActionResult, Api, ApiError, Query, toQuery } from '../core/api';
import { Session } from '../core/session';
import { CardComponent, EmptyComponent, FormState, FormStatusComponent, PageHeaderComponent, buttonClass, cn, downloadClass, primaryButton, selectCls } from '../shared/ui';
import {
  ALL_STATUSES, ItemFormOptions, ItemStatus, ItemType, NewItemFormComponent, PRIORITIES, PRIORITY_LABEL, Priority, PriorityLabelComponent, ProgressBarComponent,
  STATUS_LABEL, StatusSelectComponent, TYPES, TYPE_LABEL, TypeBadgeComponent, formatHours, statusesFor,
} from '../shared/work-items';

export interface BacklogRow {
  id: string; key: string; type: ItemType; title: string; status: ItemStatus; priority: Priority; assigneeName: string | null; estimateHours: number | null;
  totalHours: number; doneHours: number; progress: number | null; unestimatedTasks: number; blocked: boolean; blockedReason: string; depth: number;
  parentId: string | null; childCount: number; matched: boolean;
}
interface BacklogGroup { lob: { id: string; name: string; key: string; squadName: string }; rows: BacklogRow[]; totalItems: number }
interface BacklogData {
  groups: BacklogGroup[]; squads: { id: string; name: string }[]; lobs: { id: string; name: string; key: string; squadId: string }[]; members: { id: string; name: string }[];
  options: ItemFormOptions; filtering: boolean; hideDone: boolean; shownCount: number; totalCount: number; canImportSheet: boolean;
}

const FILTER_KEYS = ['squad', 'lob', 'type', 'status', 'assignee', 'priority', 'blocked', 'noEstimate', 'done', 'from', 'to', 'q'] as const;
type Filters = Partial<Record<(typeof FILTER_KEYS)[number], string>>;

/** The tree of one line of business: collapse, drag to re-order, tick to delete, quick status changes. */
@Component({
  selector: 'app-backlog-tree',
  standalone: true,
  imports: [RouterLink, TypeBadgeComponent, PriorityLabelComponent, ProgressBarComponent, StatusSelectComponent, FormStatusComponent],
  template: `
    <div [class]="pending() ? 'opacity-60' : ''">
      <div class="mb-2 flex flex-wrap items-center gap-3 text-xs text-slate-500">
        <button type="button" class="hover:text-orange-700" (click)="expandAll()">Expand all</button>
        <button type="button" class="hover:text-orange-700" (click)="collapseAll()">Collapse all</button>
        @if (!readOnly()) {
          <span>{{ canReorder() ? 'Drag ⋮⋮ to change the order of items under the same parent.' : 'Clear the item filters to change the order.' }}</span>
        }
        @if (error()) { <span role="alert" class="text-red-600">{{ error() }}</span> }
        @if (canSelect()) {
          <span class="mx-1 text-slate-300">|</span>
          <button type="button" class="hover:text-orange-700" (click)="selectAll()">Select all</button>
          @if (selected().size > 0) {
            <button type="button" class="hover:text-orange-700" (click)="clearSelection()">Clear selection</button>
            <button type="button" [disabled]="pending()" (click)="deleteSelected()"
              class="rounded-md border border-red-300 bg-white px-2 py-1 font-medium text-red-600 hover:bg-red-50 disabled:opacity-50">
              {{ pending() ? 'Deleting…' : 'Delete selected (' + selected().size + ')' }}
            </button>
          }
        }
      </div>
      <app-form-status [state]="result()" />
      <div class="overflow-x-auto">
        <table class="min-w-full text-sm">
          <thead>
            <tr class="border-b border-slate-200 text-left text-xs uppercase tracking-wide text-slate-500">
              @if (canSelect()) { <th class="w-6"></th> }
              @if (canReorder()) { <th class="w-6"></th> }
              <th class="px-2 py-2 font-semibold">Item</th>
              <th class="px-2 py-2 font-semibold">Status</th>
              <th class="px-2 py-2 font-semibold">Priority</th>
              <th class="px-2 py-2 font-semibold">Assignee</th>
              <th class="px-2 py-2 text-right font-semibold">Hours</th>
              <th class="px-2 py-2 font-semibold">Progress</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-slate-100">
            @for (r of visible(); track r.id) {
              <tr (dragover)="dragOver($event, r)" (dragleave)="overId() === r.id && overId.set(null)" (drop)="$event.preventDefault(); drop(r.id)" [class]="rowClass(r)">
                @if (canSelect()) {
                  <td class="w-6 pl-2"><input type="checkbox" [checked]="selected().has(r.id)" (change)="toggleSelect(r, $any($event.target).checked)" [attr.aria-label]="'Select ' + r.key" /></td>
                }
                @if (canReorder()) {
                  <td class="w-6 pl-1">
                    <span draggable="true" (dragstart)="dragStart($event, r.id)" (dragend)="dragId.set(null); overId.set(null)"
                      class="cursor-grab select-none px-1 text-slate-400 hover:text-slate-700" title="Drag to re-order" [attr.aria-label]="'Drag ' + r.key + ' to re-order'">⋮⋮</span>
                  </td>
                }
                <td class="px-2 py-1.5">
                  <div class="flex min-w-[18rem] items-center gap-2" [style.padding-left.px]="r.depth * 20">
                    @if (r.childCount > 0) {
                      <button type="button" (click)="toggle(r.id)" class="w-4 text-xs text-slate-500 hover:text-slate-900"
                        [attr.aria-label]="(collapsed().has(r.id) ? 'Expand ' : 'Collapse ') + r.key" [attr.aria-expanded]="!collapsed().has(r.id)">{{ collapsed().has(r.id) ? '▸' : '▾' }}</button>
                    } @else {
                      <span class="w-4"></span>
                    }
                    <app-type-badge [type]="r.type" [short]="true" />
                    <a [routerLink]="['/items', r.id]" class="shrink-0 font-mono text-xs text-slate-500 hover:underline">{{ r.key }}</a>
                    <a [routerLink]="['/items', r.id]" [class]="'hover:underline' + (r.matched ? ' text-slate-900' : '')">{{ r.title }}</a>
                    @if (r.blocked) {
                      <span class="rounded bg-red-100 px-1.5 py-0.5 text-[11px] font-semibold text-red-700" [title]="r.blockedReason || 'Blocked'">Blocked</span>
                    }
                  </div>
                </td>
                <td class="px-2 py-1.5">
                  @if (statusesOf(r.type).length) {
                    <app-status-select [id]="r.id" [status]="r.status" [options]="statusesOf(r.type)" [readOnly]="readOnly()" (changed)="changed.emit()" />
                  } @else { <span class="text-xs text-slate-400">—</span> }
                </td>
                <td class="px-2 py-1.5"><app-priority [priority]="r.priority" /></td>
                <td class="px-2 py-1.5 text-xs">
                  @if (r.type === 'TASK') { @if (r.assigneeName) { {{ r.assigneeName }} } @else { <span class="text-amber-700">Unassigned</span> } }
                </td>
                <td class="whitespace-nowrap px-2 py-1.5 text-right text-xs">
                  @if (r.type === 'TASK') {
                    @if (r.estimateHours == null) { <span class="text-amber-700">No estimate</span> } @else { {{ hours(r.estimateHours) }} }
                  } @else if (r.totalHours > 0) {
                    <span title="Done / total task hours">{{ hours(r.doneHours) }} / {{ hours(r.totalHours) }}</span>
                  } @else { <span class="text-slate-400">—</span> }
                  @if (r.type !== 'TASK' && r.unestimatedTasks > 0) {
                    <span class="ml-1 text-amber-700" [title]="r.unestimatedTasks + ' task(s) without estimate'">⚠</span>
                  }
                </td>
                <td class="px-2 py-1.5">@if (r.type !== 'TASK') { <app-progress [value]="r.progress" /> }</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class BacklogTreeComponent {
  private api = inject(Api);
  rows = input.required<BacklogRow[]>();
  allowReorder = input(false);
  readOnly = input(false);
  canSelect = input(false);
  changed = output<void>();

  readonly collapsed = signal(new Set<string>());
  readonly dragId = signal<string | null>(null);
  readonly overId = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly pending = signal(false);
  readonly selected = signal(new Set<string>());
  readonly result = signal<FormState>({});
  readonly canReorder = computed(() => this.allowReorder() && !this.readOnly());
  readonly parentOf = computed(() => new Map(this.rows().map((r) => [r.id, r.parentId])));

  /** Rows whose ancestors are all expanded. */
  readonly visible = computed(() => {
    const out: BacklogRow[] = [];
    let hideDepth: number | null = null;
    for (const r of this.rows()) {
      if (hideDepth != null && r.depth > hideDepth) continue;
      hideDepth = null;
      out.push(r);
      if (this.collapsed().has(r.id) && r.childCount > 0) hideDepth = r.depth;
    }
    return out;
  });

  statusesOf = statusesFor;
  hours = formatHours;

  expandAll(): void {
    this.collapsed.set(new Set());
  }

  clearSelection(): void {
    this.selected.set(new Set());
  }

  rowClass(r: BacklogRow): string {
    return cn(!r.matched && 'text-slate-400', this.dragId() === r.id && 'opacity-40', this.overId() === r.id && 'bg-orange-50 outline outline-2 outline-orange-300');
  }

  toggle(id: string): void {
    const next = new Set(this.collapsed());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.collapsed.set(next);
  }

  collapseAll(): void {
    this.collapsed.set(new Set(this.rows().filter((r) => r.childCount > 0).map((r) => r.id)));
  }

  dragStart(e: DragEvent, id: string): void {
    if (e.dataTransfer) {
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', id);
    }
    this.dragId.set(id);
  }

  dragOver(e: DragEvent, r: BacklogRow): void {
    const from = this.dragId();
    if (from != null && this.parentOf().get(from) === r.parentId) {
      e.preventDefault();
      this.overId.set(r.id);
    }
  }

  async drop(targetId: string): Promise<void> {
    const from = this.dragId();
    this.dragId.set(null);
    this.overId.set(null);
    const parents = this.parentOf();
    if (!from || from === targetId || parents.get(from) !== parents.get(targetId)) return;
    const parent = parents.get(from) ?? null;
    const siblings = this.rows().filter((r) => (r.parentId ?? null) === parent).map((r) => r.id);
    const without = siblings.filter((id) => id !== from);
    const insertAt = without.indexOf(targetId) + (siblings.indexOf(from) < siblings.indexOf(targetId) ? 1 : 0);
    without.splice(insertAt, 0, from);
    this.error.set(null);
    this.pending.set(true);
    try {
      await this.api.post('items/reorder', { ids: without });
      this.changed.emit();
    } catch (e) {
      this.error.set(e instanceof Error ? e.message : 'The new order was not saved.');
    } finally {
      this.pending.set(false);
    }
  }

  /** Ticking a row also ticks everything under it, and unticking clears them again. */
  toggleSelect(row: BacklogRow, on: boolean): void {
    const rows = this.rows();
    const index = rows.findIndex((r) => r.id === row.id);
    const ids = [row.id];
    for (let i = index + 1; i < rows.length && rows[i].depth > row.depth; i++) ids.push(rows[i].id);
    const next = new Set(this.selected());
    for (const id of ids) {
      if (on) next.add(id);
      else next.delete(id);
    }
    this.selected.set(next);
    this.result.set({});
  }

  selectAll(): void {
    this.selected.set(new Set(this.rows().map((r) => r.id)));
  }

  async deleteSelected(): Promise<void> {
    const ids = [...this.selected()];
    if (ids.length === 0) return;
    if (!confirm(`Delete ${ids.length} item${ids.length === 1 ? '' : 's'}? An item with children is only deleted when all of its children are ticked too. This cannot be undone.`)) return;
    this.pending.set(true);
    try {
      const r = await this.api.post<ActionResult>('items/delete', { ids });
      this.result.set({ message: r.message, details: r.details });
      this.selected.set(new Set());
      this.changed.emit();
    } catch (e) {
      this.result.set({ error: e instanceof Error ? e.message : 'Nothing was deleted.', details: e instanceof ApiError ? e.details : undefined });
    } finally {
      this.pending.set(false);
    }
  }
}

@Component({
  selector: 'app-backlog',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, BacklogTreeComponent, NewItemFormComponent],
  template: `
    <app-page-header title="Backlog" description="Epics → Features → User Stories / Bugs → Tasks for every line of business.">
      @if (data()?.canImportSheet) { <a routerLink="/sprints/import" [class]="secondaryBtn">Import from sprint planning sheet</a> }
    </app-page-header>

    <app-card sectionClass="mb-4">
      <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply(fm)" #fm>
        <select name="squad" [class]="sel" aria-label="Squad" (change)="squadPick.set($any($event.target).value)">
          <option value="">All squads</option>
          @for (s of data()?.squads ?? []; track s.id) { <option [value]="s.id" [selected]="s.id === f().squad">{{ s.name }}</option> }
        </select>
        <select name="lob" [class]="sel" aria-label="Line of Business">
          <option value="">All lines of business</option>
          @for (l of lobChoices(); track l.id) { <option [value]="l.id" [selected]="l.id === f().lob">{{ l.key }} · {{ l.name }}</option> }
        </select>
        <select name="type" [class]="sel" aria-label="Type">
          <option value="">All types</option>
          @for (t of types; track t) { <option [value]="t" [selected]="t === f().type">{{ typeLabel[t] }}</option> }
        </select>
        <select name="status" [class]="sel" aria-label="Status">
          <option value="">All statuses</option>
          @for (s of statuses; track s) { <option [value]="s" [selected]="s === f().status">{{ statusLabel[s] }}</option> }
        </select>
        <select name="assignee" [class]="sel" aria-label="Assignee">
          <option value="">Any assignee</option>
          <option value="none" [selected]="f().assignee === 'none'">Unassigned tasks</option>
          @for (m of data()?.members ?? []; track m.id) { <option [value]="m.id" [selected]="m.id === f().assignee">{{ m.name }}</option> }
        </select>
        <select name="priority" [class]="sel" aria-label="Priority">
          <option value="">Any priority</option>
          @for (p of priorities; track p) { <option [value]="p" [selected]="p === f().priority">{{ priorityLabel[p] }}</option> }
        </select>
        <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="blocked" value="1" [checked]="f().blocked === '1'" /> Blocked</label>
        <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="noEstimate" value="1" [checked]="f().noEstimate === '1'" /> No estimate</label>
        <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="done" value="1" [checked]="f().done === '1'" /> Show finished</label>
        <label class="flex max-w-full flex-wrap items-center gap-1 text-xs text-slate-500">
          Created
          <input type="date" name="from" [value]="f().from ?? ''" [class]="sel" aria-label="Created from" />
          –
          <input type="date" name="to" [value]="f().to ?? ''" [class]="sel" aria-label="Created to" />
        </label>
        <input name="q" [value]="f().q ?? ''" placeholder="Title or ID (e.g. RB-12)" [class]="sel + ' w-52'" aria-label="Search" />
        <button [class]="applyBtn">Apply</button>
        <a routerLink="/backlog" (click)="clear()" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
        <a [href]="exportHref()" download [class]="download + ' ml-auto'">Export Excel</a>
      </form>
    </app-card>

    @if (data(); as d) {
      @if (canEdit()) {
        <app-card title="New item" sectionClass="mb-4">
          @if (d.options.lobs.length === 0) {
            <app-empty>Create a line of business first. <a routerLink="/lobs" [class]="secondaryBtn + ' ml-1 px-2 py-1 text-xs'">Go to lines of business</a></app-empty>
          } @else {
            <app-new-item-form [options]="d.options" [defaultLobId]="f().lob ?? null" (added)="load()" />
          }
        </app-card>
      }

      @if (d.groups.length === 0) {
        <app-card><app-empty>No lines of business match these filters.</app-empty></app-card>
      } @else {
        <p class="mb-2 text-sm text-slate-500" aria-live="polite">{{ summary() }}</p>
        <div class="space-y-4">
          @for (g of d.groups; track g.lob.id) {
            <app-card [title]="g.lob.key + ' · ' + g.lob.name" hasActions>
              <span actions class="text-xs text-slate-500">Squad: {{ g.lob.squadName }}</span>
              @if (g.rows.length === 0) {
                <app-empty>{{ d.filtering ? 'Nothing matches the filters here.' : g.totalItems > 0 ? 'Everything here is finished. Tick “Show finished” to see it.' : 'No items yet.' }}</app-empty>
              } @else {
                <app-backlog-tree [rows]="g.rows" [allowReorder]="!d.filtering" [readOnly]="!canEdit()" [canSelect]="canDelete()" (changed)="load()" />
              }
            </app-card>
          }
        </div>
      }
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class BacklogPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly data = signal<BacklogData | null>(null);
  readonly f = signal<Filters>({});
  readonly squadPick = signal('');
  readonly canEdit = computed(() => this.session.can('backlog.edit'));
  readonly canDelete = computed(() => this.session.can('backlog.delete'));
  readonly lobChoices = computed(() => (this.data()?.lobs ?? []).filter((l) => !this.squadPick() || l.squadId === this.squadPick()));
  readonly exportHref = computed(() => `/api/export/backlog${toQuery(this.f() as Query)}`);
  readonly summary = computed(() => {
    const d = this.data();
    if (!d) return '';
    if (d.filtering) return `${d.shownCount} matching item(s) out of ${d.totalCount}. Greyed rows are parents shown for context.`;
    if (d.hideDone)
      return `${d.shownCount} open item(s); ${d.totalCount - d.shownCount} finished item(s) hidden (tick “Show finished” to see them). Greyed rows are finished parents of open work.`;
    return `${d.totalCount} item(s).`;
  });

  readonly sel = selectCls;
  readonly applyBtn = cn('rounded-lg px-3.5 py-1.5 text-sm', primaryButton);
  readonly secondaryBtn = buttonClass('secondary');
  readonly download = downloadClass;
  readonly types = TYPES;
  readonly typeLabel = TYPE_LABEL;
  readonly statuses = ALL_STATUSES;
  readonly statusLabel = STATUS_LABEL;
  readonly priorities = PRIORITIES;
  readonly priorityLabel = PRIORITY_LABEL;

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      const f: Filters = {};
      for (const k of FILTER_KEYS) {
        const v = p.get(k);
        if (v) f[k] = v;
      }
      this.f.set(f);
      this.squadPick.set(f.squad ?? '');
      void this.load();
    });
  }

  async load(): Promise<void> {
    this.data.set(await this.api.get<BacklogData>('backlog', this.f() as Query));
  }

  apply(form: HTMLFormElement): void {
    const d = new FormData(form);
    const q: Record<string, string | null> = {};
    for (const k of FILTER_KEYS) q[k] = ((d.get(k) as string | null) ?? '').trim() || null;
    void this.router.navigate([], { queryParams: q });
  }

  clear(): void {
    this.squadPick.set('');
  }
}
