import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import {
  BadgeComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, PageHeaderComponent, buttonClass, tableClass, tdClass, thClass,
} from '../shared/ui';
import { BackLinkComponent, DeleteButtonComponent } from '../shared/widgets';

const filterInput = 'rounded-md border border-slate-300 px-2 py-1 text-sm';
const filterButton = 'rounded-md border border-slate-300 px-2 py-1 text-sm';

type SquadRow = { id: string; name: string; description: string; sprintLengthDays: number | null; lobs: string[]; members: number; weeklyHours: number };

// ===================== Squads =====================

@Component({
  selector: 'app-squads',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent],
  template: `
    <app-page-header title="Squads" description="Create, edit and remove squads at any time." />
    <div class="grid gap-6 xl:grid-cols-[1fr_22rem]">
      <app-card [title]="'All squads (' + squads().length + ')'" hasActions>
        <form actions class="flex flex-wrap gap-2" (submit)="$event.preventDefault(); search(qi.value)">
          <input #qi name="q" [value]="q()" placeholder="Search…" [class]="filterInput + ' w-40'" />
          <button [class]="filterButton">Search</button>
        </form>
        @if (squads().length === 0) {
          <app-empty>{{ q() ? 'No squads match your search.' : 'No squads yet — add one using the form.' }}</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">Name</th><th [class]="th">Lines of Business</th><th [class]="th">Members</th><th [class]="th">Weekly hours</th><th [class]="th">Sprint length</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (s of squads(); track s.id) {
                  <tr>
                    <td [class]="td">
                      <a [routerLink]="['/squads', s.id]" class="font-medium text-orange-700 hover:underline">{{ s.name }}</a>
                      @if (s.description) { <div class="text-xs text-slate-500">{{ s.description }}</div> }
                    </td>
                    <td [class]="td">{{ s.lobs.join(', ') || '—' }}</td>
                    <td [class]="td">{{ s.members }}</td>
                    <td [class]="td">{{ s.weeklyHours.toFixed(1) }} h</td>
                    <td [class]="td">
                      {{ s.sprintLengthDays ?? defaultSprint() }} days
                      @if (s.sprintLengthDays == null) { <span class="text-xs text-slate-400"> (default)</span> }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
      @if (edit()) {
        <app-card title="Add squad">
          <form class="space-y-3" (submit)="$event.preventDefault(); add(f)" #f>
            <app-field label="Name"><input appField name="name" required maxlength="100" /></app-field>
            <app-field label="Description"><textarea appField name="description" maxlength="1000" rows="2"></textarea></app-field>
            <app-field label="Sprint length (days)" [hint]="'Leave empty to use the system default (' + defaultSprint() + ' days).'">
              <input appField type="number" name="sprintLengthDays" min="1" max="365" />
            </app-field>
            <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Add squad' }}</button>
            <app-form-status [state]="form.state()" />
          </form>
        </app-card>
      }
    </div>
  `,
})
export class SquadsPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly edit = computed(() => this.session.can('squads.manage'));
  readonly squads = signal<SquadRow[]>([]);
  readonly defaultSprint = signal(14);
  readonly q = signal(this.route.snapshot.queryParamMap.get('q') ?? '');
  readonly form = new FormRunner();
  readonly btn = buttonClass();
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly filterInput = filterInput;
  readonly filterButton = filterButton;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    const r = await this.api.get<{ squads: SquadRow[]; defaultSprintLengthDays: number }>('squads', { q: this.q() });
    this.squads.set(r.squads);
    this.defaultSprint.set(r.defaultSprintLengthDays);
  }

  async search(q: string): Promise<void> {
    this.q.set(q);
    await this.router.navigate([], { queryParams: { q: q || null } });
    await this.load();
  }

  async add(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.form.run(() => this.api.post('squads', Object.fromEntries(f.entries())));
    if (r) {
      form.reset();
      await this.load();
    }
  }
}

interface SquadDetail {
  squad: {
    id: string; name: string; description: string; sprintLengthDays: number | null; updatedAt: string;
    lobs: { id: string; name: string; sprintLengthDays: number | null }[];
    memberships: { id: string; weeklyHours: number; member: { id: string; name: string; role: string; active: boolean } }[];
  };
  defaultSprintLengthDays: number;
}

@Component({
  selector: 'app-squad',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, BadgeComponent, BackLinkComponent, DeleteButtonComponent],
  template: `
    @if (data(); as d) {
      <app-page-header [title]="d.squad.name" description="Squad details"><app-back-link to="/squads">← Back to squads</app-back-link></app-page-header>
      <div class="grid gap-6 xl:grid-cols-[22rem_1fr]">
        <app-card title="Edit squad">
          <form class="space-y-3" (submit)="$event.preventDefault(); save(f)" #f>
            <fieldset [disabled]="!edit()" class="contents">
              <app-field label="Name"><input appField name="name" required maxlength="100" [value]="d.squad.name" /></app-field>
              <app-field label="Description"><textarea appField name="description" maxlength="1000" rows="2" [value]="d.squad.description"></textarea></app-field>
              <app-field label="Sprint length (days)" [hint]="'Leave empty to use the system default (' + d.defaultSprintLengthDays + ' days).'">
                <input appField type="number" name="sprintLengthDays" min="1" max="365" [value]="d.squad.sprintLengthDays ?? ''" />
              </app-field>
            </fieldset>
            @if (edit()) { <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Save changes' }}</button> }
            <app-form-status [state]="form.state()" />
          </form>
          @if (edit()) {
            <div class="mt-6 border-t border-slate-200 pt-4">
              <app-delete-button [path]="'squads/' + d.squad.id" label="Delete squad" [confirmText]="'Delete squad &quot;' + d.squad.name + '&quot;? This cannot be undone.'" (done)="gone()" />
            </div>
          }
        </app-card>
        <div class="space-y-6">
          <app-card [title]="'Lines of Business (' + d.squad.lobs.length + ')'" hasActions>
            <a actions routerLink="/lobs" [class]="small">Manage</a>
            @if (d.squad.lobs.length === 0) {
              <app-empty>This squad owns no lines of business yet.</app-empty>
            } @else {
              <ul class="divide-y divide-slate-100">
                @for (l of d.squad.lobs; track l.id) {
                  <li class="flex justify-between py-2 text-sm">
                    <a [routerLink]="['/lobs', l.id]" class="font-medium text-orange-700 hover:underline">{{ l.name }}</a>
                    <span class="text-slate-500">Sprint: {{ l.sprintLengthDays ?? d.squad.sprintLengthDays ?? d.defaultSprintLengthDays }} days</span>
                  </li>
                }
              </ul>
            }
          </app-card>
          <app-card [title]="'Members (' + d.squad.memberships.length + ')'" hasActions>
            <a actions routerLink="/members" [class]="small">Manage</a>
            @if (d.squad.memberships.length === 0) {
              <app-empty>No members in this squad yet.</app-empty>
            } @else {
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Name</th><th [class]="th">Role</th><th [class]="th">Hours / week</th><th [class]="th">Status</th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (m of d.squad.memberships; track m.id) {
                      <tr>
                        <td [class]="td"><a [routerLink]="['/members', m.member.id]" class="font-medium text-orange-700 hover:underline">{{ m.member.name }}</a></td>
                        <td [class]="td">{{ m.member.role || '—' }}</td>
                        <td [class]="td">{{ m.weeklyHours }} h</td>
                        <td [class]="td">@if (m.member.active) { <app-badge tone="green">Active</app-badge> } @else { <app-badge>Inactive</app-badge> }</td>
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
export class SquadPage {
  private api = inject(Api);
  private router = inject(Router);
  private id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  private session = inject(Session);
  readonly edit = computed(() => this.session.can('squads.manage'));
  readonly data = signal<SquadDetail | null>(null);
  readonly form = new FormRunner();
  readonly btn = buttonClass();
  readonly small = buttonClass('secondary', 'px-2 py-1 text-xs');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;

  async ngOnInit(): Promise<void> {
    this.data.set(await this.api.get<SquadDetail>(`squads/${this.id}`));
  }

  async save(form: HTMLFormElement): Promise<void> {
    const r = await this.form.run(() => this.api.put<{ redirect: string }>(`squads/${this.id}`, Object.fromEntries(new FormData(form).entries())));
    if (r) await this.router.navigateByUrl('/squads');
  }

  gone(): void {
    void this.router.navigateByUrl('/squads');
  }
}

// ===================== Lines of Business =====================

type SquadOption = { id: string; name: string; sprintLengthDays: number | null };
type LobRow = { id: string; name: string; key: string; description: string; squadId: string; sprintLengthDays: number | null; squad: SquadOption; items: number };

@Component({
  selector: 'app-lobs',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent],
  template: `
    <app-page-header title="Lines of Business" description="Each line of business (project) is owned by one squad and has its own sprints." />
    <div class="grid gap-6 xl:grid-cols-[1fr_22rem]">
      <app-card [title]="'Lines of Business (' + lobs().length + ')'" hasActions>
        <form actions class="flex flex-wrap gap-2" (submit)="$event.preventDefault(); filter(sq.value, qi.value)">
          <select #sq name="squad" [class]="filterInput">
            <option value="">All squads</option>
            @for (s of squads(); track s.id) { <option [value]="s.id" [selected]="s.id === squad()">{{ s.name }}</option> }
          </select>
          <input #qi name="q" [value]="q()" placeholder="Search…" [class]="filterInput + ' w-36'" />
          <button [class]="filterButton">Filter</button>
        </form>
        @if (lobs().length === 0) {
          <app-empty>{{ squad() || q() ? 'Nothing matches these filters.' : 'No lines of business yet.' }}</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">Code</th><th [class]="th">Name</th><th [class]="th">Squad</th><th [class]="th">Items</th><th [class]="th">Sprint length</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (l of lobs(); track l.id) {
                  <tr>
                    <td [class]="td + ' font-mono text-xs font-semibold'">{{ l.key }}</td>
                    <td [class]="td">
                      <a [routerLink]="['/lobs', l.id]" class="font-medium text-orange-700 hover:underline">{{ l.name }}</a>
                      @if (l.description) { <div class="text-xs text-slate-500">{{ l.description }}</div> }
                    </td>
                    <td [class]="td"><a [routerLink]="['/squads', l.squad.id]" class="hover:underline">{{ l.squad.name }}</a></td>
                    <td [class]="td"><a routerLink="/backlog" [queryParams]="{ lob: l.id }" class="hover:underline">{{ l.items }}</a></td>
                    <td [class]="td">
                      {{ l.sprintLengthDays ?? l.squad.sprintLengthDays ?? defaultSprint() }} days
                      @if (l.sprintLengthDays == null) { <span class="text-xs text-slate-400"> ({{ l.squad.sprintLengthDays == null ? 'default' : 'from squad' }})</span> }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
      @if (edit()) {
        <app-card title="Add line of business">
          @if (squads().length === 0) {
            <app-empty>Create a squad first. <a routerLink="/squads" [class]="small + ' ml-1'">Go to squads</a></app-empty>
          } @else {
            <form class="space-y-3" (submit)="$event.preventDefault(); add(f)" #f>
              <div class="grid grid-cols-[1fr_7rem] gap-3">
                <app-field label="Name"><input appField name="name" required maxlength="100" /></app-field>
                <app-field label="Code"><input appField extraClass="uppercase" name="key" required minlength="2" maxlength="6" pattern="[A-Za-z][A-Za-z0-9]{1,5}" placeholder="RB" title="2-6 letters or digits, starting with a letter" /></app-field>
              </div>
              <p class="-mt-1 text-xs text-slate-500">The code starts every item ID in this line of business, e.g. RB-12.</p>
              <app-field label="Owning squad">
                <select appField name="squadId" required>
                  <option value="" disabled [selected]="!squad()">Choose a squad…</option>
                  @for (s of squads(); track s.id) { <option [value]="s.id" [selected]="s.id === squad()">{{ s.name }}</option> }
                </select>
              </app-field>
              <app-field label="Description"><textarea appField name="description" maxlength="1000" rows="2"></textarea></app-field>
              <app-field label="Sprint length (days)" hint="Leave empty to use the squad's length (or the system default)."><input appField type="number" name="sprintLengthDays" min="1" max="365" /></app-field>
              <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Add line of business' }}</button>
              <app-form-status [state]="form.state()" />
            </form>
          }
        </app-card>
      }
    </div>
  `,
})
export class LobsPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private session = inject(Session);
  readonly edit = computed(() => this.session.can('lobs.manage'));
  readonly lobs = signal<LobRow[]>([]);
  readonly squads = signal<SquadOption[]>([]);
  readonly defaultSprint = signal(14);
  readonly squad = signal(this.route.snapshot.queryParamMap.get('squad') ?? '');
  readonly q = signal(this.route.snapshot.queryParamMap.get('q') ?? '');
  readonly form = new FormRunner();
  readonly btn = buttonClass();
  readonly small = buttonClass('secondary', 'px-2 py-1 text-xs');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly filterInput = filterInput;
  readonly filterButton = filterButton;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    const r = await this.api.get<{ lobs: LobRow[]; squads: SquadOption[]; defaultSprintLengthDays: number }>('lobs', { squad: this.squad(), q: this.q() });
    this.lobs.set(r.lobs);
    this.squads.set(r.squads);
    this.defaultSprint.set(r.defaultSprintLengthDays);
  }

  async filter(squad: string, q: string): Promise<void> {
    this.squad.set(squad);
    this.q.set(q);
    await this.router.navigate([], { queryParams: { squad: squad || null, q: q || null } });
    await this.load();
  }

  async add(form: HTMLFormElement): Promise<void> {
    const r = await this.form.run(() => this.api.post('lobs', Object.fromEntries(new FormData(form).entries())));
    if (r) {
      form.reset();
      await this.load();
    }
  }
}

interface LobDetail {
  lob: LobRow & { updatedAt: string };
  squads: SquadOption[];
  defaultSprintLengthDays: number;
}

@Component({
  selector: 'app-lob',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, FieldComponent, FieldDirective, FormStatusComponent, BackLinkComponent, DeleteButtonComponent],
  template: `
    @if (data(); as d) {
      <app-page-header [title]="d.lob.name" [description]="'Owned by ' + d.lob.squad.name + ' · Sprint length ' + (d.lob.sprintLengthDays ?? d.lob.squad.sprintLengthDays ?? d.defaultSprintLengthDays) + ' days'">
        <app-back-link to="/lobs">← Back to lines of business</app-back-link>
      </app-page-header>
      <app-card title="Edit line of business" sectionClass="max-w-xl">
        <form class="space-y-3" (submit)="$event.preventDefault(); save(f)" #f>
          <fieldset [disabled]="!edit()" class="contents">
            <div class="grid grid-cols-[1fr_7rem] gap-3">
              <app-field label="Name"><input appField name="name" required maxlength="100" [value]="d.lob.name" /></app-field>
              <app-field label="Code"><input appField extraClass="uppercase" name="key" required minlength="2" maxlength="6" pattern="[A-Za-z][A-Za-z0-9]{1,5}" [value]="d.lob.key" title="2-6 letters or digits, starting with a letter" /></app-field>
            </div>
            <p class="-mt-1 text-xs text-slate-500">The code starts every item ID in this line of business, e.g. RB-12.</p>
            <app-field label="Owning squad">
              <select appField name="squadId" required>
                @for (s of d.squads; track s.id) { <option [value]="s.id" [selected]="s.id === d.lob.squadId">{{ s.name }}</option> }
              </select>
            </app-field>
            <app-field label="Description"><textarea appField name="description" maxlength="1000" rows="2" [value]="d.lob.description"></textarea></app-field>
            <app-field label="Sprint length (days)" hint="Leave empty to use the squad's length (or the system default)."><input appField type="number" name="sprintLengthDays" min="1" max="365" [value]="d.lob.sprintLengthDays ?? ''" /></app-field>
          </fieldset>
          @if (edit()) { <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Save changes' }}</button> }
          <app-form-status [state]="form.state()" />
        </form>
        @if (edit()) {
          <div class="mt-6 border-t border-slate-200 pt-4">
            <app-delete-button [path]="'lobs/' + d.lob.id" label="Delete line of business" [confirmText]="'Delete &quot;' + d.lob.name + '&quot;? This cannot be undone.'" (done)="gone()" />
          </div>
        }
      </app-card>
    }
  `,
})
export class LobPage {
  private api = inject(Api);
  private router = inject(Router);
  private id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  private session = inject(Session);
  readonly edit = computed(() => this.session.can('lobs.manage'));
  readonly data = signal<LobDetail | null>(null);
  readonly form = new FormRunner();
  readonly btn = buttonClass();

  async ngOnInit(): Promise<void> {
    this.data.set(await this.api.get<LobDetail>(`lobs/${this.id}`));
  }

  async save(form: HTMLFormElement): Promise<void> {
    const r = await this.form.run(() => this.api.put(`lobs/${this.id}`, Object.fromEntries(new FormData(form).entries())));
    if (r) await this.router.navigateByUrl('/lobs');
  }

  gone(): void {
    void this.router.navigateByUrl('/lobs');
  }
}
