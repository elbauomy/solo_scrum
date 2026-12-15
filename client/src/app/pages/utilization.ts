import { Component, computed, inject, input, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, ApiError, toQuery } from '../core/api';
import { localToday } from '../shared/format';
import { CardComponent, EmptyComponent, FormStatusComponent, FormState, PageHeaderComponent, applyCls, buttonClass, cn, selectCls, tabClass } from '../shared/ui';

interface Kind { kind: string; label: string }
interface Kinds { workTypes: Kind[]; miscKinds: Kind[] }
interface Named { id: string; name: string }
interface DayMember { id: string; name: string; team: string; squads: string[] }
interface DayData {
  squads: Named[];
  squad: string;
  date: string;
  dateLabel: string;
  working: boolean;
  readOnly: boolean;
  previousDay: string;
  nextDay: string;
  members: DayMember[];
  products: Named[];
  initial: Record<string, string[]>;
  previous: Record<string, { label: string; values: string[] }>;
  kinds: Kinds;
}
interface MonthData {
  squads: Named[];
  month: string;
  squad: string;
  department: string;
  kinds: Kinds;
  data: {
    info: { monthlyDays: number; daysOff: number; holidays: number; workingDays: number };
    members: DayMember[];
    products: Named[];
    rows: { memberId: string; days: Record<string, number>; utilized: number; unutilized: number }[];
    totals: Record<string, number>;
    totalUtilized: number;
    totalUnutilized: number;
  } | null;
}

@Component({
  selector: 'app-utilization-tabs',
  standalone: true,
  imports: [RouterLink],
  template: `<nav class="no-print mb-4 flex flex-wrap gap-1" aria-label="Utilization views">
    <a routerLink="/utilization" [class]="tab(current() === 'day')">Record a day</a>
    <a routerLink="/utilization/month" [class]="tab(current() === 'month')">Monthly report</a>
  </nav>`,
})
export class UtilizationTabsComponent {
  readonly current = input.required<'day' | 'month'>();
  readonly tab = tabClass;
}

function shareText(n: number): string {
  if (n <= 1) return 'full day';
  if (n === 2) return '½ day each';
  if (n === 3) return '⅓ day each';
  return `1/${n} day each`;
}

/**
 * One row per member: pick the products (with the type of work) they work on that day, or Leave / Training / Other.
 * "Same as previous day" copies their last recorded day. Everything is saved with one button.
 */
@Component({
  selector: 'app-utilization',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FormStatusComponent, UtilizationTabsComponent],
  template: `
    <app-page-header title="Utilization" description="After the standup, record which products each member works on today. At the end of the month, export the department's utilization sheet." />
    <app-utilization-tabs current="day" />
    @if (d(); as d) {
      <app-card sectionClass="mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); show($any($event.target))">
          <label class="text-xs text-slate-500">Day
            <input type="date" name="date" [value]="d.date" [class]="sel + ' ml-1'" aria-label="Day" />
          </label>
          <select name="squad" [class]="sel" aria-label="Squad">
            <option value="">All squads</option>
            @for (s of d.squads; track s.id) { <option [value]="s.id" [selected]="s.id === d.squad">{{ s.name }}</option> }
          </select>
          <button [class]="apply_">Show</button>
          <span class="ml-auto flex gap-3 text-sm">
            <a routerLink="/utilization" [queryParams]="stepQuery(d.previousDay)" class="text-orange-700 hover:underline">← Previous working day</a>
            <a routerLink="/utilization" [queryParams]="stepQuery(d.nextDay)" class="text-orange-700 hover:underline">Next working day →</a>
          </span>
        </form>
      </app-card>

      @if (!d.working) {
        <app-card><app-empty>{{ d.dateLabel }} is not a working day (weekend or public holiday), so nothing is recorded for it.</app-empty></app-card>
      } @else if (d.members.length === 0) {
        <app-card><app-empty>No active members{{ d.squad ? ' in this squad' : '' }}.</app-empty></app-card>
      } @else if (d.products.length === 0) {
        <app-card><app-empty>There are no products yet. Add them in <a routerLink="/settings" class="text-orange-700 underline">Settings → Products</a>.</app-empty></app-card>
      } @else {
        <form class="space-y-3" (submit)="$event.preventDefault(); save()">
          <div class="flex flex-wrap items-center justify-between gap-2">
            <p class="text-sm text-slate-600" aria-live="polite">
              <strong class="mr-1 text-slate-900">{{ filled() }}</strong>of {{ d.members.length }} member(s) have projects for {{ d.dateLabel }}.
            </p>
            @if (canCopyAll()) {
              <button type="button" [class]="secondaryBtn" (click)="copyAll()">Same as previous day for everyone not filled</button>
            }
          </div>
          <ul class="divide-y divide-slate-100 rounded-xl border border-slate-200 bg-white">
            @for (m of d.members; track m.id) {
              <li [class]="rowClass(m.id)">
                <div class="md:w-56 md:shrink-0">
                  <div class="font-medium text-slate-900">{{ m.name }}</div>
                  <div class="text-xs text-slate-500">{{ memberLine(m) || 'No squad' }}</div>
                </div>
                <div class="min-w-0 flex-1 space-y-2">
                  <div class="flex flex-wrap items-center gap-1.5">
                    @if (list(m.id).length === 0) { <span class="text-sm text-amber-800">Nothing recorded yet</span> }
                    @for (v of list(m.id); track v) {
                      <span class="inline-flex items-center gap-1 rounded-full bg-orange-100 py-1 pl-2.5 pr-1 text-xs font-medium text-orange-900">
                        {{ labelOf(v) }}
                        @if (!d.readOnly) {
                          <button type="button" class="rounded-full px-1.5 text-orange-700 hover:bg-orange-200" [attr.aria-label]="'Remove ' + labelOf(v) + ' for ' + m.name" (click)="remove(m.id, v)">×</button>
                        }
                      </span>
                    }
                    @if (list(m.id).length > 0) { <span class="text-xs text-slate-400">{{ share(list(m.id).length) }}</span> }
                  </div>
                  @if (!d.readOnly) {
                    <div class="flex flex-wrap items-center gap-2">
                      <select class="min-w-0 max-w-full rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm" [attr.aria-label]="'Add a project for ' + m.name"
                        (change)="addSel(m.id, $any($event.target))">
                        <option value="">Add a project…</option>
                        @for (p of d.products; track p.id) {
                          <optgroup [label]="p.name">
                            @for (w of d.kinds.workTypes; track w.kind) {
                              <option [value]="'p:' + p.id + ':' + w.kind" [disabled]="list(m.id).includes('p:' + p.id + ':' + w.kind)">{{ p.name }} · {{ w.label }}</option>
                            }
                          </optgroup>
                        }
                        <optgroup label="Not on a product">
                          @for (k of d.kinds.miscKinds; track k.kind) {
                            <option [value]="'m:' + k.kind" [disabled]="list(m.id).includes('m:' + k.kind)">{{ singular(k.label) }}</option>
                          }
                        </optgroup>
                      </select>
                      @if (d.previous[m.id]; as prev) {
                        <button type="button" class="text-xs font-medium text-orange-700 hover:underline" (click)="setList(m.id, prev.values)">Same as {{ prev.label }}</button>
                      }
                      @if (list(m.id).length > 0) {
                        <button type="button" class="text-xs text-slate-500 hover:underline" (click)="setList(m.id, [])">Clear</button>
                      }
                    </div>
                  }
                </div>
              </li>
            }
          </ul>
          @if (!d.readOnly) {
            <div class="sticky bottom-0 -mx-1 flex flex-wrap items-center gap-3 bg-gradient-to-t from-white via-white/95 to-white/0 px-1 pb-2 pt-4">
              <button type="submit" [class]="primaryBtn" [disabled]="sending()">{{ sending() ? 'Saving…' : 'Save ' + d.dateLabel }}</button>
              <span class="text-xs text-slate-500">A member's day is split equally between their projects.</span>
            </div>
          }
          <app-form-status [state]="state()" />
        </form>
      }
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class UtilizationPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<DayData | null>(null);
  readonly values = signal<Record<string, string[]>>({});
  readonly sending = signal(false);
  readonly state = signal<FormState>({});
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly primaryBtn = buttonClass('primary');
  readonly secondaryBtn = buttonClass('secondary');
  private squad = '';
  private names = computed(() => new Map((this.d()?.products ?? []).map((p) => [p.id, p.name])));
  readonly filled = computed(() => (this.d()?.members ?? []).filter((m) => (this.values()[m.id] ?? []).length > 0).length);
  readonly canCopyAll = computed(() => {
    const d = this.d();
    return !!d && !d.readOnly && d.members.some((m) => !(this.values()[m.id] ?? []).length && d.previous[m.id]);
  });

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      this.squad = p.get('squad') ?? '';
      // With no date in the address, the date on this computer's clock is used.
      void this.api.get<DayData>('utilization/day', { date: p.get('date') || localToday(), squad: this.squad }).then((d) => {
        this.state.set({});
        this.values.set(structuredClone(d.initial));
        this.d.set(d);
      });
    });
  }

  stepQuery(date: string): Record<string, string> {
    return this.squad ? { squad: this.squad, date } : { date };
  }

  show(form: HTMLFormElement): void {
    const v = new FormData(form);
    void this.router.navigate([], { queryParams: { date: (v.get('date') as string) || null, squad: (v.get('squad') as string) || null } });
  }

  list(id: string): string[] {
    return this.values()[id] ?? [];
  }

  setList(id: string, list: string[]): void {
    this.values.update((v) => ({ ...v, [id]: [...new Set(list)] }));
  }

  addSel(id: string, el: HTMLSelectElement): void {
    if (el.value) this.setList(id, [...this.list(id), el.value]);
    el.value = '';
  }

  remove(id: string, value: string): void {
    this.setList(id, this.list(id).filter((x) => x !== value));
  }

  copyAll(): void {
    const d = this.d();
    if (!d) return;
    this.values.update((v) => {
      const next = { ...v };
      for (const m of d.members) if (!(next[m.id] ?? []).length && d.previous[m.id]) next[m.id] = d.previous[m.id].values;
      return next;
    });
  }

  singular(label: string): string {
    return label.replace(/s$/, '');
  }

  labelOf(value: string): string {
    const kinds = this.d()?.kinds;
    const [t, a, b] = value.split(':');
    if (t === 'm') return this.singular(kinds?.miscKinds.find((m) => m.kind === a)?.label ?? a);
    return `${this.names().get(a) ?? '?'} · ${kinds?.workTypes.find((w) => w.kind === b)?.label ?? b}`;
  }

  share(n: number): string {
    return shareText(n);
  }

  memberLine(m: DayMember): string {
    return [m.team, m.squads.join(', ')].filter(Boolean).join(' · ');
  }

  rowClass(id: string): string {
    return cn('flex flex-col gap-2 px-4 py-3 md:flex-row md:items-start', this.list(id).length === 0 && 'bg-amber-50/40');
  }

  async save(): Promise<void> {
    const d = this.d();
    if (!d) return;
    this.sending.set(true);
    this.state.set({});
    try {
      const r = await this.api.post('utilization/day', { date: d.date, members: d.members.map((m) => ({ memberId: m.id, selections: this.list(m.id) })) });
      this.state.set({ message: r.message ?? 'Saved.' });
    } catch (e) {
      this.state.set(e instanceof ApiError ? { error: e.message, details: e.details } : { error: 'Something went wrong. Please try again.' });
    } finally {
      this.sending.set(false);
    }
  }
}

const fmt = (n: number | undefined) => (n ? String(Math.round(n * 100) / 100) : '');

@Component({
  selector: 'app-utilization-month',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, UtilizationTabsComponent],
  template: `
    <app-page-header title="Utilization" description="Working days each member gave to each product in the month. Export gives the department's utilization sheet." />
    <app-utilization-tabs current="month" />
    @if (m(); as m) {
      <app-card sectionClass="mb-4">
        <form class="flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); show($any($event.target))">
          <label class="text-xs text-slate-500">Month
            <input type="month" name="month" [value]="m.month" [class]="sel + ' ml-1'" aria-label="Month" />
          </label>
          <select name="squad" [class]="sel" aria-label="Squad">
            <option value="">All squads</option>
            @for (s of m.squads; track s.id) { <option [value]="s.id" [selected]="s.id === m.squad">{{ s.name }}</option> }
          </select>
          <label class="text-xs text-slate-500">Department (Excel)
            <input name="department" [value]="m.department" maxlength="100" [class]="sel + ' ml-1 w-48'" aria-label="Department" />
          </label>
          <button [class]="apply_">Show</button>
          @if (m.data) {
            <a [href]="'/api/export/utilization' + exportQuery()" class="ml-auto rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm font-medium text-slate-700 hover:bg-slate-50">Export to Excel</a>
          }
        </form>
      </app-card>

      @if (m.data; as data) {
        <p class="mb-2 text-sm text-slate-600">
          {{ data.info.monthlyDays }} days · {{ data.info.daysOff }} days off · {{ data.info.holidays }} holiday(s) ·
          <strong class="text-slate-900">{{ data.info.workingDays }} working days</strong>. Hover a product cell for the R&amp;D / Add-On / Support split.
        </p>
        @if (data.members.length === 0) {
          <app-card><app-empty>No members{{ m.squad ? ' in this squad' : '' }}.</app-empty></app-card>
        } @else {
          <div class="overflow-x-auto rounded-xl border border-slate-200 bg-white">
            <table class="min-w-full text-sm">
              <thead class="bg-slate-50 text-xs text-slate-600">
                <tr>
                  <th class="sticky left-0 z-10 bg-slate-50 px-3 py-2 text-left font-semibold">Member</th>
                  @for (p of shownCols(); track p.id) { <th class="px-2 py-2 text-right font-semibold">{{ p.name }}</th> }
                  @for (k of m.kinds.miscKinds; track k.kind) { <th class="px-2 py-2 text-right font-semibold text-slate-500">{{ k.label }}</th> }
                  <th class="px-2 py-2 text-right font-semibold">Utilized</th>
                  <th class="px-2 py-2 text-right font-semibold">Un-utilized</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-slate-100">
                @for (mem of data.members; track mem.id; let i = $index) {
                  <tr>
                    <td class="sticky left-0 z-10 bg-white px-3 py-2">
                      <a [routerLink]="['/members', mem.id]" class="font-medium text-orange-700 hover:underline">{{ mem.name }}</a>
                      <div class="text-xs text-slate-500">{{ memberLine(mem) }}</div>
                    </td>
                    @for (p of shownCols(); track p.id) {
                      <td class="px-2 py-2 text-right tabular-nums" [title]="productTitle(data.rows[i].days, p.id)">{{ f(productDays(data.rows[i].days, p.id)) }}</td>
                    }
                    @for (k of m.kinds.miscKinds; track k.kind) {
                      <td class="px-2 py-2 text-right tabular-nums text-slate-500">{{ f(data.rows[i].days['MISC|' + k.kind]) }}</td>
                    }
                    <td class="px-2 py-2 text-right font-medium tabular-nums">{{ f(data.rows[i].utilized) || '0' }}</td>
                    <td [class]="'px-2 py-2 text-right tabular-nums' + (data.rows[i].unutilized > 0 ? ' font-medium text-amber-700' : '')">{{ f(data.rows[i].unutilized) || '0' }}</td>
                  </tr>
                }
              </tbody>
              <tfoot class="bg-orange-50 font-semibold">
                <tr>
                  <td class="sticky left-0 z-10 bg-orange-50 px-3 py-2">Total</td>
                  @for (p of shownCols(); track p.id) { <td class="px-2 py-2 text-right tabular-nums">{{ f(productDays(data.totals, p.id)) }}</td> }
                  @for (k of m.kinds.miscKinds; track k.kind) { <td class="px-2 py-2 text-right tabular-nums">{{ f(data.totals['MISC|' + k.kind]) }}</td> }
                  <td class="px-2 py-2 text-right tabular-nums">{{ f(data.totalUtilized) || '0' }}</td>
                  <td class="px-2 py-2 text-right tabular-nums">{{ f(data.totalUnutilized) || '0' }}</td>
                </tr>
              </tfoot>
            </table>
          </div>
        }
        @if (usedCols().length > 0 && usedCols().length < data.products.length) {
          <p class="mt-2 text-xs text-slate-500">Products with no days this month are left out here; the Excel lists every product.</p>
        }
      } @else {
        <app-card><app-empty>Choose a month.</app-empty></app-card>
      }
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class UtilizationMonthPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly m = signal<MonthData | null>(null);
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly f = fmt;
  // On screen, a product is one column (all types together, the split shown on hover); the Excel has the three types.
  readonly usedCols = computed(() => {
    const d = this.m()?.data;
    return d ? d.products.filter((p) => this.productDays(d.totals, p.id) > 0) : [];
  });
  readonly shownCols = computed(() => (this.usedCols().length ? this.usedCols() : this.m()?.data?.products ?? []));
  readonly exportQuery = computed(() => {
    const m = this.m();
    return m ? toQuery({ month: m.month, squad: m.squad, department: m.department }) : '';
  });

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      const month = p.get('month') || localToday().slice(0, 7);
      void this.api.get<MonthData>('utilization/month', { month, squad: p.get('squad'), department: p.get('department') }).then((m) => this.m.set(m));
    });
  }

  show(form: HTMLFormElement): void {
    const v = new FormData(form);
    const val = (k: string) => ((v.get(k) as string | null) ?? '').trim() || null;
    void this.router.navigate([], { queryParams: { month: val('month'), squad: val('squad'), department: val('department') } });
  }

  productDays(days: Record<string, number>, id: string): number {
    return (this.m()?.kinds.workTypes ?? []).reduce((s, w) => s + (days[`${id}|${w.kind}`] ?? 0), 0);
  }

  productTitle(days: Record<string, number>, id: string): string {
    return (this.m()?.kinds.workTypes ?? []).map((w) => `${w.label}: ${fmt(days[`${id}|${w.kind}`]) || 0}`).join(' · ');
  }

  memberLine(m: DayMember): string {
    return [m.team, m.squads.join(', ')].filter(Boolean).join(' · ');
  }
}
