import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ActionResult, Api, ApiError, Query } from '../core/api';
import { Session } from '../core/session';
import { addDays, formatDate } from '../shared/format';
import { BurndownChartComponent, BurndownPoint } from '../shared/charts';
import { Health, HealthBadgeComponent, HealthPartsComponent, LoadBarComponent, SprintState, SprintStateBadgeComponent, fmtH, healthText } from '../shared/sprint-ui';
import {
  BadgeComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormState, FormStatusComponent, PageHeaderComponent, StatComponent,
  applyCls, buttonClass, selectCls, tableClass, tdClass, thClass,
} from '../shared/ui';
import { BulkDeleteComponent, DeleteButtonComponent } from '../shared/widgets';
import { ItemStatus, ItemType, STATUS_LABEL, TypeBadgeComponent } from '../shared/work-items';

interface SprintRow {
  id: string; name: string; lobId: string; lobKey: string; lobName: string; squadName: string; start: string; end: string; lengthDays: number; state: SprintState;
  releaseId: string | null; committedHours: number; doneHours: number; health: Health;
}
interface LobOption { id: string; name: string; key: string; squadName: string; lengthDays: number; nextNumber: number }
interface ListData {
  sprints: SprintRow[]; squads: { id: string; name: string }[]; lobs: { id: string; name: string; key: string; squadId: string }[]; lobOptions: LobOption[];
  today: string; canImport: boolean;
}

const KEYS = ['squad', 'lob', 'state', 'release', 'from', 'to', 'q'] as const;

@Component({
  selector: 'app-sprints',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, HealthBadgeComponent, SprintStateBadgeComponent, BulkDeleteComponent],
  template: `
    <app-page-header title="Sprints" description="Each line of business runs its own sprints. Sprints may overlap.">
      @if (data()?.canImport) { <a routerLink="/sprints/import" [class]="primaryBtn">Import sprint planning</a> }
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
        <select name="state" [class]="sel" aria-label="State">
          <option value="">Any state</option>
          @for (s of states; track s[0]) { <option [value]="s[0]" [selected]="s[0] === f().state">{{ s[1] }}</option> }
        </select>
        <label class="flex max-w-full flex-wrap items-center gap-1 text-xs text-slate-500">
          Between
          <input type="date" name="from" [value]="f().from ?? ''" [class]="sel" aria-label="From" /> –
          <input type="date" name="to" [value]="f().to ?? ''" [class]="sel" aria-label="To" />
        </label>
        <input name="q" [value]="f().q ?? ''" placeholder="Name…" [class]="sel + ' w-36'" aria-label="Search" />
        <button [class]="apply_">Apply</button>
        <a routerLink="/sprints" (click)="squadPick.set('')" class="px-2 py-1.5 text-sm text-slate-500 hover:text-slate-800">Clear</a>
      </form>
    </app-card>

    <div class="grid gap-6 xl:grid-cols-[1fr_22rem]">
      <app-card [title]="'Sprints (' + (data()?.sprints?.length ?? 0) + ')'">
        @if (!data()) {
          <p class="text-sm text-slate-500">Loading…</p>
        } @else if (data()!.sprints.length === 0) {
          <app-empty>No sprints match these filters.</app-empty>
        } @else {
          @if (edit()) {
            <app-bulk-delete path="sprints/delete" [ids]="selectedIds()" [allChecked]="allChecked()" noun="sprint"
              warning="Their stories and bugs go back to the backlog. Only planned sprints can be deleted; others are kept. This cannot be undone."
              (toggleAll)="toggleAll($event)" (done)="afterDelete()" />
          }
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead>
                <tr>
                  @if (edit()) { <th [class]="th + ' w-8'"></th> }
                  <th [class]="th">Sprint</th><th [class]="th">Line of Business</th><th [class]="th">Dates</th><th [class]="th">State</th>
                  <th [class]="th">Committed</th><th [class]="th">Done</th><th [class]="th">Health</th>
                  @if (edit()) { <th [class]="th"></th> }
                </tr>
              </thead>
              <tbody class="divide-y divide-slate-100">
                @for (s of data()!.sprints; track s.id) {
                  <tr>
                    @if (edit()) {
                      <td [class]="td"><input type="checkbox" [disabled]="s.state !== 'PLANNED'" [checked]="selected().has(s.id)" (change)="toggle(s.id, $any($event.target).checked)"
                        [attr.aria-label]="'Select ' + s.name" [title]="s.state === 'PLANNED' ? '' : 'Only planned sprints can be deleted'" /></td>
                    }
                    <td [class]="td"><a [routerLink]="['/sprints', s.id]" class="font-medium text-orange-700 hover:underline">{{ s.name }}</a></td>
                    <td [class]="td"><span class="font-mono text-xs text-slate-500">{{ s.lobKey }}</span> {{ s.lobName }}<div class="text-xs text-slate-500">{{ s.squadName }}</div></td>
                    <td [class]="td + ' whitespace-nowrap text-xs'">{{ fmtDate(s.start) }} – {{ fmtDate(s.end) }}<div class="text-slate-400">{{ s.lengthDays }} days</div></td>
                    <td [class]="td"><app-sprint-state [state]="s.state" /></td>
                    <td [class]="td">{{ h(s.committedHours) }}</td>
                    <td [class]="td">{{ h(s.doneHours) }}</td>
                    <td [class]="td">@if (s.state === 'PLANNED') { <span class="text-slate-400">—</span> } @else { <app-health-badge [health]="s.health" /> }</td>
                    @if (edit()) { <td [class]="td + ' text-right text-xs'"><a [routerLink]="['/sprints', s.id]" fragment="edit" class="text-orange-700 hover:underline">Edit</a></td> }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        @if (edit()) { <p class="mt-3 text-xs text-slate-500">Only planned sprints can be ticked for deletion; active, paused and closed sprints keep their history.</p> }
      </app-card>

      @if (edit()) {
        <app-card title="New sprint">
          @if ((data()?.lobOptions?.length ?? 0) === 0) {
            <app-empty>Create a line of business first.</app-empty>
          } @else {
            <form class="space-y-3" (submit)="$event.preventDefault(); create(nf)" #nf>
              <app-field label="Line of Business">
                <select appField name="lobId" required (change)="pickLob($any($event.target).value)">
                  <option value="">Choose…</option>
                  @for (l of data()!.lobOptions; track l.id) { <option [value]="l.id" [selected]="l.id === newLob()">{{ l.key }} · {{ l.name }} ({{ l.squadName }})</option> }
                </select>
              </app-field>
              <app-field label="Name"><input appField name="name" required maxlength="100" [value]="newName()" (input)="newName.set($any($event.target).value)" /></app-field>
              <div class="grid grid-cols-2 gap-3">
                <app-field label="Start"><input appField type="date" name="startDate" required [value]="newStart()" (change)="pickStart($any($event.target).value)" /></app-field>
                <app-field label="End" [hint]="lobLength() ? 'Default length: ' + lobLength() + ' days' : null">
                  <input appField type="date" name="endDate" required [value]="newEnd()" (change)="newEnd.set($any($event.target).value)" />
                </app-field>
              </div>
              <app-field label="Goal"><textarea appField name="goal" maxlength="1000"></textarea></app-field>
              <button type="submit" [class]="primaryBtn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Create sprint' }}</button>
              <app-form-status [state]="form.state()" />
            </form>
          }
        </app-card>
      }
    </div>
  `,
})
export class SprintsPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly data = signal<ListData | null>(null);
  readonly f = signal<Partial<Record<(typeof KEYS)[number], string>>>({});
  readonly squadPick = signal('');
  readonly edit = computed(() => this.session.can('sprints.manage'));
  readonly lobChoices = computed(() => (this.data()?.lobs ?? []).filter((l) => !this.squadPick() || l.squadId === this.squadPick()));
  readonly selected = signal(new Set<string>());
  readonly selectedIds = computed(() => [...this.selected()]);
  readonly allChecked = computed(() => {
    const planned = (this.data()?.sprints ?? []).filter((s) => s.state === 'PLANNED');
    return planned.length > 0 && planned.every((s) => this.selected().has(s.id));
  });
  readonly newLob = signal('');
  readonly newName = signal('');
  readonly newStart = signal('');
  readonly newEnd = signal('');
  readonly lobLength = computed(() => this.data()?.lobOptions.find((l) => l.id === this.newLob())?.lengthDays ?? null);
  readonly form = new FormRunner();
  readonly states: [SprintState, string][] = [['PLANNED', 'Planned'], ['ACTIVE', 'Active'], ['PAUSED', 'Paused'], ['CLOSED', 'Closed']];
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly primaryBtn = buttonClass();
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  h = fmtH;
  fmtDate = formatDate;
  private formReady = false;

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
    const d = await this.api.get<ListData>('sprints', this.f() as Query);
    this.data.set(d);
    this.selected.set(new Set([...this.selected()].filter((id) => d.sprints.some((s) => s.id === id && s.state === 'PLANNED'))));
    if (!this.formReady) {
      this.formReady = true;
      this.newStart.set(d.today);
      const first = d.lobOptions.find((l) => l.id === this.f().lob) ?? (d.lobOptions.length === 1 ? d.lobOptions[0] : undefined);
      if (first) this.pickLob(first.id);
    }
  }

  apply(form: HTMLFormElement): void {
    const d = new FormData(form);
    const q: Record<string, string | null> = {};
    for (const k of KEYS) q[k] = ((d.get(k) as string | null) ?? '').trim() || null;
    void this.router.navigate([], { queryParams: q });
  }

  pickLob(id: string): void {
    this.newLob.set(id);
    const l = this.data()?.lobOptions.find((x) => x.id === id);
    if (l) {
      this.newEnd.set(addDays(this.newStart(), l.lengthDays - 1));
      this.newName.set(`Sprint ${l.nextNumber}`);
    }
  }

  pickStart(v: string): void {
    this.newStart.set(v);
    const len = this.lobLength();
    if (len && v) this.newEnd.set(addDays(v, len - 1));
  }

  async create(form: HTMLFormElement): Promise<void> {
    const d = new FormData(form);
    const r = await this.form.run(() =>
      this.api.post<ActionResult & { id: string }>('sprints', { lobId: this.newLob(), name: d.get('name'), startDate: d.get('startDate'), endDate: d.get('endDate'), goal: d.get('goal') }),
    );
    if (r) await this.router.navigate(['/sprints', r.id]);
  }

  toggle(id: string, on: boolean): void {
    const next = new Set(this.selected());
    if (on) next.add(id);
    else next.delete(id);
    this.selected.set(next);
  }

  toggleAll(on: boolean): void {
    this.selected.set(on ? new Set((this.data()?.sprints ?? []).filter((s) => s.state === 'PLANNED').map((s) => s.id)) : new Set());
  }

  async afterDelete(): Promise<void> {
    this.selected.set(new Set());
    await this.load();
  }
}

// ======================= one sprint =======================

interface Summary {
  committedHours: number; currentHours: number; doneHours: number; remainingHours: number; addedHours: number; removedHours: number; scopeChangePct: number;
  reliabilityPct: number | null; openTasks: number; totalCapacity: number; overAllocated: boolean; committedItems: number; carriedOverItems: number;
  burndown: BurndownPoint[]; health: Health;
}
interface CapacityRow {
  id: string; name: string; capacity: number; assigned: number; done: number; share: number | null;
  plan: { availabilityPct: number; initial: number; meetings: number; vacation: number; excuses: number; other: number } | null;
}
interface SprintData {
  sprint: {
    id: string; name: string; goal: string; lobId: string; lobKey: string; lobName: string; squadId: string; squadName: string; start: string; end: string;
    lengthDays: number; state: SprintState; releaseId: string | null; closedAt: string | null;
    pauses: { id: string; start: string; resumedOn: string | null; reason: string; extendedByDays: number; workingDays: number }[];
  };
  summary: Summary;
  inSprint: { id: string; type: ItemType; key: string; title: string; status: ItemStatus; blocked: boolean; openHours: number; totalHours: number }[];
  candidates: { id: string; type: ItemType; key: string; title: string; status: ItemStatus; priority: string; hours: number; taskCount: number; missing: number }[];
  overlapping: string[];
  otherOpen: { id: string; name: string; start: string }[];
  releases: { id: string; name: string }[];
  capacity: CapacityRow[];
  openPause: { start: string; reason: string } | null;
  pausedWorkingDays: number;
  extendedEnd: string;
  today: string;
  canManage: boolean;
  canRun: boolean;
  releasesEnabled: boolean;
}

const STATUS_STYLE: Record<ItemStatus, string> = {
  NEW: 'bg-slate-100 text-slate-700', APPROVED: 'bg-sky-100 text-sky-800', COMMITTED: 'bg-orange-100 text-orange-800', IN_PROGRESS: 'bg-amber-100 text-amber-800', DONE: 'bg-green-100 text-green-800',
};

@Component({
  selector: 'app-sprint',
  standalone: true,
  imports: [
    RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, StatComponent, BadgeComponent, DeleteButtonComponent,
    BurndownChartComponent, HealthBadgeComponent, HealthPartsComponent, LoadBarComponent, SprintStateBadgeComponent, TypeBadgeComponent,
  ],
  template: `
    @if (data(); as d) {
      <app-page-header [title]="d.sprint.name" [description]="d.sprint.lobKey + ' · ' + d.sprint.lobName + ' · ' + d.sprint.squadName + ' · ' + fmtDate(d.sprint.start) + ' – ' + fmtDate(d.sprint.end) + ' (' + d.sprint.lengthDays + ' days)'">
        <div class="flex flex-wrap items-center gap-2">
          <app-sprint-state [state]="d.sprint.state" />
          @if (d.sprint.state !== 'PLANNED') { <app-health-badge [health]="d.summary.health" /> }
          <a routerLink="/sprints" [class]="secondaryBtn">← Sprints</a>
          @if (d.canManage) { <a [routerLink]="[]" fragment="edit" [class]="secondaryBtn">Edit sprint</a> }
          <a routerLink="/board" [queryParams]="{ sprint: d.sprint.id }" [class]="secondaryBtn">Open board</a>
        </div>
      </app-page-header>
      @if (d.sprint.goal) { <p class="mb-4 rounded-md bg-orange-50 px-3 py-2 text-sm text-orange-900"><strong>Goal:</strong> {{ d.sprint.goal }}</p> }
      @if (d.openPause; as op) {
        <p role="status" class="mb-4 rounded-md bg-amber-50 px-3 py-2 text-sm text-amber-900">
          <strong>Paused since {{ fmtDate(op.start) }}</strong>{{ op.reason ? ' — ' + op.reason : '' }}. Its tasks are not scheduled and it takes no share of anyone's hours until you resume it.
        </p>
      }

      <div class="mb-6 grid grid-cols-2 gap-4 lg:grid-cols-5">
        <app-stat [label]="planned() ? 'Planned hours' : 'Committed'" [value]="h(d.summary.committedHours)" [hint]="planned() ? 'Locked in when the sprint starts' : 'Snapshot at sprint start'" />
        <app-stat label="Done" [value]="h(d.summary.doneHours)" [hint]="d.summary.reliabilityPct == null ? null : round(d.summary.reliabilityPct) + '% of commitment'" />
        <app-stat label="Remaining" [value]="h(d.summary.remainingHours)" [hint]="d.summary.openTasks + ' open task(s)'" />
        <app-stat label="Capacity" [value]="h(d.summary.totalCapacity)" [hint]="loadPct() == null ? 'No members with hours' : 'Load ' + loadPct() + '%'" />
        <app-stat label="Scope change" [value]="round(d.summary.scopeChangePct) + '%'" [hint]="planned() ? 'Measured after start' : '+' + h(d.summary.addedHours) + ' / −' + h(d.summary.removedHours)" />
      </div>

      <div class="grid gap-6 xl:grid-cols-[1fr_22rem]">
        <div class="min-w-0 space-y-6">
          @if (!planned()) {
            <app-card title="Burndown">
              <app-burndown-chart [data]="d.summary.burndown" />
              <p class="mt-2 text-xs text-slate-500">Hours burn down when a task is marked Done. The ideal line falls over working days from the committed hours.</p>
            </app-card>
          }

          <app-card [title]="'Stories and bugs in this sprint (' + d.inSprint.length + ')'">
            @if (itemError()) { <p role="alert" class="mb-2 text-sm text-red-600">{{ itemError() }}</p> }
            @if (d.inSprint.length === 0) {
              <app-empty>Nothing planned yet. Add items from the list below.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Item</th><th [class]="th">Status</th><th [class]="th + ' text-right'">Open hours</th><th [class]="th + ' text-right'">Total hours</th><th [class]="th"></th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (i of d.inSprint; track i.id) {
                      <tr>
                        <td [class]="td"><div class="flex items-center gap-2">
                          <app-type-badge [type]="i.type" [short]="true" />
                          <a [routerLink]="['/items', i.id]" class="font-mono text-xs text-slate-500 hover:underline">{{ i.key }}</a>
                          <a [routerLink]="['/items', i.id]" class="hover:underline">{{ i.title }}</a>
                          @if (i.blocked) { <app-badge tone="red">Blocked</app-badge> }
                        </div></td>
                        <td [class]="td"><span [class]="'inline-flex rounded-full px-2 py-0.5 text-xs font-medium ' + statusStyle[i.status]">{{ statusLabel[i.status] }}</span></td>
                        <td [class]="td + ' text-right'">{{ h(i.openHours) }}</td>
                        <td [class]="td + ' text-right'">{{ h(i.totalHours) }}</td>
                        <td [class]="td + ' text-right'">@if (editable()) {
                          <button type="button" [class]="dangerSmall" [disabled]="busy()" (click)="moveItem(i.id, null)">Remove</button>
                        }</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </app-card>

          @if (editable()) {
            <app-card [title]="'Add from backlog (' + d.candidates.length + ')'" hasActions>
              <form actions class="flex gap-2" (submit)="$event.preventDefault(); search(sq.value)">
                <input #sq name="q" [value]="q()" placeholder="Search title…" class="w-40 rounded-md border border-slate-300 px-2 py-1 text-sm" />
                <button class="rounded-md border border-slate-300 px-2 py-1 text-sm">Search</button>
              </form>
              @if (d.candidates.length === 0) {
                <app-empty>No stories or bugs waiting in the backlog of this line of business.</app-empty>
              } @else {
                <div class="overflow-x-auto">
                  <table [class]="table">
                    <thead><tr><th [class]="th">Item</th><th [class]="th">Priority</th><th [class]="th">Status</th><th [class]="th + ' text-right'">Hours</th><th [class]="th"></th></tr></thead>
                    <tbody class="divide-y divide-slate-100">
                      @for (i of d.candidates; track i.id) {
                        <tr>
                          <td [class]="td"><div class="flex items-center gap-2">
                            <app-type-badge [type]="i.type" [short]="true" />
                            <span class="font-mono text-xs text-slate-500">{{ i.key }}</span>
                            <a [routerLink]="['/items', i.id]" class="hover:underline">{{ i.title }}</a>
                          </div></td>
                          <td [class]="td + ' text-xs'">{{ i.priority }}</td>
                          <td [class]="td"><span [class]="'inline-flex rounded-full px-2 py-0.5 text-xs font-medium ' + statusStyle[i.status]">{{ statusLabel[i.status] }}</span></td>
                          <td [class]="td + ' text-right'">{{ h(i.hours) }}@if (i.missing > 0 || i.taskCount === 0) {
                            <span class="ml-1 text-amber-700" [title]="i.taskCount === 0 ? 'No tasks yet' : i.missing + ' task(s) without estimate'">⚠</span> }</td>
                          <td [class]="td + ' text-right'"><button type="button" [class]="primarySmall" [disabled]="busy()" (click)="moveItem(i.id, d.sprint.id)">Add to sprint</button></td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              }
            </app-card>
          }
        </div>

        <div class="min-w-0 space-y-6">
          @if (!planned()) {
            <app-card [title]="'Health — ' + healthText(d.summary.health.level)">
              <div class="mb-3 text-3xl font-semibold text-slate-900">{{ d.summary.health.score }}<span class="text-base text-slate-400"> / 100</span></div>
              <app-health-parts [parts]="d.summary.health.parts" />
            </app-card>
          }

          @if (d.canRun) {
            <app-card title="Sprint status">
              @if (d.sprint.state === 'PLANNED') {
                <p class="mb-2 text-xs text-slate-500">Starting saves a snapshot of the planned hours. Scope changes are measured against it.</p>
                <button type="button" [class]="primaryBtn + ' w-full'" [disabled]="status.pending()" (click)="run('start')">Start sprint</button>
              }
              @if (d.sprint.state === 'ACTIVE') {
                <form class="space-y-2" (submit)="$event.preventDefault(); run('pause', pf)" #pf>
                  <p class="text-xs text-slate-500">Pause the sprint when the team has to stop working on it (for example they were pulled onto something urgent). While paused its tasks are not scheduled and it takes no share of anyone's hours.</p>
                  <app-field label="Paused from"><input appField type="date" name="date" required [min]="d.sprint.start" [max]="d.today" [value]="d.today" /></app-field>
                  <app-field label="Reason (optional)"><input appField name="reason" maxlength="500" placeholder="e.g. Production incident" /></app-field>
                  <button type="submit" [class]="secondaryBtn + ' w-full'" [disabled]="status.pending()">Pause sprint</button>
                </form>
              }
              @if (d.sprint.state === 'PAUSED' && d.openPause) {
                <form class="space-y-2" (submit)="$event.preventDefault(); run('resume', rf)" #rf>
                  <app-field label="Back to work on" hint="The first day the team works on the sprint again.">
                    <input appField type="date" name="date" required [min]="d.openPause.start" [max]="d.today" [value]="d.today" />
                  </app-field>
                  <label class="flex items-start gap-2 text-sm text-slate-700">
                    <input type="checkbox" name="extend" checked class="mt-1" />
                    <span>Move the end date out by the working days it was paused
                      <span class="block text-xs text-slate-500">{{ d.pausedWorkingDays > 0 ? d.pausedWorkingDays + ' working day(s) so far: ' + fmtDate(d.sprint.end) + ' → ' + fmtDate(d.extendedEnd) + ' if you resume today.' : 'No working days have been lost so far.' }}</span>
                    </span>
                  </label>
                  <button type="submit" [class]="primaryBtn + ' w-full'" [disabled]="status.pending()">Resume sprint</button>
                </form>
              }
              @if (d.sprint.state === 'ACTIVE' || d.sprint.state === 'PAUSED') {
                <form class="mt-4 space-y-2 border-t border-slate-200 pt-4" (submit)="$event.preventDefault(); run('close', cf)" #cf>
                  <app-field label="Unfinished stories and bugs go to" hint="Finished tasks stay in this sprint.">
                    <select appField name="carryTo">
                      <option value="">Back to the backlog</option>
                      @for (x of d.otherOpen; track x.id) { <option [value]="x.id">{{ x.name }} ({{ fmtDate(x.start) }})</option> }
                    </select>
                  </app-field>
                  <button type="submit" [class]="secondaryBtn + ' w-full'" [disabled]="status.pending()">Close sprint</button>
                </form>
              }
              @if (d.sprint.state === 'CLOSED') { <p class="text-sm text-slate-600">{{ closedText() }}</p> }
              <app-form-status [state]="status.state()" />
              @if (d.sprint.state === 'PLANNED' && d.canManage) {
                <div class="mt-4 border-t border-slate-200 pt-4">
                  <app-delete-button [path]="'sprints/' + d.sprint.id" label="Delete sprint" [confirmText]="'Delete ' + d.sprint.name + '? Its items go back to the backlog.'" (done)="router.navigateByUrl('/sprints')" />
                </div>
              }
            </app-card>
          }
          @if (d.sprint.state === 'CLOSED' && !d.canRun) {
            <app-card title="Sprint status"><p class="text-sm text-slate-600">{{ closedText() }}</p></app-card>
          }

          @if (d.canManage) {
            <div id="edit" class="scroll-mt-4">
              <app-card title="Edit sprint">
                <form class="space-y-3" (submit)="$event.preventDefault(); save(ef)" #ef>
                  <app-field label="Name"><input appField name="name" required maxlength="100" [value]="d.sprint.name" /></app-field>
                  <div class="grid grid-cols-2 gap-3">
                    <app-field label="Start"><input appField type="date" name="startDate" required [value]="d.sprint.start" [readOnly]="d.sprint.state === 'CLOSED'" /></app-field>
                    <app-field label="End"><input appField type="date" name="endDate" required [value]="d.sprint.end" [readOnly]="d.sprint.state === 'CLOSED'" /></app-field>
                  </div>
                  <app-field label="Goal"><textarea appField name="goal" maxlength="1000" [value]="d.sprint.goal"></textarea></app-field>
                  @if (d.sprint.state === 'CLOSED') {
                    <p class="text-xs text-slate-500">A closed sprint keeps its dates because its results are saved. You can still change its name and goal.</p>
                  } @else if (d.sprint.state !== 'PLANNED') {
                    <p class="text-xs text-slate-500">Moving the dates of a running sprint does not change the capacity taken from the planning sheet.</p>
                  }
                  <button type="submit" [class]="secondaryBtn" [disabled]="editForm.pending()">{{ editForm.pending() ? 'Saving…' : 'Save changes' }}</button>
                  <app-form-status [state]="editForm.state()" />
                </form>
              </app-card>
            </div>
          }

          @if (d.sprint.pauses.length > 0) {
            <app-card [title]="'Pauses (' + d.sprint.pauses.length + ')'">
              <ul class="space-y-3 text-sm">
                @for (p of d.sprint.pauses; track p.id) {
                  <li class="border-l-2 border-amber-300 pl-3">
                    <div class="font-medium text-slate-800">{{ fmtDate(p.start) }} → {{ p.resumedOn ? fmtDate(p.resumedOn) : 'still paused' }}</div>
                    <div class="text-xs text-slate-500">{{ p.workingDays }} working day(s){{ p.extendedByDays > 0 ? ', end date moved out by ' + p.extendedByDays : p.resumedOn ? ', end date not moved' : '' }}</div>
                    @if (p.reason) { <div class="text-slate-600">{{ p.reason }}</div> }
                  </li>
                }
              </ul>
            </app-card>
          }
        </div>
      </div>

      <app-card title="Capacity and load" sectionClass="mt-6">
        @if (d.capacity.length === 0) {
          <app-empty>No members have hours in {{ d.sprint.squadName }}. Add members on the Members page.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr>
                <th [class]="th">Member</th><th [class]="th + ' text-right'">Capacity</th><th [class]="th + ' text-right'">Assigned</th><th [class]="th + ' text-right'">Remaining</th>
                <th [class]="th">Load</th><th [class]="th + ' text-right'">Done</th>
                @if (editable()) { <th [class]="th">Share while overlapping</th> }
              </tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (r of d.capacity; track r.id) {
                  <tr>
                    <td [class]="td">{{ r.name }}@if (r.plan; as p) {
                      <div class="text-xs text-slate-500">Initial {{ h(p.initial) }} − meetings {{ h(p.meetings) }} − vacation {{ h(p.vacation) }} − other {{ h(p.other + p.excuses) }}</div> }</td>
                    <td [class]="td + ' text-right'">{{ h(r.capacity) }}</td>
                    <td [class]="td + ' text-right'">{{ h(r.assigned) }}</td>
                    <td [class]="td + ' text-right' + (r.assigned > r.capacity + 0.01 ? ' font-medium text-red-700' : '')">{{ h(round2(r.capacity - r.assigned)) }}</td>
                    <td [class]="td"><app-load-bar [assigned]="r.assigned" [capacity]="r.capacity" /></td>
                    <td [class]="td + ' text-right'">{{ h(r.done) }}</td>
                    @if (editable()) {
                      <td [class]="td">
                        <form class="flex items-center gap-1" (submit)="$event.preventDefault(); share(r, pi.value)">
                          <input #pi type="number" name="percent" min="0" max="100" step="5" placeholder="auto" [value]="r.share ?? ''"
                            class="w-20 rounded-lg border border-slate-300 px-2 py-1 text-xs" [attr.aria-label]="'Percent of ' + r.name + '\\'s hours for this sprint'" />
                          <span class="text-xs text-slate-500">%</span>
                          <button type="submit" [class]="secondarySmall">Set</button>
                        </form>
                        @if (shareMsg()[r.id]; as m) { <span [class]="m.error ? 'text-xs text-red-600' : 'text-xs text-green-700'">{{ m.error ?? m.message }}</span> }
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        <div class="mt-3 space-y-1 text-xs text-slate-500">
          <p>Capacity = the member's hours for this line of business (hours reserved for it, plus its share of the squad's unreserved hours) after weekends, holidays and leave.
            For members taken from the sprint planning sheet, capacity is the sheet's Final Buffer: initial hours minus meetings, vacation and other fixed work. Remaining = capacity − assigned.</p>
          @if (d.overlapping.length > 0) {
            <p class="text-amber-700">Overlaps with {{ d.overlapping.join(', ') }}: on shared days each sprint gets an equal share of a member's hours unless you set a percent above.{{ d.summary.overAllocated ? ' Some shares add up to more than 100%.' : '' }}</p>
          } @else {
            <p>No other sprint of this squad overlaps, so the sprint gets all of each member's hours.</p>
          }
        </div>
      </app-card>
    } @else if (notFound()) {
      <app-card><app-empty>This sprint no longer exists. <a routerLink="/sprints" class="text-orange-700 hover:underline">Back to sprints</a></app-empty></app-card>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class SprintPage {
  private api = inject(Api);
  readonly router = inject(Router);
  id = input.required<string>();
  readonly data = signal<SprintData | null>(null);
  readonly notFound = signal(false);
  readonly q = signal('');
  readonly busy = signal(false);
  readonly itemError = signal<string | null>(null);
  readonly shareMsg = signal<Record<string, FormState>>({});
  readonly status = new FormRunner();
  readonly editForm = new FormRunner();
  readonly planned = computed(() => this.data()?.sprint.state === 'PLANNED');
  readonly editable = computed(() => !!this.data() && this.data()!.sprint.state !== 'CLOSED' && this.data()!.canManage);
  readonly loadPct = computed(() => {
    const s = this.data()?.summary;
    return s && s.totalCapacity > 0 ? Math.round((s.currentHours / s.totalCapacity) * 100) : null;
  });
  readonly closedText = computed(() => {
    const d = this.data()!;
    return `Closed ${d.sprint.closedAt ? formatDate(d.sprint.closedAt) : ''}. Carried over: ${d.summary.carriedOverItems} of ${d.summary.committedItems} committed item(s).`;
  });
  readonly statusLabel = STATUS_LABEL;
  readonly statusStyle = STATUS_STYLE;
  readonly primaryBtn = buttonClass();
  readonly secondaryBtn = buttonClass('secondary');
  readonly primarySmall = buttonClass('primary', 'px-2 py-1 text-xs');
  readonly secondarySmall = buttonClass('secondary', 'px-2 py-1 text-xs');
  readonly dangerSmall = buttonClass('danger', 'px-2 py-1 text-xs');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  h = fmtH;
  fmtDate = formatDate;
  healthText = healthText;
  round = Math.round;
  round2 = (n: number) => Math.round(n * 100) / 100;

  constructor() {
    effect(() => {
      this.id();
      untracked(() => {
        this.data.set(null);
        this.status.clear();
        this.editForm.clear();
        void this.load();
      });
    });
  }

  async load(): Promise<void> {
    try {
      this.data.set(await this.api.get<SprintData>(`sprints/${this.id()}`, { q: this.q() }));
      this.notFound.set(false);
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) this.notFound.set(true);
      else throw e;
    }
  }

  async search(q: string): Promise<void> {
    this.q.set(q.trim());
    await this.load();
  }

  async moveItem(itemId: string, sprintId: string | null): Promise<void> {
    this.busy.set(true);
    this.itemError.set(null);
    try {
      await this.api.put(`items/${itemId}/sprint`, { sprintId });
      await this.load();
    } catch (e) {
      this.itemError.set(e instanceof Error ? e.message : 'This change was not saved.');
    } finally {
      this.busy.set(false);
    }
  }

  async run(action: 'start' | 'pause' | 'resume' | 'close', form?: HTMLFormElement): Promise<void> {
    const v = form ? new FormData(form) : null;
    const body = { date: v?.get('date'), reason: v?.get('reason') ?? '', extend: v?.get('extend') === 'on', carryTo: v?.get('carryTo') ?? null };
    const done = { start: 'Sprint started.', pause: 'Sprint paused.', resume: 'Sprint resumed.', close: 'Sprint closed.' }[action];
    const r = await this.status.run(() => this.api.post(`sprints/${this.id()}/${action}`, body), done);
    if (r) await this.load();
  }

  async save(form: HTMLFormElement): Promise<void> {
    const v = new FormData(form);
    const d = this.data()!;
    const r = await this.editForm.run(() =>
      this.api.put(`sprints/${this.id()}`, { name: v.get('name'), goal: v.get('goal'), startDate: v.get('startDate'), endDate: v.get('endDate'), releaseId: d.sprint.releaseId }),
    );
    if (r) await this.load();
  }

  async share(r: CapacityRow, value: string): Promise<void> {
    try {
      await this.api.put(`sprints/${this.id()}/shares`, { memberId: r.id, percent: value === '' ? null : value });
      this.shareMsg.set({ ...this.shareMsg(), [r.id]: { message: 'Saved.' } });
      await this.load();
    } catch (e) {
      this.shareMsg.set({ ...this.shareMsg(), [r.id]: { error: e instanceof Error ? e.message : 'Not saved.' } });
    }
  }
}
