import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { formatDate, localToday } from '../shared/format';
import {
  BadgeComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, PageHeaderComponent, buttonClass, cn, fieldClass,
  tableClass, tdClass, thClass,
} from '../shared/ui';
import { BackLinkComponent, BulkDeleteComponent, DeleteButtonComponent } from '../shared/widgets';

const filterInput = 'rounded-md border border-slate-300 px-2 py-1 text-sm';

interface MemberRow {
  id: string; name: string; role: string; active: boolean; onLeave: boolean;
  memberships: { squadName: string; weeklyHours: number; split: { key: string; weeklyHours: number }[] }[];
}

@Component({
  selector: 'app-members',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, BadgeComponent, BulkDeleteComponent, DeleteButtonComponent],
  template: `
    <app-page-header title="Members" description="Squad members are names only — they do not log in. A member can work in several squads." />
    <div class="grid gap-6 xl:grid-cols-[1fr_22rem]">
      <app-card [title]="'Members (' + members().length + ')'" hasActions>
        <form actions class="flex flex-wrap gap-2" (submit)="$event.preventDefault(); filter(sq.value, st.value, qi.value)">
          <select #sq name="squad" [class]="filterInput">
            <option value="">All squads</option>
            @for (s of squads(); track s.id) { <option [value]="s.id" [selected]="s.id === squad()">{{ s.name }}</option> }
          </select>
          <select #st name="status" [class]="filterInput">
            <option value="active" [selected]="status() === 'active'">Active</option>
            <option value="inactive" [selected]="status() === 'inactive'">Inactive</option>
            <option value="all" [selected]="status() === 'all'">All</option>
          </select>
          <input #qi name="q" [value]="q()" placeholder="Name or role…" [class]="filterInput + ' w-36'" />
          <button [class]="filterInput">Filter</button>
        </form>
        @if (members().length === 0) {
          <app-empty>No members match these filters.</app-empty>
        } @else {
          @if (edit()) {
            <app-bulk-delete path="members/delete" [ids]="selectedIds()" [allChecked]="allChecked()" noun="member"
              warning="Their tasks become unassigned, and their squad hours, leave and standup notes are removed. This cannot be undone."
              (toggleAll)="toggleAll($event)" (done)="afterDelete()" />
          }
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead>
                <tr>
                  @if (edit()) { <th [class]="th + ' w-8'"></th> }
                  <th [class]="th">Name</th><th [class]="th">Role</th><th [class]="th">Squads (hours / week)</th><th [class]="th">Total / week</th><th [class]="th">Status</th>
                  @if (edit()) { <th [class]="th"></th> }
                </tr>
              </thead>
              <tbody class="divide-y divide-slate-100">
                @for (m of members(); track m.id) {
                  <tr>
                    @if (edit()) {
                      <td [class]="td"><input type="checkbox" name="id" [value]="m.id" [checked]="selected().has(m.id)" (change)="toggle(m.id, $any($event.target).checked)" [attr.aria-label]="'Select ' + m.name" /></td>
                    }
                    <td [class]="td"><a [routerLink]="['/members', m.id]" class="font-medium text-orange-700 hover:underline">{{ m.name }}</a></td>
                    <td [class]="td">{{ m.role || '—' }}</td>
                    <td [class]="td">@if (m.memberships.length === 0) { <span class="text-slate-400">No squad</span> } @else { {{ squadsText(m) }} }</td>
                    <td [class]="td">{{ total(m) }} h</td>
                    <td [class]="td + ' space-x-1'">
                      @if (m.active) { <app-badge tone="green">Active</app-badge> } @else { <app-badge>Inactive</app-badge> }
                      @if (m.onLeave) { <app-badge tone="amber">On leave</app-badge> }
                    </td>
                    @if (edit()) {
                      <td [class]="td + ' text-right'">
                        <app-delete-button [path]="'members/' + m.id" label="Delete" (done)="load()"
                          [confirmText]="'Delete ' + m.name + '? Their tasks become unassigned, and their squad hours, leave and standup notes are removed. This cannot be undone.'" />
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
      @if (edit()) {
        <app-card title="Add member">
          <form class="space-y-3" (submit)="$event.preventDefault(); add(f)" #f>
            <app-field label="Name"><input appField name="name" required maxlength="100" /></app-field>
            <app-field label="Role" hint="e.g. Backend Developer, QA, BA"><input appField name="role" maxlength="100" /></app-field>
            @if (squads().length === 0) {
              <p class="text-xs text-slate-500">Add a squad first to give the member hours in it.</p>
            } @else {
              <div class="space-y-2">
                <span class="text-[13px] font-medium text-slate-700">Squads and hours per week</span>
                <ul class="divide-y divide-slate-100 rounded-lg border border-slate-200">
                  @for (s of squads(); track s.id) {
                    <li [class]="'flex items-center gap-2 px-3 py-2 ' + (isTicked(s.id) ? 'bg-orange-50/60' : '')">
                      <label class="flex min-w-0 flex-1 items-center gap-2 text-sm">
                        <input type="checkbox" [checked]="isTicked(s.id)" (change)="tick(s.id, $any($event.target).checked)" class="h-4 w-4 accent-orange-500" />
                        <span class="truncate">{{ s.name }}</span>
                      </label>
                      @if (isTicked(s.id)) {
                        <span class="flex items-center gap-1 text-xs text-slate-500">
                          <input type="number" [name]="'hours_' + s.id" step="0.5" min="0" max="168" required [value]="hours()[s.id]"
                            (input)="setHours(s.id, $any($event.target).value)" [class]="fieldCls + ' w-20'" [attr.aria-label]="'Hours per week in ' + s.name" /> h
                        </span>
                      }
                    </li>
                  }
                </ul>
                <p [class]="'text-xs ' + (totalHours() > fullWeek() ? 'text-amber-700' : 'text-slate-500')" aria-live="polite">
                  @if (tickedCount() === 0) { No squad yet. You can also add squads later from the member's page. }
                  @else if (totalHours() > fullWeek()) { Total {{ totalHours() }} h/week, more than a full week ({{ fullWeek() }} h). Check the hours. }
                  @else { Total {{ totalHours() }} h/week of a full week ({{ fullWeek() }} h). }
                </p>
              </div>
            }
            <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Add member' }}</button>
            <app-form-status [state]="form.state()" />
          </form>
        </app-card>
      }
    </div>
  `,
})
export class MembersPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly edit = computed(() => this.session.can('members.manage'));
  readonly members = signal<MemberRow[]>([]);
  readonly squads = signal<{ id: string; name: string }[]>([]);
  readonly fullWeek = signal(40);
  readonly squad = signal(this.route.snapshot.queryParamMap.get('squad') ?? '');
  readonly status = signal(this.route.snapshot.queryParamMap.get('status') ?? 'active');
  readonly q = signal(this.route.snapshot.queryParamMap.get('q') ?? '');
  readonly selected = signal(new Set<string>());
  readonly selectedIds = computed(() => [...this.selected()]);
  readonly allChecked = computed(() => this.members().length > 0 && this.members().every((m) => this.selected().has(m.id)));
  readonly hours = signal<Record<string, string>>({});
  readonly tickedCount = computed(() => Object.keys(this.hours()).length);
  readonly totalHours = computed(() => Math.round(Object.values(this.hours()).reduce((s, v) => s + (Number(v) > 0 ? Number(v) : 0), 0) * 100) / 100);
  readonly form = new FormRunner();
  readonly btn = buttonClass();
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly filterInput = filterInput;
  readonly fieldCls = fieldClass;

  async ngOnInit(): Promise<void> {
    await this.load();
    this.resetHours();
  }

  async load(): Promise<void> {
    const r = await this.api.get<{ members: MemberRow[]; squads: { id: string; name: string }[]; suggestedWeekly: number }>('members', { squad: this.squad(), status: this.status(), q: this.q() });
    this.members.set(r.members);
    this.squads.set(r.squads);
    this.fullWeek.set(r.suggestedWeekly);
    this.selected.set(new Set([...this.selected()].filter((id) => r.members.some((m) => m.id === id))));
  }

  /** The squad filter ticks that squad on the form. */
  private resetHours(): void {
    const pre = this.squad();
    this.hours.set(pre && this.squads().some((s) => s.id === pre) ? { [pre]: String(this.fullWeek()) } : {});
  }

  async filter(squad: string, status: string, q: string): Promise<void> {
    this.squad.set(squad);
    this.status.set(status);
    this.q.set(q);
    await this.router.navigate([], { queryParams: { squad: squad || null, status: status === 'active' ? null : status, q: q || null } });
    await this.load();
    this.resetHours();
  }

  squadsText(m: MemberRow): string {
    return m.memberships.map((ms) => `${ms.squadName} (${ms.weeklyHours}h${ms.split.length ? `: ${ms.split.map((a) => `${a.key} ${a.weeklyHours}h`).join(', ')}` : ''})`).join(', ');
  }

  total(m: MemberRow): number {
    return m.memberships.reduce((s, x) => s + x.weeklyHours, 0);
  }

  toggle(id: string, on: boolean): void {
    const next = new Set(this.selected());
    if (on) next.add(id);
    else next.delete(id);
    this.selected.set(next);
  }

  toggleAll(on: boolean): void {
    this.selected.set(on ? new Set(this.members().map((m) => m.id)) : new Set());
  }

  async afterDelete(): Promise<void> {
    this.selected.set(new Set());
    await this.load();
  }

  /** A newly ticked squad starts with the hours not yet given to the other ticked squads (of a full week). */
  tick(id: string, on: boolean): void {
    const next = { ...this.hours() };
    if (on) {
      const left = Math.round((this.fullWeek() - this.totalHours()) * 100) / 100;
      next[id] = left > 0 ? String(left) : '';
    } else delete next[id];
    this.hours.set(next);
  }

  isTicked(id: string): boolean {
    return id in this.hours();
  }

  setHours(id: string, value: string): void {
    this.hours.set({ ...this.hours(), [id]: value });
  }

  async add(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const squads = Object.entries(this.hours()).map(([squadId, weeklyHours]) => ({ squadId, weeklyHours }));
    const r = await this.form.run(() => this.api.post('members', { name: f.get('name'), role: f.get('role'), squads }));
    if (r) {
      form.reset();
      this.resetHours();
      await this.load();
    }
  }
}

interface MemberDetail {
  member: {
    id: string; name: string; role: string; active: boolean; employeeCode: string; company: string; team: string; hiringDate: string | null; updatedAt: string;
    memberships: { id: string; squadId: string; weeklyHours: number; squadName: string; lobs: { id: string; key: string; name: string; hours: number | null }[]; capacity: (number | null)[] }[];
    leaves: { id: string; startDate: string; endDate: string; note: string; when: 'now' | 'past' | 'upcoming' }[];
    user: { id: string; username: string; active: boolean; role: string } | null;
  };
  squads: { id: string; name: string }[];
  weeks: string[];
  today: string;
  suggestedWeekly: number;
  canManageUsers: boolean;
}

@Component({
  selector: 'app-member',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, BadgeComponent, BackLinkComponent, DeleteButtonComponent],
  template: `
    @if (data(); as d) {
      <app-page-header [title]="d.member.name" [description]="d.member.role || 'Member'"><app-back-link to="/members">← Back to members</app-back-link></app-page-header>
      <div class="grid gap-6 xl:grid-cols-[22rem_1fr]">
        <div class="space-y-6">
          <app-card title="Details">
            <form class="space-y-3" (submit)="$event.preventDefault(); save(df)" #df>
              <fieldset [disabled]="!edit()" class="contents">
                <app-field label="Name"><input appField name="name" required maxlength="100" [value]="d.member.name" /></app-field>
                <app-field label="Role"><input appField name="role" maxlength="100" [value]="d.member.role" /></app-field>
                <div class="grid gap-3 sm:grid-cols-2">
                  <app-field label="Employee code" hint="Shown in the utilization sheet"><input appField name="employeeCode" maxlength="30" [value]="d.member.employeeCode" /></app-field>
                  <app-field label="Company" hint="e.g. ACT Egypt, ACT International"><input appField name="company" maxlength="100" [value]="d.member.company" /></app-field>
                  <app-field label="Team" hint="e.g. Back-End, Front-End, QC"><input appField name="team" maxlength="100" [value]="d.member.team" /></app-field>
                  <app-field label="Hiring date"><input appField type="date" name="hiringDate" [value]="d.member.hiringDate ?? ''" /></app-field>
                </div>
                <label class="flex items-center gap-2 text-sm text-slate-700"><input type="checkbox" name="active" [checked]="d.member.active" /> Active (inactive members are hidden from planning)</label>
              </fieldset>
              @if (edit()) { <button type="submit" [class]="btn" [disabled]="details.pending()">{{ details.pending() ? 'Saving…' : 'Save changes' }}</button> }
              <app-form-status [state]="details.state()" />
            </form>
            @if (edit()) {
              <div class="mt-6 border-t border-slate-200 pt-4">
                <app-delete-button [path]="'members/' + d.member.id" label="Delete member" [confirmText]="'Delete ' + d.member.name + '? Their squad hours and leave will also be removed.'" (done)="gone()" />
              </div>
            }
          </app-card>
          @if (d.canManageUsers) {
            <app-card title="Sign-in access">
              @if (d.member.user; as u) {
                <p class="text-sm text-slate-600">
                  Signs in as <span class="font-mono text-xs">{{ u.username }}</span> with the role <strong>{{ u.role }}</strong>{{ u.active ? '' : ' (disabled)' }}.
                  <a [routerLink]="['/users', u.id]" class="font-medium text-orange-700 hover:underline">Manage account</a>
                </p>
              } @else {
                <div class="space-y-3">
                  <p class="text-sm text-slate-600">{{ d.member.name }} cannot sign in yet.</p>
                  <a routerLink="/users" [queryParams]="{ member: d.member.id }" [class]="btn">Give sign-in access</a>
                </div>
              }
            </app-card>
          }
          @if (edit()) {
            <app-card title="Add leave">
              <form class="space-y-3" (submit)="$event.preventDefault(); addLeave(lf)" #lf>
                <div class="grid grid-cols-2 gap-3">
                  <app-field label="From"><input appField type="date" name="startDate" required [value]="d.today" /></app-field>
                  <app-field label="To (inclusive)"><input appField type="date" name="endDate" required [value]="d.today" /></app-field>
                </div>
                <app-field label="Note"><input appField name="note" maxlength="200" placeholder="e.g. Annual leave" /></app-field>
                <button type="submit" [class]="btn" [disabled]="leave.pending()">{{ leave.pending() ? 'Saving…' : 'Add leave' }}</button>
                <app-form-status [state]="leave.state()" />
              </form>
            </app-card>
          }
        </div>

        <div class="space-y-6">
          <app-card title="Squads and hours per week">
            @if (d.member.memberships.length === 0) {
              <app-empty>Not in any squad yet.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Squad</th><th [class]="th">Hours / week</th><th [class]="th"></th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (ms of d.member.memberships; track ms.id) {
                      <tr>
                        <td [class]="td"><a [routerLink]="['/squads', ms.squadId]" class="font-medium text-orange-700 hover:underline">{{ ms.squadName }}</a></td>
                        <td [class]="td">
                          <form class="flex items-center gap-2" (submit)="$event.preventDefault(); saveHours(ms.squadId, hf)" #hf>
                            <input type="number" name="weeklyHours" step="0.5" min="0" max="168" [value]="ms.weeklyHours" [disabled]="!edit()" [class]="fieldCls + ' w-24'" [attr.aria-label]="'Hours per week in ' + ms.squadName" />
                            @if (edit()) { <button type="submit" [class]="small">Update</button> }
                          </form>
                        </td>
                        <td [class]="td + ' text-right'">
                          @if (edit()) { <app-delete-button [path]="'memberships/' + ms.id" label="Remove" [confirmText]="'Remove ' + d.member.name + ' from ' + ms.squadName + '?'" (done)="load()" /> }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
            <app-form-status [state]="hoursForm.state()" />
            @if (edit() && available().length > 0) {
              <form class="mt-4 grid gap-3 border-t border-slate-200 pt-4 sm:grid-cols-[1fr_8rem_auto] sm:items-end" (submit)="$event.preventDefault(); addSquad(af)" #af>
                <app-field label="Add to squad">
                  <select appField name="squadId" required>
                    <option value="" disabled selected>Choose…</option>
                    @for (s of available(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
                  </select>
                </app-field>
                <app-field label="Hours / week"><input appField type="number" name="weeklyHours" step="0.5" min="0" max="168" [value]="d.suggestedWeekly" required /></app-field>
                <button type="submit" [class]="btn">Add</button>
              </form>
            }
          </app-card>

          @if (splitMemberships().length > 0) {
            <app-card title="Split across lines of business">
              <p class="mb-4 text-sm text-slate-500">
                Optional. A supervisor who shares time between several lines of business can reserve hours for each. Hours you don't reserve stay shared by all of the squad's lines,
                split by the sprints that overlap. A reserved line only gives its hours to its own sprints, tasks and timeline.
              </p>
              <div class="space-y-6">
                @for (ms of splitMemberships(); track ms.id) {
                  <form class="space-y-3 border-t border-slate-200 pt-4 first:border-0 first:pt-0" (submit)="$event.preventDefault(); saveSplit(ms.id, sf)" #sf (input)="splitTick.set(splitTick() + 1)">
                    <p class="text-sm text-slate-600">{{ ms.weeklyHours }} h/week in <strong>{{ ms.squadName }}</strong>. Reserve hours for a line of business, or leave it empty so it shares the remaining hours with the other lines.</p>
                    <div class="grid gap-3 sm:grid-cols-2">
                      @for (l of ms.lobs; track l.id) {
                        <label class="flex items-center justify-between gap-3 rounded-md border border-slate-200 px-3 py-2 text-sm">
                          <span><span class="font-mono text-xs text-slate-500">{{ l.key }}</span> {{ l.name }}</span>
                          <span class="flex items-center gap-1">
                            <input type="number" [name]="l.id" min="0" [max]="ms.weeklyHours" step="0.5" [value]="l.hours ?? ''" [disabled]="!edit()" [class]="fieldCls + ' w-20 py-1 text-right'" [attr.aria-label]="'Hours per week reserved for ' + l.name" />
                            <span class="text-xs text-slate-500">h</span>
                          </span>
                        </label>
                      }
                    </div>
                    <p [class]="left(ms, sf) < 0 ? 'text-sm font-medium text-red-700' : 'text-sm text-slate-600'">
                      {{ left(ms, sf) < 0 ? (-left(ms, sf)) + ' h too many: the lines add up to ' + (ms.weeklyHours - left(ms, sf)) + ' h but the squad hours are ' + ms.weeklyHours + ' h.' : left(ms, sf) + ' h/week stay shared by all lines of ' + ms.squadName + '.' }}
                    </p>
                    @if (edit()) { <button type="submit" [class]="btn" [disabled]="left(ms, sf) < 0">Save split</button> }
                    <app-form-status [state]="splitForms[ms.id].state()" />
                  </form>
                }
              </div>
            </app-card>
          }

          <app-card [title]="'Available hours — next ' + d.weeks.length + ' weeks'">
            @if (d.member.memberships.length === 0) {
              <app-empty>Add the member to a squad to see capacity.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Squad</th>@for (w of d.weeks; track w) { <th [class]="th">Week of {{ fmt(w) }}</th> }</tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (ms of d.member.memberships; track ms.id) {
                      <tr><td [class]="td">{{ ms.squadName }}</td>@for (c of ms.capacity; track $index) { <td [class]="td">{{ c == null ? '—' : c + ' h' }}</td> }</tr>
                    }
                  </tbody>
                </table>
              </div>
            }
            <p class="mt-2 text-xs text-slate-500">After weekends, public holidays and this member's leave.</p>
          </app-card>

          <app-card title="Leave">
            @if (d.member.leaves.length === 0) {
              <app-empty>No leave recorded.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">From</th><th [class]="th">To</th><th [class]="th">Note</th><th [class]="th"></th><th [class]="th"></th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (l of d.member.leaves; track l.id) {
                      <tr [class]="l.when === 'past' ? 'text-slate-400' : ''">
                        <td [class]="td">{{ fmt(l.startDate) }}</td>
                        <td [class]="td">{{ fmt(l.endDate) }}</td>
                        <td [class]="td">{{ l.note || '—' }}</td>
                        <td [class]="td">
                          @if (l.when === 'now') { <app-badge tone="amber">Now</app-badge> } @else if (l.when === 'past') { <app-badge>Past</app-badge> } @else { <app-badge tone="orange">Upcoming</app-badge> }
                        </td>
                        <td [class]="td + ' text-right'">@if (edit()) { <app-delete-button [path]="'leave/' + l.id" confirmText="Delete this leave?" (done)="load()" /> }</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </app-card>
        </div>
      </div>
    }
  `,
})
export class MemberPage {
  private api = inject(Api);
  private router = inject(Router);
  private session = inject(Session);
  private id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  readonly edit = computed(() => this.session.can('members.manage'));
  readonly data = signal<MemberDetail | null>(null);
  readonly available = computed(() => (this.data()?.squads ?? []).filter((s) => !this.data()!.member.memberships.some((m) => m.squadId === s.id)));
  readonly splitMemberships = computed(() => (this.data()?.member.memberships ?? []).filter((m) => m.lobs.length > 0));
  readonly splitForms: Record<string, FormRunner> = {};
  readonly splitTick = signal(0);
  readonly details = new FormRunner();
  readonly leave = new FormRunner();
  readonly hoursForm = new FormRunner();
  readonly btn = buttonClass();
  readonly small = buttonClass('secondary', 'px-2 py-1 text-xs');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly fieldCls = fieldClass;
  readonly fmt = formatDate;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    const d = await this.api.get<MemberDetail>(`members/${this.id}`);
    for (const m of d.member.memberships) this.splitForms[m.id] ??= new FormRunner();
    this.data.set(d);
  }

  /** Hours left shared after the reserved ones (reads the boxes as typed). */
  left(ms: MemberDetail['member']['memberships'][number], form: HTMLFormElement): number {
    void this.splitTick();
    let reserved = 0;
    for (const l of ms.lobs) {
      const v = Number((form.elements.namedItem(l.id) as HTMLInputElement | null)?.value ?? l.hours ?? 0);
      if (v > 0) reserved += v;
    }
    return Math.round((ms.weeklyHours - reserved) * 100) / 100;
  }

  async save(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.details.run(() =>
      this.api.put(`members/${this.id}`, {
        name: f.get('name'), role: f.get('role'), active: f.get('active') === 'on', employeeCode: f.get('employeeCode'), company: f.get('company'), team: f.get('team'), hiringDate: f.get('hiringDate'),
      }),
    );
    if (r) await this.load();
  }

  async saveHours(squadId: string, form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.hoursForm.run(() => this.api.post(`members/${this.id}/memberships`, { squadId, weeklyHours: f.get('weeklyHours') }), () => undefined);
    if (r) await this.load();
  }

  async addSquad(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.hoursForm.run(() => this.api.post(`members/${this.id}/memberships`, { squadId: f.get('squadId'), weeklyHours: f.get('weeklyHours') }), () => undefined);
    if (r) await this.load();
  }

  async saveSplit(membershipId: string, form: HTMLFormElement): Promise<void> {
    const hours = Object.fromEntries(new FormData(form).entries());
    const r = await this.splitForms[membershipId].run(() => this.api.put(`memberships/${membershipId}/split`, { hours }));
    if (r) await this.load();
  }

  async addLeave(form: HTMLFormElement): Promise<void> {
    const r = await this.leave.run(() => this.api.post(`members/${this.id}/leave`, Object.fromEntries(new FormData(form).entries())));
    if (r) await this.load();
  }

  gone(): void {
    void this.router.navigateByUrl('/members');
  }
}
