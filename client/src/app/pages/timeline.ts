import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, Query, toQuery } from '../core/api';
import { fmtH, LoadBarComponent } from '../shared/sprint-ui';
import { formatDate } from '../shared/format';
import {
  BadgeComponent, CardComponent, EmptyComponent, PageHeaderComponent, Tone, applyCls, buttonClass, downloadClass, selectCls, tabClass, tableClass, tdClass, thClass,
} from '../shared/ui';

interface Common {
  squads: { id: string; name: string }[];
  lobs: { id: string; name: string; key: string; squadId: string }[];
  members: { id: string; name: string; squadIds: string[] }[];
  sprints: { id: string; name: string; lobKey: string; lobId: string; squadId: string }[];
  releases: { id: string; name: string }[];
  releasesEnabled: boolean;
  today: string;
}

type FKey = 'squad' | 'lob' | 'member' | 'sprint' | 'release' | 'only' | 'from' | 'to' | 'zoom' | 'days' | 'all' | 'showOff';
type F = Partial<Record<FKey, string>>;
const KEEP = ['squad', 'lob', 'member', 'sprint', 'release'] as const;

function readQuery(route: ActivatedRoute, keys: readonly FKey[], cb: (f: F) => void): void {
  route.queryParamMap.subscribe((p) => {
    const f: F = {};
    for (const k of keys) if (p.get(k)) f[k] = p.get(k)!;
    cb(f);
  });
}

/** Switch between the hours-per-member timeline and the daily plan, keeping the filters. */
@Component({
  selector: 'app-timeline-tabs',
  standalone: true,
  imports: [RouterLink],
  template: `<nav class="mb-4 flex flex-wrap gap-1" aria-label="Timeline views">
    <a routerLink="/timeline" [queryParams]="keep()" [class]="tab(current() === 'hours')">Hours per member</a>
    <a routerLink="/timeline/daily" [queryParams]="keep()" [class]="tab(current() === 'daily')">Daily plan: who works on what each day</a>
  </nav>`,
})
export class TimelineTabsComponent {
  current = input.required<'hours' | 'daily'>();
  filters = input<F>({});
  keep = computed(() => Object.fromEntries(KEEP.filter((k) => this.filters()[k]).map((k) => [k, this.filters()[k]])));
  tab = tabClass;
}

/** The shared filter selects (squad, line, member, sprint, release). */
@Component({
  selector: 'app-timeline-filters',
  standalone: true,
  template: `
    <select name="squad" [class]="sel" aria-label="Squad" (change)="squad.set($any($event.target).value)">
      <option value="">All squads</option>
      @for (s of c().squads; track s.id) { <option [value]="s.id" [selected]="s.id === f().squad">{{ s.name }}</option> }
    </select>
    <select name="lob" [class]="sel" aria-label="Line of Business">
      <option value="">All lines of business</option>
      @for (l of lobs(); track l.id) { <option [value]="l.id" [selected]="l.id === f().lob">{{ l.key }} · {{ l.name }}</option> }
    </select>
    <select name="member" [class]="sel" aria-label="Member">
      <option value="">All members</option>
      @for (m of members(); track m.id) { <option [value]="m.id" [selected]="m.id === f().member">{{ m.name }}</option> }
    </select>
    <select name="sprint" [class]="sel" aria-label="Sprint">
      <option value="">{{ allSprints() }}</option>
      @for (s of sprints(); track s.id) { <option [value]="s.id" [selected]="s.id === f().sprint">{{ s.lobKey }} · {{ s.name }}</option> }
    </select>
    @if (c().releasesEnabled) {
      <select name="release" [class]="sel" aria-label="Release">
        <option value="">Any release</option>
        @for (r of c().releases; track r.id) { <option [value]="r.id" [selected]="r.id === f().release">{{ r.name }}</option> }
      </select>
    }
  `,
  host: { class: 'contents' },
})
export class TimelineFiltersComponent {
  c = input.required<Common>();
  f = input.required<F>();
  allSprints = input('All open sprints');
  readonly squad = signal('');
  readonly sel = selectCls;
  // Lists follow the squad applied in the URL (as the previous version did), or the one just picked.
  private sq = computed(() => this.squad() || this.f().squad || '');
  lobs = computed(() => this.c().lobs.filter((l) => !this.sq() || l.squadId === this.sq()));
  members = computed(() => this.c().members.filter((m) => !this.sq() || m.squadIds.includes(this.sq())));
  sprints = computed(() => this.c().sprints.filter((s) => (!this.sq() || s.squadId === this.sq()) && (!this.f().lob || s.lobId === this.f().lob)));
}

// ======================= hours per member =======================

interface TaskRow {
  id: string; key: string; title: string; storyKey: string; storyTitle: string; blocked: boolean; sprintId: string; sprintName: string; sprintEnd: string; squadId: string;
  assigneeId: string | null; hours: number | null; planStart: string | null; planEnd: string | null; deadline: string; hasBaseline: boolean; slipped: boolean; problem: boolean;
  tone: Tone; label: string;
}
interface HoursData {
  common: Common; zoom: 'day' | 'week'; from: string; to: string;
  columns: { key: string; label: string; sub: string; working: boolean }[];
  memberRows: { id: string; name: string; cells: { h: number; names: string[] }[] }[];
  overloadRows: { sprintName: string; sprintId: string; memberId: string; name: string; assigned: number; capacity: number }[];
  tasks: TaskRow[]; slippedIds: string[]; totalScheduled: number; canAct: boolean;
}

@Component({
  selector: 'app-timeline',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, BadgeComponent, LoadBarComponent, TimelineTabsComponent, TimelineFiltersComponent],
  template: `
    <app-page-header title="Timeline" description="Planned dates built from each member's availability and task hours. Nothing moves until you decide.">
      <a [href]="'/api/export/timeline' + exportQuery()" [class]="download">Export Excel</a>
    </app-page-header>
    <app-timeline-tabs current="hours" [filters]="f()" />

    @if (d(); as d) {
      <app-card sectionClass="mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply(fm)" #fm>
          <app-timeline-filters [c]="d.common" [f]="f()" />
          <select name="only" [class]="sel" aria-label="Show">
            <option value="">All tasks</option>
            <option value="slipped" [selected]="f().only === 'slipped'">Only slipped / problems</option>
            <option value="overloaded" [selected]="f().only === 'overloaded'">Only overloaded members</option>
          </select>
          <label class="flex max-w-full flex-wrap items-center gap-1 text-xs text-slate-500">
            <input type="date" name="from" [value]="d.from" [class]="sel" aria-label="From" /> –
            <input type="date" name="to" [value]="d.to" [class]="sel" aria-label="To" />
          </label>
          <select name="zoom" [class]="sel" aria-label="Zoom">
            <option value="day">By day</option>
            <option value="week" [selected]="d.zoom === 'week'">By week</option>
          </select>
          <button [class]="apply_">Apply</button>
          <a routerLink="/timeline" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
        </form>
      </app-card>

      @if (d.overloadRows.length > 0) {
        <app-card [title]="'Overloaded members (' + d.overloadRows.length + ')'" sectionClass="mb-4">
          <ul class="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
            @for (o of d.overloadRows; track o.sprintId + o.memberId) {
              <li class="flex flex-wrap items-center justify-between gap-2 rounded-md border border-red-200 bg-red-50 px-3 py-2 text-sm">
                <span><strong>{{ o.name }}</strong> <a [routerLink]="['/sprints', o.sprintId]" class="text-xs text-slate-500 hover:underline">{{ o.sprintName }}</a></span>
                <app-load-bar [assigned]="o.assigned" [capacity]="o.capacity" />
              </li>
            }
          </ul>
        </app-card>
      }

      <app-card title="Scheduled hours per member" sectionClass="mb-4">
        @if (d.memberRows.length === 0) {
          <app-empty>No scheduled tasks. Plan stories into a sprint, assign tasks to members and give them hour estimates.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table class="border-separate border-spacing-0.5 text-xs" aria-label="Scheduled hours per member">
              <thead><tr>
                <th class="sticky left-0 z-10 min-w-36 bg-white px-2 py-1 text-left font-semibold text-slate-600">Member</th>
                @for (c of d.columns; track c.key) {
                  <th [class]="'min-w-9 rounded px-1 py-1 text-center font-medium ' + (c.working ? 'bg-slate-100 text-slate-700' : 'bg-slate-200 text-slate-400')">
                    <div>{{ c.label }}</div><div class="text-[10px] font-normal">{{ c.sub }}</div>
                  </th>
                }
              </tr></thead>
              <tbody>
                @for (r of d.memberRows; track r.id) {
                  <tr>
                    <th class="sticky left-0 z-10 bg-white px-2 py-1 text-left font-medium text-slate-800">{{ r.name }}</th>
                    @for (cell of r.cells; track $index) {
                      <td [attr.title]="cell.names.length ? cell.names.join('\\n') : null"
                        [class]="'h-8 min-w-9 rounded text-center' + (!d.columns[$index].working ? ' bg-slate-100' : '') + (cell.h > 0 ? ' font-medium text-slate-900' : '')"
                        [style.background-color]="cell.h > 0 ? shade(cell.h, d.zoom) : null">{{ cell.h > 0 ? cell.h : '' }}</td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        <p class="mt-2 text-xs text-slate-500">Hours planned per {{ d.zoom }}. Darker means busier. Greyed days are weekends or holidays. Hover a cell to see the tasks.</p>
      </app-card>

      <app-card [title]="'Tasks (' + d.tasks.length + ')'" hasActions>
        @if (d.canAct && d.slippedIds.length > 0) {
          <button actions type="button" [class]="small" [disabled]="busy()" (click)="accept(d.slippedIds)">Accept all {{ d.slippedIds.length }} new date(s)</button>
        }
        @if (message(); as m) { <p [attr.role]="m.error ? 'alert' : 'status'" [class]="'mb-2 text-sm ' + (m.error ? 'text-red-600' : 'text-green-700')">{{ m.text }}</p> }
        @if (d.tasks.length === 0) {
          <app-empty>No open tasks in planned or active sprints match these filters.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr>
                <th [class]="th">Task</th><th [class]="th">Sprint</th><th [class]="th">Assignee</th><th [class]="th">Hours</th><th [class]="th">Planned</th>
                <th [class]="th">Deadline</th><th [class]="th">Status</th><th [class]="th">Your action</th>
              </tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (t of d.tasks; track t.id) {
                  <tr [class]="t.problem ? 'bg-red-50/40' : ''" [attr.data-task]="t.key">
                    <td [class]="td">
                      <a [routerLink]="['/items', t.id]" class="font-mono text-xs text-slate-500 hover:underline">{{ t.key }}</a>&nbsp;<a [routerLink]="['/items', t.id]" class="hover:underline">{{ t.title }}</a>
                      @if (t.storyKey) { <div class="text-xs text-slate-400">{{ t.storyKey }} {{ t.storyTitle }}</div> }
                      @if (t.blocked) { <app-badge tone="red">Blocked</app-badge> }
                    </td>
                    <td [class]="td + ' text-xs'"><a [routerLink]="['/sprints', t.sprintId]" class="hover:underline">{{ t.sprintName }}</a><div class="text-slate-400">ends {{ fmt(t.sprintEnd) }}</div></td>
                    <td [class]="td">
                      <select aria-label="Assignee" [disabled]="!d.canAct || busy()" (change)="assign(t, $any($event.target))" class="max-w-[9rem] rounded-md border border-slate-300 bg-white px-1.5 py-1 text-xs">
                        <option value="">Unassigned</option>
                        @for (m of squadMembers(d, t.squadId); track m.id) { <option [value]="m.id" [selected]="m.id === t.assigneeId">{{ m.name }}</option> }
                      </select>
                    </td>
                    <td [class]="td">
                      <span class="inline-flex items-center gap-1">
                        <input aria-label="Estimate in hours" type="number" min="0" max="1000" step="0.25" [value]="t.hours ?? ''" [disabled]="!d.canAct || busy()"
                          (blur)="estimate(t, $any($event.target))" class="w-16 rounded-md border border-slate-300 px-1.5 py-1 text-xs" />
                        <span class="text-xs text-slate-500">h</span>
                      </span>
                    </td>
                    <td [class]="td + ' whitespace-nowrap text-xs'">{{ t.planStart && t.planEnd ? fmt(t.planStart) + ' → ' + fmt(t.planEnd) : '—' }}</td>
                    <td [class]="td + ' whitespace-nowrap text-xs'">{{ fmt(t.deadline) }}@if (t.hasBaseline) { <div class="text-slate-400">baseline</div> }</td>
                    <td [class]="td"><app-badge [tone]="t.tone">{{ t.label }}</app-badge></td>
                    <td [class]="td">
                      @if (d.canAct) {
                        <div class="flex flex-wrap items-center gap-1">
                          @if (t.slipped && t.planEnd) { <button type="button" [class]="small" [disabled]="busy()" (click)="accept([t.id])">Accept new date</button> }
                          @if (t.slipped) { <button type="button" [class]="small" [disabled]="busy()" (click)="nextSprint(t)">Move to next sprint</button> }
                          @if (t.hasBaseline) { <button type="button" [class]="small" [disabled]="busy()" (click)="resetBaseline(t)">Reset baseline</button> }
                          @if (t.slipped) { <span class="text-[11px] text-slate-400">or reassign / re-estimate</span> }
                        </div>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        <p class="mt-3 text-xs text-slate-500">
          Tasks are scheduled in sprint, story and task order, using only the assignee's available hours (no dependencies). A task slips when it would finish after its deadline: the sprint end, or the baseline you accepted earlier.
          Choose what to do: reassign, change the estimate, move the story to the next sprint, or accept the new date as the baseline.
        </p>
      </app-card>
      <p class="mt-2 text-xs text-slate-400">Showing {{ fmt(d.from) }} – {{ fmt(d.to) }} · total scheduled {{ h(d.totalScheduled) }}</p>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class TimelinePage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<HoursData | null>(null);
  readonly f = signal<F>({});
  readonly busy = signal(false);
  readonly message = signal<{ text: string; error: boolean } | null>(null);
  readonly exportQuery = computed(() => {
    const d = this.d();
    return toQuery({ ...this.f(), zoom: d?.zoom ?? this.f().zoom } as Query);
  });
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly download = downloadClass;
  readonly small = buttonClass('secondary', 'px-2 py-1 text-xs');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  fmt = formatDate;
  h = fmtH;

  constructor() {
    readQuery(this.route, [...KEEP, 'only', 'from', 'to', 'zoom'], (f) => {
      this.f.set(f);
      this.message.set(null);
      void this.load();
    });
  }

  async load(): Promise<void> {
    this.d.set(await this.api.get<HoursData>('timeline', this.f() as Query));
  }

  apply(form: HTMLFormElement): void {
    const v = new FormData(form);
    const q: Record<string, string | null> = {};
    for (const k of [...KEEP, 'only', 'from', 'to', 'zoom'] as FKey[]) q[k] = ((v.get(k) as string | null) ?? '').trim() || null;
    void this.router.navigate([], { queryParams: q });
  }

  shade(h: number, zoom: string): string {
    const alpha = Math.min(1, h / (zoom === 'week' ? 32 : 8));
    return `rgba(234, 88, 12, ${0.15 + alpha * 0.55})`;
  }

  squadMembers(d: HoursData, squadId: string) {
    return d.common.members.filter((m) => m.squadIds.includes(squadId));
  }

  private async act(fn: () => Promise<unknown>, onFail?: () => void, done?: string): Promise<void> {
    this.busy.set(true);
    this.message.set(null);
    try {
      const r = (await fn()) as { message?: string } | undefined;
      await this.load();
      const text = done ?? r?.message;
      if (text) this.message.set({ text, error: false });
    } catch (e) {
      onFail?.();
      this.message.set({ text: e instanceof Error ? e.message : 'This change was not saved. You may be signed out, or this is a view-only account.', error: true });
    } finally {
      this.busy.set(false);
    }
  }

  assign(t: TaskRow, el: HTMLSelectElement): Promise<void> {
    return this.act(() => this.api.put(`items/${t.id}/assignee`, { memberId: el.value || null }), () => (el.value = t.assigneeId ?? ''));
  }

  estimate(t: TaskRow, el: HTMLInputElement): Promise<void> {
    const n = el.value === '' ? null : Number(el.value);
    if (n === t.hours || Number.isNaN(n)) return Promise.resolve();
    return this.act(() => this.api.put(`items/${t.id}/estimate`, { hours: n }), () => (el.value = t.hours == null ? '' : String(t.hours)));
  }

  accept(ids: string[]): Promise<void> {
    return this.act(() => this.api.post('baselines/accept', { taskIds: ids }));
  }

  resetBaseline(t: TaskRow): Promise<void> {
    return this.act(() => this.api.delete(`baselines/${t.id}`));
  }

  nextSprint(t: TaskRow): Promise<void> {
    return this.act(() => this.api.post(`items/${t.id}/next-sprint`, {}));
  }
}

// ======================= daily plan =======================

interface DayItem { id: string; key: string; title: string; hours: number; totalHours: number | null; status: string; blocked: boolean; done: boolean; sprintName: string }
interface DayCell { iso: string; stories: { storyId: string | null; storyKey: string; storyTitle: string; items: DayItem[]; hours: number }[]; hours: number; off: 'weekend' | 'holiday' | 'leave' | null }
interface DailyData {
  common: Common; from: string; n: number; dayOptions: number[];
  days: { iso: string; label: string; full: string }[];
  weekStart: string;
  rows: { memberId: string; name: string; days: DayCell[]; hours: number; taskCount: number }[];
  pausedSprints: string[];
}

const OFF_LABEL = { weekend: 'Weekend', holiday: 'Holiday', leave: 'On leave' } as const;

@Component({
  selector: 'app-daily-plan',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, TimelineTabsComponent, TimelineFiltersComponent],
  template: `
    <app-page-header title="Timeline" description="What each team member works on every day: the user story and the tasks, planned from their hours and availability.">
      @if (d(); as d) { <a [href]="'/api/export/daily-plan' + exportQuery()" [class]="download">Export Excel</a> }
    </app-page-header>
    <app-timeline-tabs current="daily" [filters]="f()" />

    @if (d(); as d) {
      <app-card sectionClass="mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply(fm)" #fm>
          <app-timeline-filters [c]="d.common" [f]="f()" allSprints="All sprints" />
          <label class="flex items-center gap-1 text-xs text-slate-500">From <input type="date" name="from" [value]="d.from" [class]="sel" aria-label="From" /></label>
          <select name="days" [class]="sel" aria-label="Number of days">
            @for (n of d.dayOptions; track n) { <option [value]="n" [selected]="n === d.n">{{ n === 1 ? '1 day' : n + ' days' }}</option> }
          </select>
          <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="all" value="1" [checked]="f().all === '1'" /> Members with no work</label>
          <label class="flex items-center gap-1 text-sm text-slate-700"><input type="checkbox" name="showOff" value="1" [checked]="f().showOff === '1'" /> Weekends and holidays</label>
          <button [class]="apply_">Apply</button>
          <a routerLink="/timeline/daily" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
        </form>
        <div class="mt-3 flex flex-wrap gap-2 text-sm">
          @for (x of quick(); track x.label) {
            <a routerLink="/timeline/daily" [queryParams]="x.q" class="rounded-md border border-slate-300 px-2.5 py-1 text-slate-700 hover:bg-slate-50">{{ x.label }}</a>
          }
        </div>
      </app-card>

      @if (d.pausedSprints.length > 0) {
        <p class="mb-4 rounded-md bg-amber-50 px-3 py-2 text-sm text-amber-900">Paused, so their tasks are not planned: {{ d.pausedSprints.join(', ') }}.</p>
      }

      <app-card [title]="d.days[0].full + (d.days.length > 1 ? ' – ' + d.days[d.days.length - 1].full : '') + ' · ' + d.rows.length + ' member(s)'">
        @if (d.rows.length === 0) {
          <app-empty>No work is planned in this period. Assign tasks to members, give them hours, and plan their stories into a sprint.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table class="border-collapse text-left" aria-label="Daily plan">
              <thead><tr>
                <th class="sticky left-0 z-10 min-w-36 border border-slate-100 bg-white px-2 py-2 text-xs font-semibold uppercase tracking-wide text-slate-500">Member</th>
                @for (day of d.days; track day.iso) {
                  <th [class]="'border border-slate-100 px-2 py-2 text-xs font-semibold ' + (day.iso === d.common.today ? 'bg-orange-100 text-orange-800' : 'bg-slate-50 text-slate-600')">
                    {{ day.label }}{{ day.iso === d.common.today ? ' · today' : '' }}
                  </th>
                }
              </tr></thead>
              <tbody>
                @for (r of d.rows; track r.memberId) {
                  <tr>
                    <th class="sticky left-0 z-10 border border-slate-100 bg-white px-2 py-2 align-top text-sm font-medium text-slate-800">
                      {{ r.name }}<div class="text-xs font-normal text-slate-500">{{ r.hours }}h · {{ r.taskCount }} task(s)</div>
                    </th>
                    @for (c of r.days; track c.iso) {
                      @if (c.off && c.stories.length === 0) {
                        <td class="min-w-48 border border-slate-100 bg-slate-100 p-2 text-center align-top text-xs text-slate-400">{{ off[c.off] }}</td>
                      } @else {
                        <td [class]="'min-w-52 border border-slate-100 p-2 align-top text-sm' + (c.iso === d.common.today ? ' bg-orange-50/40' : '') + (c.off ? ' bg-slate-50' : '')">
                          @if (c.off) { <div class="mb-1 text-[11px] font-medium uppercase text-slate-400">{{ off[c.off] }}</div> }
                          @if (c.stories.length === 0) {
                            <span class="text-xs text-slate-300">No task planned</span>
                          } @else {
                            <div class="space-y-2">
                              @for (s of c.stories; track s.storyId ?? 'none') {
                                <div>
                                  <div class="truncate text-xs font-semibold text-slate-700" [title]="s.storyTitle">
                                    @if (s.storyId) {
                                      <a [routerLink]="['/items', s.storyId]" class="hover:underline"><span class="font-mono text-[11px] font-normal text-slate-500">{{ s.storyKey }}</span> {{ s.storyTitle }}</a>
                                    } @else { Tasks without a story }
                                  </div>
                                  <ul class="mt-0.5 space-y-0.5 border-l border-slate-200 pl-2">
                                    @for (i of s.items; track i.id) {
                                      <li class="flex items-start gap-1.5">
                                        <span [class]="'mt-1.5 h-2 w-2 shrink-0 rounded-full ' + (i.done ? 'bg-green-500' : i.status === 'IN_PROGRESS' ? 'bg-amber-500' : 'bg-slate-300')"
                                          [title]="i.done ? 'Finished this day' : i.status === 'IN_PROGRESS' ? 'In progress' : 'Planned'"></span>
                                        <span class="min-w-0">
                                          <a [routerLink]="['/items', i.id]" [class]="'hover:underline' + (i.done ? ' text-slate-400 line-through' : '')"><span class="font-mono text-[11px] text-slate-500">{{ i.key }}</span> {{ i.title }}</a>
                                          <span class="ml-1 whitespace-nowrap text-xs text-slate-500">{{ itemHours(i) }}</span>
                                          @if (i.blocked) { <span class="ml-1 rounded bg-red-100 px-1 text-[10px] font-semibold text-red-700">Blocked</span> }
                                        </span>
                                      </li>
                                    }
                                  </ul>
                                </div>
                              }
                              @if (c.hours > 0) { <div class="border-t border-slate-100 pt-1 text-right text-[11px] text-slate-500">{{ c.hours }}h planned</div> }
                            </div>
                          }
                        </td>
                      }
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        <p class="mt-3 text-xs text-slate-500">
          Each day lists the user story and, under it, the tasks planned for that person with the hours for that day. Dates come from each task's hours and the person's availability, in sprint, story and task order.
          Grey dot = planned, amber = in progress, green = finished that day.
        </p>
      </app-card>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class DailyPlanPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<DailyData | null>(null);
  readonly f = signal<F>({});
  readonly off = OFF_LABEL;
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly download = downloadClass;
  private keep = computed(() => {
    const f = this.f();
    return Object.fromEntries(([...KEEP, 'all', 'showOff'] as FKey[]).filter((k) => f[k]).map((k) => [k, f[k]!]));
  });
  readonly exportQuery = computed(() => toQuery({ ...this.keep(), from: this.d()?.from, days: String(this.d()?.n ?? 7) }));
  readonly quick = computed(() => {
    const d = this.d();
    if (!d) return [];
    const plus7 = (iso: string) => {
      const x = new Date(iso + 'T00:00:00Z');
      x.setUTCDate(x.getUTCDate() + 7);
      return x.toISOString().slice(0, 10);
    };
    const k = this.keep();
    return [
      { label: 'Today', q: { ...k, from: d.common.today, days: '1' } },
      { label: 'This week', q: { ...k, from: d.weekStart, days: '7' } },
      { label: 'Next 7 days', q: { ...k, from: d.common.today, days: '7' } },
      { label: 'Next week', q: { ...k, from: plus7(d.weekStart), days: '7' } },
    ];
  });

  constructor() {
    readQuery(this.route, [...KEEP, 'from', 'days', 'all', 'showOff'], (f) => {
      this.f.set(f);
      void this.api.get<DailyData>('timeline/daily', f as Query).then((d) => this.d.set(d));
    });
  }

  apply(form: HTMLFormElement): void {
    const v = new FormData(form);
    const q: Record<string, string | null> = {};
    for (const k of [...KEEP, 'from', 'days', 'all', 'showOff'] as FKey[]) q[k] = ((v.get(k) as string | null) ?? '').trim() || null;
    void this.router.navigate([], { queryParams: q });
  }

  itemHours(i: DayItem): string {
    if (i.done) return i.hours ? `${i.hours}h done` : 'done';
    const part = i.totalHours != null && i.hours < i.totalHours - 0.01 ? ` of ${i.totalHours}h` : '';
    return `${i.hours}h${part}`;
  }
}
