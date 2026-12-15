import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { Health, HealthBadgeComponent, LoadBarComponent, SprintState, SprintStateBadgeComponent, fmtH } from '../shared/sprint-ui';
import { CardComponent, EmptyComponent, PageHeaderComponent, applyCls, selectCls } from '../shared/ui';
import { ItemStatus, ItemType, PRIORITY_LABEL, Priority, STATUS_LABEL, StatusSelectComponent, TypeBadgeComponent } from '../shared/work-items';

interface BoardCard {
  id: string; key: string; title: string; type: ItemType; status: ItemStatus; priority: Priority; assigneeId: string | null; assigneeName: string | null;
  hours: number | null; blocked: boolean; parentLabel: string; statuses: ItemStatus[];
}
interface BoardColumn { id: string; title: string; sub: string | null }
interface BoardData {
  common: {
    squads: { id: string; name: string }[]; lobs: { id: string; name: string; key: string; squadId: string }[]; sprintOptions: { id: string; label: string }[];
    members: { id: string; name: string }[]; level: 'tasks' | 'stories'; group: 'status' | 'member';
  };
  sprint: {
    id: string; name: string; lobKey: string; squadName: string; state: SprintState; health: Health; pauseReason: string | null;
    doneHours: number; currentHours: number; totalCapacity: number; remainingHours: number; blockedTasks: number;
  } | null;
  scopeOptions?: { id: string; label: string }[];
  cards?: BoardCard[];
  columns?: BoardColumn[];
  totalRows?: number;
}

const KEYS = ['squad', 'lob', 'sprint', 'level', 'group', 'assignee', 'parentType', 'blocked', 'q', 'scope'] as const;
const PRIORITY_DOT: Record<Priority, string> = { HIGH: 'bg-red-500', MEDIUM: 'bg-amber-400', LOW: 'bg-slate-300' };

@Component({
  selector: 'app-board',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, HealthBadgeComponent, LoadBarComponent, SprintStateBadgeComponent, StatusSelectComponent, TypeBadgeComponent],
  template: `
    <app-page-header title="Sprint Board" [description]="d()?.sprint ? d()!.sprint!.lobKey + ' · ' + d()!.sprint!.name + ' · ' + d()!.sprint!.squadName : null">
      @if (d()?.sprint; as s) {
        <div class="flex items-center gap-2">
          <app-sprint-state [state]="s.state" />
          @if (s.state !== 'PLANNED') { <app-health-badge [health]="s.health" /> }
          <a [routerLink]="['/sprints', s.id]" class="text-sm text-orange-700 hover:underline">Open sprint</a>
        </div>
      }
    </app-page-header>

    <app-card sectionClass="mb-4">
      <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply(fm)" #fm>
        <select name="squad" [class]="sel" aria-label="Squad" (change)="squadPick.set($any($event.target).value)">
          <option value="">All squads</option>
          @for (s of d()?.common?.squads ?? []; track s.id) { <option [value]="s.id" [selected]="s.id === f().squad">{{ s.name }}</option> }
        </select>
        <select name="lob" [class]="sel" aria-label="Line of Business">
          <option value="">All lines of business</option>
          @for (l of lobChoices(); track l.id) { <option [value]="l.id" [selected]="l.id === f().lob">{{ l.key }} · {{ l.name }}</option> }
        </select>
        <select name="sprint" [class]="sel" aria-label="Sprint">
          @for (s of d()?.common?.sprintOptions ?? []; track s.id) { <option [value]="s.id" [selected]="s.id === d()?.sprint?.id">{{ s.label }}</option> }
        </select>
        <select name="level" [class]="sel" aria-label="Show">
          <option value="tasks" [selected]="level() === 'tasks'">Tasks</option>
          <option value="stories" [selected]="level() === 'stories'">Stories and bugs</option>
        </select>
        <select name="group" [class]="sel" aria-label="Group by">
          <option value="status" [selected]="group() === 'status'">Columns: status</option>
          <option value="member" [selected]="group() === 'member'">Columns: member (tasks)</option>
        </select>
        <select name="assignee" [class]="sel" aria-label="Assignee">
          <option value="">Any assignee</option>
          <option value="none" [selected]="f().assignee === 'none'">Unassigned</option>
          @for (m of d()?.common?.members ?? []; track m.id) { <option [value]="m.id" [selected]="m.id === f().assignee">{{ m.name }}</option> }
        </select>
        <select name="parentType" [class]="sel" aria-label="Story or bug">
          <option value="">Stories and bugs</option>
          <option value="STORY" [selected]="f().parentType === 'STORY'">Stories only</option>
          <option value="BUG" [selected]="f().parentType === 'BUG'">Bugs only</option>
        </select>
        <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="blocked" value="1" [checked]="f().blocked === '1'" /> Blocked</label>
        <input name="q" [value]="f().q ?? ''" placeholder="Title or ID" [class]="sel + ' w-36'" aria-label="Search" />
        <button [class]="apply_">Apply</button>
        <a routerLink="/board" (click)="squadPick.set('')" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
      </form>
    </app-card>

    @if (!d()) {
      <p class="text-sm text-slate-500">Loading…</p>
    } @else if (!d()!.sprint) {
      <app-card><app-empty>No sprint to show. <a routerLink="/sprints" class="text-orange-700 underline">Create a sprint</a> first.</app-empty></app-card>
    } @else {
      @if (d()!.sprint; as s) {
        @if (s.state === 'PAUSED') {
          <p role="status" class="mb-4 rounded-md bg-amber-50 px-3 py-2 text-sm text-amber-900">
            This sprint is paused{{ s.pauseReason ? ': ' + s.pauseReason : '' }}. You can still move cards, but its tasks are not scheduled until it resumes.
          </p>
        }
        <app-card sectionClass="mb-4">
          <div class="flex flex-wrap items-center gap-x-8 gap-y-2 text-sm">
            <div><span class="mr-1 text-slate-500">Done</span> <strong>{{ h(s.doneHours) }}</strong> of <strong>{{ h(s.currentHours) }}</strong> planned</div>
            <div><span class="mr-1 text-slate-500">Capacity</span> <strong>{{ h(s.totalCapacity) }}</strong></div>
            <div class="flex items-center gap-2"><span class="mr-1 text-slate-500">Load</span> <app-load-bar [assigned]="s.currentHours" [capacity]="s.totalCapacity" /></div>
            <div><span class="mr-1 text-slate-500">Remaining</span> <strong>{{ h(s.remainingHours) }}</strong></div>
            <div><span class="mr-1 text-slate-500">Blocked</span> <strong>{{ s.blockedTasks }}</strong></div>
          </div>
          <div class="mt-3 h-2 overflow-hidden rounded-full bg-slate-200" aria-hidden="true">
            <div class="h-full bg-orange-500" [style.width.%]="s.currentHours > 0 ? min(100, (s.doneHours / s.currentHours) * 100) : 0"></div>
          </div>
          @if ((d()!.scopeOptions?.length ?? 0) > 0) {
            <form class="mt-3 flex flex-wrap items-center gap-2 text-xs text-slate-500" (submit)="$event.preventDefault(); setScope(sc.value)">
              Epic / Feature:
              <select #sc name="scope" [class]="sel + ' max-w-full'">
                <option value="">All</option>
                @for (o of d()!.scopeOptions!; track o.id) { <option [value]="o.id" [selected]="o.id === f().scope">{{ o.label }}</option> }
              </select>
              <button class="rounded-md border border-slate-300 px-2 py-1">Filter</button>
            </form>
          }
        </app-card>
      }

      @if (cards().length === 0) {
        <app-card><app-empty>{{ d()!.totalRows === 0 ? 'This sprint has no items yet.' : 'Nothing matches the filters.' }}</app-empty></app-card>
      } @else {
        @if (error()) { <p role="alert" class="mb-2 rounded-md bg-red-50 px-3 py-2 text-sm text-red-700">{{ error() }}</p> }
        <div class="flex gap-3 overflow-x-auto pb-2">
          @for (col of d()!.columns ?? []; track col.id) {
            <section [attr.aria-label]="col.title" (dragover)="over($event, col.id)" (dragleave)="overCol() === col.id && overCol.set(null)" (drop)="$event.preventDefault(); drop(col.id)"
              [class]="'flex w-72 shrink-0 flex-col rounded-lg border ' + (overCol() === col.id ? 'border-orange-400 bg-orange-50' : 'border-slate-200 bg-slate-50') + (dragging() && !canDrop(dragging()!, col.id) ? ' opacity-50' : '')">
              <header class="flex items-center justify-between border-b border-slate-200 px-3 py-2">
                <div>
                  <h3 class="text-sm font-semibold text-slate-800">{{ col.title }}</h3>
                  @if (col.sub) { <div class="text-[11px] text-slate-500">{{ col.sub }}</div> }
                </div>
                <div class="text-right text-xs text-slate-500">
                  <div>{{ inCol(col.id).length }} item(s)</div>
                  @if (colHours(col.id) > 0) { <div>{{ colHours(col.id) }}h</div> }
                </div>
              </header>
              <div class="min-h-24 flex-1 space-y-2 p-2">
                @for (c of inCol(col.id); track c.id) {
                  <article [draggable]="canMove()" (dragstart)="start($event, c.id)" (dragend)="dragId.set(null); overCol.set(null)" [attr.data-card]="c.key"
                    [class]="(canMove() ? 'cursor-grab ' : '') + 'rounded-md border bg-white p-2 shadow-sm ' + (c.blocked ? 'border-red-300' : 'border-slate-200') + (dragId() === c.id ? ' opacity-40' : '')">
                    <div class="mb-1 flex items-center gap-1.5 text-xs">
                      <app-type-badge [type]="c.type" [short]="true" />
                      <a [routerLink]="['/items', c.id]" class="font-mono text-slate-500 hover:underline">{{ c.key }}</a>
                      <span [class]="'ml-auto h-2 w-2 rounded-full ' + dot[c.priority]" [title]="priorityLabel[c.priority] + ' priority'"></span>
                      @if (c.blocked) { <span class="rounded bg-red-100 px-1 text-[10px] font-semibold text-red-700">Blocked</span> }
                    </div>
                    <a [routerLink]="['/items', c.id]" class="block text-sm text-slate-900 hover:underline">{{ c.title }}</a>
                    @if (c.parentLabel) { <div class="mt-0.5 truncate text-[11px] text-slate-400" [title]="c.parentLabel">{{ c.parentLabel }}</div> }
                    <div class="mt-2 flex items-center justify-between gap-2 text-xs text-slate-600">
                      <span>@if (c.type === 'TASK') { @if (c.assigneeName) { {{ c.assigneeName }} } @else { <span class="text-amber-700">Unassigned</span> } }</span>
                      <span>@if (c.hours != null) { {{ c.hours }}h } @else if (c.type === 'TASK') { <span class="text-amber-700">No estimate</span> }</span>
                    </div>
                    @if (group() === 'member' && c.statuses.length > 0) {
                      <div class="mt-2"><app-status-select [id]="c.id" [status]="c.status" [options]="c.statuses" [readOnly]="!canMove()" (changed)="setStatus(c.id, $event)" /></div>
                    }
                  </article>
                }
                @if (inCol(col.id).length === 0) { <p class="py-4 text-center text-xs text-slate-400">Nothing here</p> }
              </div>
            </section>
          }
        </div>
        @if (canMove()) { <p class="mt-2 text-xs text-slate-500">Drag a card to {{ group() === 'status' ? 'change its status' : 'assign a task to a member' }}.</p> }
      }
    }
  `,
})
export class BoardPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly d = signal<BoardData | null>(null);
  readonly f = signal<Partial<Record<(typeof KEYS)[number], string>>>({});
  readonly squadPick = signal('');
  readonly cards = signal<BoardCard[]>([]);
  readonly dragId = signal<string | null>(null);
  readonly overCol = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly canMove = computed(() => this.session.can('board.move'));
  readonly level = computed(() => this.d()?.common.level ?? 'tasks');
  readonly group = computed(() => this.d()?.common.group ?? 'status');
  readonly dragging = computed(() => this.cards().find((c) => c.id === this.dragId()) ?? null);
  readonly lobChoices = computed(() => (this.d()?.common.lobs ?? []).filter((l) => !this.squadPick() || l.squadId === this.squadPick()));
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly dot = PRIORITY_DOT;
  readonly priorityLabel = PRIORITY_LABEL;
  h = fmtH;
  min = Math.min;

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      const f: Partial<Record<(typeof KEYS)[number], string>> = {};
      for (const k of KEYS) if (p.get(k)) f[k] = p.get(k)!;
      this.f.set(f);
      this.squadPick.set(f.squad ?? '');
      void this.load();
    });
  }

  async load(): Promise<void> {
    const data = await this.api.get<BoardData>('board', this.f());
    this.d.set(data);
    this.cards.set(data.cards ?? []);
    this.error.set(null);
  }

  apply(form: HTMLFormElement): void {
    const v = new FormData(form);
    const q: Record<string, string | null> = {};
    for (const k of KEYS) q[k] = ((v.get(k) as string | null) ?? '').trim() || null;
    q['scope'] = this.f().scope ?? null;
    void this.router.navigate([], { queryParams: q });
  }

  setScope(scope: string): void {
    void this.router.navigate([], { queryParams: { scope: scope || null, sprint: this.d()?.sprint?.id ?? null }, queryParamsHandling: 'merge' });
  }

  columnOf(c: BoardCard): string {
    return this.group() === 'status' ? c.status : (c.assigneeId ?? 'none');
  }

  inCol(col: string): BoardCard[] {
    return this.cards().filter((c) => this.columnOf(c) === col);
  }

  colHours(col: string): number {
    return Math.round(this.inCol(col).reduce((s, c) => s + (c.hours ?? 0), 0) * 100) / 100;
  }

  canDrop(card: BoardCard, col: string): boolean {
    return this.group() === 'status' ? card.statuses.includes(col as ItemStatus) : card.type === 'TASK';
  }

  start(e: DragEvent, id: string): void {
    if (!e.dataTransfer) return;
    e.dataTransfer.effectAllowed = 'move';
    e.dataTransfer.setData('text/plain', id);
    this.dragId.set(id);
  }

  over(e: DragEvent, col: string): void {
    const card = this.dragging();
    if (card && this.canDrop(card, col)) {
      e.preventDefault();
      this.overCol.set(col);
    }
  }

  async drop(col: string): Promise<void> {
    const card = this.dragging();
    this.dragId.set(null);
    this.overCol.set(null);
    if (!card || this.columnOf(card) === col) return;
    const status = this.group() === 'status';
    if (!this.canDrop(card, col)) {
      this.error.set(status ? `${card.key} cannot be moved to ${STATUS_LABEL[col as ItemStatus]}.` : 'Only tasks can be assigned.');
      return;
    }
    this.error.set(null);
    const before = this.cards();
    const names = new Map((this.d()?.columns ?? []).map((c) => [c.id, c.title]));
    this.cards.set(
      before.map((c) =>
        c.id !== card.id ? c
          : status ? { ...c, status: col as ItemStatus }
          : { ...c, assigneeId: col === 'none' ? null : col, assigneeName: col === 'none' ? null : (names.get(col) ?? null) },
      ),
    );
    try {
      if (status) await this.api.put(`items/${card.id}/status`, { status: col });
      else await this.api.put(`items/${card.id}/assignee`, { memberId: col === 'none' ? null : col });
      await this.load();
    } catch (e) {
      this.cards.set(before);
      this.error.set(e instanceof Error ? e.message : 'This change was not saved. You may be signed out, or this is a view-only account.');
    }
  }

  setStatus(id: string, status: ItemStatus): void {
    this.cards.set(this.cards().map((c) => (c.id === id ? { ...c, status } : c)));
  }
}
