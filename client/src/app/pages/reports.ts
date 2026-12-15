import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, toQuery } from '../core/api';
import { BarSeries, BurndownChartComponent, GroupedBarsComponent } from '../shared/charts';
import { formatDate } from '../shared/format';
import { Health, HealthBadgeComponent, HealthPartsComponent, LoadBarComponent, SprintState, SprintStateBadgeComponent, fmtH } from '../shared/sprint-ui';
import { BadgeComponent, CardComponent, EmptyComponent, PageHeaderComponent, StatComponent, applyCls, selectCls, tabClass, tableClass, tdClass, thClass } from '../shared/ui';

interface Options {
  squads: { id: string; name: string }[];
  lobs: { id: string; name: string; key: string; squadId: string }[];
  sprints: { id: string; name: string; lobKey: string; lobId: string; squadId: string; state: SprintState }[];
  members: { id: string; name: string; squadIds: string[] }[];
  releases: { id: string; name: string }[];
  releasesEnabled: boolean;
  today: string;
}
type Row = Record<string, string | number | null>;

const KEYS = ['squad', 'lob', 'sprint', 'last', 'from', 'to', 'member', 'release', 'type'] as const;
type Key = (typeof KEYS)[number];
type Filters = Partial<Record<Key, string>>;

/** Reads the filter form into the address (empty fields left out). */
function formQuery(form: HTMLFormElement, keys: readonly string[]): Record<string, string | null> {
  const v = new FormData(form);
  return Object.fromEntries(keys.map((k) => [k, ((v.get(k) as string | null) ?? '').trim() || null]));
}

// ------------------------------------------------------------------ Reports

interface ReportsData {
  options: Options;
  reports: { id: string; label: string }[];
  report: string;
  canExport: boolean;
  description: string;
  sprintCount: number;
  table: { id: string; title: string; description: string; columns: { key: string; label: string; numeric: boolean }[]; rows: Row[] };
  healthChart: Row[];
  burndown: { date: string; ideal: number; actual: number | null }[] | null;
  burndownLabel: string | null;
  charts: { velocity: Row[]; load: Row[]; productivity: Row[]; quality: Row[] };
}

const LEVEL: Record<string, string> = { green: 'bg-green-100 text-green-800', amber: 'bg-amber-100 text-amber-800', red: 'bg-red-100 text-red-700' };

@Component({
  selector: 'app-reports',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, GroupedBarsComponent, BurndownChartComponent],
  template: `
    @if (d(); as d) {
      <app-page-header title="Reports" [description]="d.description">
        <div class="no-print flex flex-wrap gap-2">
          @if (d.canExport) {
            <a [href]="'/api/export/report' + exportQuery(d.report)" [class]="outline">Export this report (Excel)</a>
            <a [href]="'/api/export/report' + exportQuery('all')" [class]="outline">Export all (Excel)</a>
          }
          <button type="button" [class]="outline" (click)="print()">Print</button>
        </div>
      </app-page-header>

      <app-card sectionClass="no-print mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply($any($event.target))">
          <select name="squad" [class]="sel" aria-label="Squad">
            <option value="">All squads</option>
            @for (s of d.options.squads; track s.id) { <option [value]="s.id" [selected]="s.id === f().squad">{{ s.name }}</option> }
          </select>
          <select name="lob" [class]="sel" aria-label="Line of Business">
            <option value="">All lines of business</option>
            @for (l of lobs(); track l.id) { <option [value]="l.id" [selected]="l.id === f().lob">{{ l.key }} · {{ l.name }}</option> }
          </select>
          <select name="sprint" [class]="sel" aria-label="Sprint">
            <option value="">Last N sprints…</option>
            @for (s of sprintChoices(); track s.id) { <option [value]="s.id" [selected]="s.id === f().sprint">{{ s.lobKey }} · {{ s.name }}</option> }
          </select>
          <label class="flex items-center gap-1 text-xs text-slate-500">
            Last
            <input type="number" name="last" min="1" max="52" [value]="f().last ?? '6'" [class]="sel + ' w-16'" aria-label="Number of sprints" />
            sprints
          </label>
          <label class="flex items-center gap-1 text-xs text-slate-500">
            <input type="date" name="from" [value]="f().from ?? ''" [class]="sel" aria-label="From" /> –
            <input type="date" name="to" [value]="f().to ?? ''" [class]="sel" aria-label="To" />
          </label>
          <select name="member" [class]="sel" aria-label="Member">
            <option value="">All members</option>
            @for (m of members(); track m.id) { <option [value]="m.id" [selected]="m.id === f().member">{{ m.name }}</option> }
          </select>
          @if (d.options.releasesEnabled) {
            <select name="release" [class]="sel" aria-label="Release">
              <option value="">Any release</option>
              @for (r of d.options.releases; track r.id) { <option [value]="r.id" [selected]="r.id === f().release">{{ r.name }}</option> }
            </select>
          }
          <select name="type" [class]="sel" aria-label="Item type (cycle time)">
            <option value="">All item types</option>
            <option value="STORY" [selected]="f().type === 'STORY'">Stories</option>
            <option value="BUG" [selected]="f().type === 'BUG'">Bugs</option>
            <option value="TASK" [selected]="f().type === 'TASK'">Tasks</option>
          </select>
          <button [class]="apply_">Apply</button>
          <a routerLink="/reports" [queryParams]="{ report: d.report }" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
        </form>
        <p class="mt-2 text-xs text-slate-500">Without a date range or a chosen sprint, each line of business shows its last N started sprints. Planned sprints are left out. The item type filter applies to cycle time.</p>
      </app-card>

      <nav class="no-print mb-4 flex flex-wrap gap-1" aria-label="Reports">
        @for (r of d.reports; track r.id) {
          <a routerLink="/reports" [queryParams]="tabQuery(r.id)" [class]="tab(r.id === d.report)">{{ r.label }}</a>
        }
      </nav>

      <app-card [title]="d.table.title">
        <p class="mb-4 text-sm text-slate-600">{{ d.table.description }}</p>
        @switch (d.report) {
          @case ('health') {
            @if (d.healthChart.length) { <div class="mb-4"><app-grouped-bars [data]="d.healthChart" [series]="healthSeries" [height]="240" /></div> }
          }
          @case ('velocity') {
            @if (d.charts.velocity.length) { <div class="mb-4"><app-grouped-bars [data]="d.charts.velocity" [series]="velocitySeries" /></div> }
          }
          @case ('burndown') {
            @if (d.burndown) {
              <div class="mb-4"><app-burndown-chart [data]="d.burndown" /></div>
            } @else {
              <app-empty>No sprint to show. Start a sprint first.</app-empty>
            }
            @if (d.sprintCount > 1) { <p class="mb-3 text-xs text-slate-500">Showing one sprint. Pick another in the Sprint filter above.</p> }
          }
          @case ('capacity') {
            @if (d.charts.load.length) {
              <div class="mb-4">
                <app-grouped-bars [data]="d.charts.load" [series]="loadSeries" />
                <p class="mt-1 text-xs text-slate-500">Chart: {{ d.burndownLabel ?? 'selected sprint' }}. The table lists every selected sprint.</p>
              </div>
            }
          }
          @case ('productivity') {
            @if (d.charts.productivity.length) { <div class="mb-4"><app-grouped-bars [data]="d.charts.productivity" [series]="productivitySeries" unit="%" [height]="240" /></div> }
          }
          @case ('quality') {
            @if (d.charts.quality.length) { <div class="mb-4"><app-grouped-bars [data]="d.charts.quality" [series]="qualitySeries" unit="%" /></div> }
          }
        }

        @if (d.table.rows.length === 0) {
          <p class="py-6 text-center text-sm text-slate-500">No data for these filters.</p>
        } @else {
          <div class="overflow-x-auto">
            <table class="min-w-full divide-y divide-slate-200 text-sm">
              <thead>
                <tr>
                  @for (c of d.table.columns; track c.key) {
                    <th [class]="'px-3 py-2 text-xs font-semibold uppercase tracking-wide text-slate-500 ' + (c.numeric ? 'text-right' : 'text-left')">{{ c.label }}</th>
                  }
                </tr>
              </thead>
              <tbody class="divide-y divide-slate-100">
                @for (r of d.table.rows; track $index) {
                  <tr>
                    @for (c of d.table.columns; track c.key) {
                      <td [class]="'px-3 py-2 text-slate-700' + (c.numeric ? ' text-right tabular-nums' : '')">
                        @if (c.key === 'level' && levelClass(r[c.key])) {
                          <span [class]="'rounded-full px-2 py-0.5 text-xs font-medium ' + levelClass(r[c.key])">{{ r[c.key] }}</span>
                        } @else {
                          {{ cell(r[c.key]) }}
                        }
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class ReportsPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<ReportsData | null>(null);
  readonly f = signal<Filters>({});
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly tab = tabClass;
  readonly outline = 'rounded-md border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50';
  readonly healthSeries: BarSeries[] = [{ key: 'score', name: 'Health score', color: '#ea580c' }];
  readonly velocitySeries: BarSeries[] = [{ key: 'committed', name: 'Committed h', color: '#94a3b8' }, { key: 'done', name: 'Done h', color: '#ea580c' }, { key: 'average', name: 'Average of last 3 h', color: '#0284c7' }];
  readonly loadSeries: BarSeries[] = [{ key: 'capacity', name: 'Capacity h', color: '#94a3b8' }, { key: 'assigned', name: 'Assigned h', color: '#ea580c' }, { key: 'done', name: 'Done h', color: '#16a34a' }];
  readonly productivitySeries: BarSeries[] = [{ key: 'productivity', name: 'Productivity %', color: '#ea580c' }];
  readonly qualitySeries: BarSeries[] = [{ key: 'reliability', name: 'Reliability %', color: '#16a34a' }, { key: 'scope', name: 'Scope change %', color: '#ea580c' }, { key: 'carry', name: 'Carry-over %', color: '#0284c7' }];
  readonly lobs = computed(() => (this.d()?.options.lobs ?? []).filter((l) => !this.f().squad || l.squadId === this.f().squad));
  readonly sprintChoices = computed(() => (this.d()?.options.sprints ?? []).filter((s) => (!this.f().squad || s.squadId === this.f().squad) && (!this.f().lob || s.lobId === this.f().lob)).slice().reverse());
  readonly members = computed(() => (this.d()?.options.members ?? []).filter((m) => !this.f().squad || m.squadIds.includes(this.f().squad!)));

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      const f: Filters = {};
      for (const k of KEYS) if (p.get(k)) f[k] = p.get(k)!;
      this.f.set(f);
      void this.api.get<ReportsData>('reports', { ...f, report: p.get('report') }).then((d) => this.d.set(d));
    });
  }

  apply(form: HTMLFormElement): void {
    void this.router.navigate([], { queryParams: { ...formQuery(form, KEYS), report: this.d()?.report ?? null } });
  }

  tabQuery(report: string): Record<string, string> {
    return { ...(this.f() as Record<string, string>), report };
  }

  exportQuery(report: string): string {
    return toQuery({ ...this.f(), report });
  }

  cell(v: string | number | null | undefined): string {
    return v == null || v === '' ? '—' : String(v);
  }

  levelClass(v: string | number | null | undefined): string {
    return typeof v === 'string' ? LEVEL[v] ?? '' : '';
  }

  print(): void {
    window.print();
  }
}

// ------------------------------------------------------------------ Dashboard

interface DashboardData {
  options: Options;
  today: string;
  stats: { active: number; paused: number; avgHealth: number | null; overloaded: number; blocked: number; slipped: number; lateReleases: number; openReleases: number };
  sprints: { id: string; name: string; lobKey: string; squadName: string; state: SprintState; health: Health; daysLeft: number; pausedSince: string | null; doneHours: number; remainingHours: number; committedHours: number }[];
  releases: { id: string; name: string; lobKey: string; target: string; forecast: string | null; forecastDelayDays: number | null; late: boolean }[] | null;
  overloaded: { sprintId: string; sprintLabel: string; name: string; assigned: number; capacity: number }[];
  blockedItems: { id: string; key: string; title: string; assignee: string | null; blockedReason: string }[];
  week: { start: string; end: string };
  capacity: { id: string; name: string; members: number; lobs: number; nominal: number; capacity: number; onLeave: number }[];
}

const DASH_KEYS = ['squad', 'lob', 'sprint', 'release', 'from', 'to'] as const;

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, StatComponent, BadgeComponent, HealthBadgeComponent, HealthPartsComponent, LoadBarComponent, SprintStateBadgeComponent],
  template: `
    @if (d(); as d) {
      <app-page-header title="Dashboard" [description]="'Today ' + date(d.today)" />

      <app-card sectionClass="mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); apply($any($event.target))">
          <select name="squad" [class]="sel" aria-label="Squad">
            <option value="">All squads</option>
            @for (s of d.options.squads; track s.id) { <option [value]="s.id" [selected]="s.id === f().squad">{{ s.name }}</option> }
          </select>
          <select name="lob" [class]="sel" aria-label="Line of Business">
            <option value="">All lines of business</option>
            @for (l of lobs(); track l.id) { <option [value]="l.id" [selected]="l.id === f().lob">{{ l.key }} · {{ l.name }}</option> }
          </select>
          <select name="sprint" [class]="sel" aria-label="Sprint">
            <option value="">Active sprints</option>
            @for (s of sprintChoices(); track s.id) { <option [value]="s.id" [selected]="s.id === f().sprint">{{ s.lobKey }} · {{ s.name }}</option> }
          </select>
          @if (d.options.releasesEnabled) {
            <select name="release" [class]="sel" aria-label="Release">
              <option value="">Any release</option>
              @for (r of d.options.releases; track r.id) { <option [value]="r.id" [selected]="r.id === f().release">{{ r.name }}</option> }
            </select>
          }
          <label class="flex items-center gap-1 text-xs text-slate-500">
            <input type="date" name="from" [value]="f().from ?? ''" [class]="sel" aria-label="From" /> –
            <input type="date" name="to" [value]="f().to ?? ''" [class]="sel" aria-label="To" />
          </label>
          <button [class]="apply_">Apply</button>
          <a routerLink="/" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
        </form>
      </app-card>

      <div [class]="'mb-6 grid grid-cols-2 gap-4 ' + (d.options.releasesEnabled ? 'lg:grid-cols-5' : 'lg:grid-cols-4')">
        <app-stat label="Active sprints" [value]="d.stats.active" [hint]="d.stats.paused ? d.stats.paused + ' paused' : null" />
        <app-stat label="Average health" [value]="d.stats.avgHealth ?? '—'" [hint]="healthHint(d.stats.avgHealth)" />
        <app-stat label="Overloaded members" [value]="d.stats.overloaded" hint="Assigned more than capacity" />
        <app-stat label="Blocked items" [value]="d.stats.blocked" [hint]="d.stats.slipped + ' task(s) slipping'" />
        @if (d.options.releasesEnabled) {
          <app-stat label="Releases at risk" [value]="d.stats.lateReleases" [hint]="'of ' + d.stats.openReleases + ' not deployed'" />
        }
      </div>

      <h2 class="mb-2 text-sm font-semibold uppercase tracking-wide text-slate-500">Sprint health</h2>
      @if (d.sprints.length === 0) {
        <app-card sectionClass="mb-6"><app-empty>No active sprints{{ f().sprint || f().from || f().to ? ' for these filters' : '' }}. <a routerLink="/sprints" class="text-orange-700 underline">Plan a sprint</a>.</app-empty></app-card>
      } @else {
        <div class="mb-6 grid gap-4 md:grid-cols-2 xl:grid-cols-3">
          @for (s of d.sprints; track s.id) {
            <app-card [title]="s.lobKey + ' · ' + s.name" hasActions>
              <app-health-badge actions [health]="s.health" />
              <div class="mb-3 flex items-center justify-between text-xs text-slate-500">
                <span>{{ s.squadName }}</span>
                <span class="flex items-center gap-1"><app-sprint-state [state]="s.state" /> {{ s.state === 'ACTIVE' ? s.daysLeft + ' day(s) left' : s.state === 'PAUSED' ? 'since ' + date(s.pausedSince) : 'ended' }}</span>
              </div>
              <div class="mb-3 grid grid-cols-3 gap-2 text-center text-sm">
                <div><div class="font-semibold text-slate-900">{{ h(s.doneHours) }}</div><div class="text-[11px] text-slate-500">done</div></div>
                <div><div class="font-semibold text-slate-900">{{ h(s.remainingHours) }}</div><div class="text-[11px] text-slate-500">remaining</div></div>
                <div><div class="font-semibold text-slate-900">{{ h(s.committedHours) }}</div><div class="text-[11px] text-slate-500">committed</div></div>
              </div>
              <app-health-parts [parts]="s.health.parts" />
              <a [routerLink]="['/sprints', s.id]" class="mt-3 inline-block text-xs text-orange-700 hover:underline">Open sprint →</a>
            </app-card>
          }
        </div>
      }

      <div [class]="'mb-6 grid gap-6 ' + (d.options.releasesEnabled ? 'xl:grid-cols-2' : '')">
        @if (d.releases) {
          <app-card [title]="'Release forecast (' + d.releases.length + ')'">
            @if (d.releases.length === 0) {
              <app-empty>No upcoming releases.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Release</th><th [class]="th">Target</th><th [class]="th">Forecast</th><th [class]="th">Status</th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (r of d.releases; track r.id) {
                      <tr>
                        <td [class]="td"><span class="font-medium text-slate-900">{{ r.name }}</span><div class="text-xs text-slate-500">{{ r.lobKey }}</div></td>
                        <td [class]="td + ' whitespace-nowrap'">{{ date(r.target) }}</td>
                        <td [class]="td + ' whitespace-nowrap text-xs'">{{ r.forecast ? date(r.forecast) : '—' }}</td>
                        <td [class]="td">
                          @if (r.late) { <app-badge tone="red">Past target</app-badge> }
                          @else if ((r.forecastDelayDays ?? 0) > 0) { <app-badge tone="amber">{{ r.forecastDelayDays }} day(s) late</app-badge> }
                          @else if (r.forecast) { <app-badge tone="green">On track</app-badge> }
                          @else { <app-badge>No forecast</app-badge> }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </app-card>
        }

        <app-card [title]="'Overloaded members (' + d.overloaded.length + ')'">
          @if (d.overloaded.length === 0) {
            <app-empty>Nobody is over capacity.</app-empty>
          } @else {
            <ul class="space-y-2">
              @for (o of d.overloaded; track o.sprintId + o.name) {
                <li class="flex flex-wrap items-center justify-between gap-2 text-sm">
                  <span><strong class="mr-1">{{ o.name }}</strong><a [routerLink]="['/sprints', o.sprintId]" class="text-xs text-slate-500 hover:underline">{{ o.sprintLabel }}</a></span>
                  <app-load-bar [assigned]="o.assigned" [capacity]="o.capacity" />
                </li>
              }
            </ul>
          }
        </app-card>
      </div>

      <app-card [title]="'Blocked items (' + d.blockedItems.length + ')'" sectionClass="mb-6">
        @if (d.blockedItems.length === 0) {
          <app-empty>Nothing is blocked.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">Item</th><th [class]="th">Assignee</th><th [class]="th">Reason</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (i of d.blockedItems; track i.id) {
                  <tr>
                    <td [class]="td"><a [routerLink]="['/items', i.id]" class="mr-1 font-mono text-xs text-slate-500 hover:underline">{{ i.key }}</a><a [routerLink]="['/items', i.id]" class="hover:underline">{{ i.title }}</a></td>
                    <td [class]="td">{{ i.assignee ?? '—' }}</td>
                    <td [class]="td">@if (i.blockedReason) { {{ i.blockedReason }} } @else { <app-badge tone="red">Blocked</app-badge> }</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>

      <app-card [title]="'Squad capacity this week (' + date(d.week.start) + ' – ' + date(d.week.end) + ')'">
        @if (d.capacity.length === 0) {
          <app-empty>No squads yet. <a class="text-orange-700 underline" routerLink="/squads">Create your first squad</a>.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">Squad</th><th [class]="th">LOBs</th><th [class]="th">Members</th><th [class]="th">On leave</th><th [class]="th">Weekly hours</th><th [class]="th">Available this week</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (r of d.capacity; track r.id) {
                  <tr>
                    <td [class]="td"><a class="font-medium text-orange-700 hover:underline" [routerLink]="['/squads', r.id]">{{ r.name }}</a></td>
                    <td [class]="td">{{ r.lobs }}</td>
                    <td [class]="td">{{ r.members }}</td>
                    <td [class]="td">{{ r.onLeave }}</td>
                    <td [class]="td">{{ r.nominal.toFixed(1) }} h</td>
                    <td [class]="td + ' font-medium'">{{ r.capacity.toFixed(1) }} h</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
      <p class="mt-4 text-xs text-slate-400">Sprint data as of {{ d.today }}.</p>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class DashboardPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<DashboardData | null>(null);
  readonly f = signal<Partial<Record<(typeof DASH_KEYS)[number], string>>>({});
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly date = formatDate;
  readonly h = fmtH;
  readonly lobs = computed(() => (this.d()?.options.lobs ?? []).filter((l) => !this.f().squad || l.squadId === this.f().squad));
  readonly sprintChoices = computed(() =>
    (this.d()?.options.sprints ?? []).filter((s) => s.state !== 'PLANNED' && (!this.f().squad || s.squadId === this.f().squad) && (!this.f().lob || s.lobId === this.f().lob)).slice().reverse(),
  );

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      const f: Partial<Record<(typeof DASH_KEYS)[number], string>> = {};
      for (const k of DASH_KEYS) if (p.get(k)) f[k] = p.get(k)!;
      this.f.set(f);
      void this.api.get<DashboardData>('dashboard', f).then((d) => this.d.set(d));
    });
  }

  apply(form: HTMLFormElement): void {
    void this.router.navigate([], { queryParams: formQuery(form, DASH_KEYS) });
  }

  healthHint(avg: number | null): string {
    return avg == null ? 'No active sprint' : avg >= 80 ? 'Healthy' : avg >= 60 ? 'Watch' : 'Needs action';
  }
}

