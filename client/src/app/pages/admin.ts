import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, download } from '../core/api';
import { Session } from '../core/session';
import { formatDate } from '../shared/format';
import {
  BadgeComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, PageHeaderComponent, Tone, buttonClass, downloadClass,
  tableClass, tdClass, thClass,
} from '../shared/ui';
import { BackLinkComponent, DeleteButtonComponent } from '../shared/widgets';

const filterInput = 'rounded-md border border-slate-300 px-2 py-1 text-sm';
type Option = { id: string; name: string };
type Status = { tone: Tone; label: string };

// ===================== user fields =====================

@Component({
  selector: 'app-user-fields',
  standalone: true,
  imports: [FieldComponent, FieldDirective],
  template: `
    <app-field label="Name" hint="As shown in the app"><input appField name="displayName" required maxlength="100" [value]="user()?.displayName ?? ''" /></app-field>
    <app-field label="User name" hint="What they type to sign in. Letters, digits and spaces; capitals do not matter">
      <input appField name="username" required minlength="3" maxlength="60" [value]="user()?.username ?? ''" autocapitalize="none" spellcheck="false" />
    </app-field>
    <app-field label="Work email (optional)" hint='Needed for "Sign in with Microsoft". Must match their Microsoft account'>
      <input appField name="email" type="email" maxlength="200" [value]="user()?.email ?? ''" autocapitalize="none" spellcheck="false" />
    </app-field>
    <app-field label="Role">
      <select appField name="roleId" required>
        <option value="" disabled [selected]="!user()?.roleId">Choose a role…</option>
        @for (r of roles(); track r.id) { <option [value]="r.id" [selected]="r.id === user()?.roleId">{{ r.name }}</option> }
      </select>
    </app-field>
    <app-field label="Member (optional)" hint="Links the account to a squad member">
      <select appField name="memberId">
        <option value="">Not a member</option>
        @for (m of members(); track m.id) { <option [value]="m.id" [selected]="m.id === user()?.memberId">{{ m.name }}</option> }
      </select>
    </app-field>
  `,
})
export class UserFieldsComponent {
  roles = input<Option[]>([]);
  members = input<Option[]>([]);
  user = input<{ displayName?: string; username?: string; email?: string | null; roleId?: string; memberId?: string | null } | null>(null);
}

// ===================== users =====================

interface UsersData {
  users: { id: string; displayName: string; username: string; email: string | null; role: string; builtIn: boolean; member: string | null; lastLoginAt: string | null; status: Status }[];
  roles: Option[];
  freeMembers: Option[];
  preset: { displayName: string; username: string; memberId: string } | null;
  passwordRule: string;
  minPasswordLength: number;
  temporaryPassword: string;
}

@Component({
  selector: 'app-users',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, BadgeComponent, UserFieldsComponent],
  template: `
    <app-page-header title="Users" description="Who can sign in, and with which role. Give any member an account, or add someone who is not a member." />
    @if (data(); as d) {
      <div class="grid gap-6 xl:grid-cols-[1fr_24rem]">
        <app-card [title]="'Users (' + d.users.length + ')'" hasActions>
          <form actions class="flex flex-wrap gap-2" (submit)="$event.preventDefault(); search(qi.value)">
            <input #qi name="q" [value]="q()" placeholder="Search…" [class]="filterInput + ' w-40'" />
            <button [class]="filterInput">Search</button>
          </form>
          @if (d.users.length === 0) {
            <app-empty>No users match your search.</app-empty>
          } @else {
            <div class="overflow-x-auto">
              <table [class]="table">
                <thead><tr><th [class]="th">Name</th><th [class]="th">User name</th><th [class]="th">Role</th><th [class]="th">Member</th><th [class]="th">Last sign-in</th><th [class]="th">Status</th></tr></thead>
                <tbody class="divide-y divide-slate-100">
                  @for (u of d.users; track u.id) {
                    <tr>
                      <td [class]="td">
                        <a [routerLink]="['/users', u.id]" class="font-medium text-orange-700 hover:underline">{{ u.displayName }}</a>
                        @if (u.email) { <div class="text-xs text-slate-500">{{ u.email }}</div> }
                      </td>
                      <td [class]="td + ' font-mono text-xs'">{{ u.username }}</td>
                      <td [class]="td">@if (u.builtIn) { <app-badge tone="orange">{{ u.role }}</app-badge> } @else { {{ u.role }} }</td>
                      <td [class]="td">@if (u.member) { {{ u.member }} } @else { <span class="text-slate-400">—</span> }</td>
                      <td [class]="td + ' text-xs'">{{ u.lastLoginAt ? fmt(u.lastLoginAt) : 'Never' }}</td>
                      <td [class]="td"><app-badge [tone]="u.status.tone">{{ u.status.label }}</app-badge></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </app-card>
        <app-card title="Add a user">
          <form class="space-y-3" (submit)="$event.preventDefault(); add(f)" #f>
            <app-user-fields [roles]="d.roles" [members]="d.freeMembers" [user]="d.preset ? { displayName: d.preset.displayName, username: d.preset.username, memberId: d.preset.memberId } : null" />
            <app-field label="Temporary password" [hint]="d.passwordRule + ' Give it to the person; they choose their own at the first sign-in.'">
              <input appField extraClass="font-mono" name="password" required [minLength]="d.minPasswordLength" [value]="d.temporaryPassword" autocomplete="off" />
            </app-field>
            <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Add user' }}</button>
            <app-form-status [state]="form.state()" />
          </form>
        </app-card>
      </div>
    }
  `,
})
export class UsersPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly data = signal<UsersData | null>(null);
  readonly q = signal(this.route.snapshot.queryParamMap.get('q') ?? '');
  readonly form = new FormRunner();
  readonly btn = buttonClass();
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly filterInput = filterInput;
  readonly fmt = formatDate;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    this.data.set(await this.api.get<UsersData>('users', { q: this.q(), member: this.route.snapshot.queryParamMap.get('member') }));
  }

  async search(q: string): Promise<void> {
    this.q.set(q);
    await this.router.navigate([], { queryParams: { q: q || null } });
    await this.load();
  }

  async add(form: HTMLFormElement): Promise<void> {
    const r = await this.form.run(() => this.api.post<{ redirect: string }>('users', Object.fromEntries(new FormData(form).entries())), () => undefined);
    if (r) await this.router.navigateByUrl(r.redirect);
  }
}

interface UserDetail {
  user: { id: string; displayName: string; username: string; email: string | null; roleId: string; memberId: string | null; active: boolean; role: string; lastLoginAt: string | null; status: Status; locked: boolean; lockedUntil: string | null };
  self: boolean;
  roles: Option[];
  members: Option[];
  passwordRule: string;
  minPasswordLength: number;
  temporaryPassword: string;
}

@Component({
  selector: 'app-user',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, FieldComponent, FieldDirective, FormStatusComponent, BadgeComponent, BackLinkComponent, DeleteButtonComponent, UserFieldsComponent],
  template: `
    @if (data(); as d) {
      <app-page-header [title]="d.user.displayName" [description]="d.user.role + ' · last sign-in ' + (d.user.lastLoginAt ? fmt(d.user.lastLoginAt) : 'never')">
        <app-back-link to="/users">← Users</app-back-link>
      </app-page-header>
      @if (created) {
        <p role="status" class="mb-4 rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">
          User added. Give them their user name <strong>{{ d.user.username }}</strong> and the temporary password you typed; they choose their own at the first sign-in.
        </p>
      }
      <div class="grid gap-6 lg:grid-cols-[1fr_22rem]">
        <app-card title="Account" hasActions>
          <app-badge actions [tone]="d.user.status.tone">{{ d.user.status.label }}</app-badge>
          <form class="space-y-3" (submit)="$event.preventDefault(); save(f, d.self)" #f>
            <app-user-fields [roles]="d.roles" [members]="d.members" [user]="d.user" />
            <label class="flex items-center gap-2 text-sm text-slate-700">
              <input type="checkbox" name="active" [checked]="d.user.active" [disabled]="d.self" /> Can sign in
              @if (d.self) { <span class="text-xs text-slate-500">(you cannot disable yourself)</span> }
            </label>
            <button type="submit" [class]="btn" [disabled]="account.pending()">{{ account.pending() ? 'Saving…' : 'Save' }}</button>
            <app-form-status [state]="account.state()" />
          </form>
        </app-card>
        <div class="space-y-6">
          @if (d.user.locked) {
            <app-card title="Locked">
              <p class="mb-3 text-sm text-slate-600">Locked until {{ d.user.lockedUntil }} (Cairo time) after too many failed sign-ins. Unlock it to let them try again now.</p>
              <button type="button" [class]="btn" (click)="unlock()">Unlock</button>
            </app-card>
          }
          <app-form-status [state]="unlockForm.state()" />
          <app-card title="Reset password">
            <p class="mb-3 text-sm text-slate-500">Sets a temporary password, unlocks the account and signs them out everywhere. They choose their own at the next sign-in.</p>
            <form class="space-y-3" (submit)="$event.preventDefault(); reset(rf)" #rf>
              <app-field label="Temporary password" [hint]="d.passwordRule">
                <input appField extraClass="font-mono" name="password" required [minLength]="d.minPasswordLength" [value]="d.temporaryPassword" autocomplete="off" />
              </app-field>
              <button type="submit" [class]="secondary">Reset password</button>
              <app-form-status [state]="resetForm.state()" />
            </form>
          </app-card>
          @if (!d.self) {
            <app-card title="Delete">
              <p class="mb-3 text-sm text-slate-500">Removes the account only. The member, their tasks and history stay. To keep the account but stop sign-in, untick "Can sign in" instead.</p>
              <app-delete-button [path]="'users/' + d.user.id" label="Delete user" [confirmText]="'Delete the account of ' + d.user.displayName + '?'" (done)="gone()" />
            </app-card>
          }
        </div>
      </div>
    }
  `,
})
export class UserPage {
  private api = inject(Api);
  private router = inject(Router);
  private session = inject(Session);
  private route = inject(ActivatedRoute);
  private id = this.route.snapshot.paramMap.get('id')!;
  readonly created = this.route.snapshot.queryParamMap.get('created') === '1';
  readonly data = signal<UserDetail | null>(null);
  readonly account = new FormRunner();
  readonly resetForm = new FormRunner();
  readonly unlockForm = new FormRunner();
  readonly btn = buttonClass();
  readonly secondary = buttonClass('secondary');
  readonly fmt = formatDate;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    this.data.set(await this.api.get<UserDetail>(`users/${this.id}`));
  }

  async save(form: HTMLFormElement, self: boolean): Promise<void> {
    const f = new FormData(form);
    const body = { ...Object.fromEntries(f.entries()), active: self || f.get('active') === 'on' };
    const r = await this.account.run(() => this.api.put(`users/${this.id}`, body));
    if (r) {
      await this.load();
      if (self) await this.session.load(true);
    }
  }

  async reset(form: HTMLFormElement): Promise<void> {
    const r = await this.resetForm.run(() => this.api.post(`users/${this.id}/password`, { password: new FormData(form).get('password') }));
    if (r) await this.load();
  }

  async unlock(): Promise<void> {
    const r = await this.unlockForm.run(() => this.api.post(`users/${this.id}/unlock`));
    if (r) await this.load();
  }

  gone(): void {
    void this.router.navigateByUrl('/users');
  }
}

// ===================== roles =====================

type RoleRow = { id: string; name: string; description: string; builtIn: boolean; users: number; permissions: number };
type RoleData = { id: string; name: string; description: string; builtIn: boolean; permissions: string[] };
type RoleUser = { id: string; displayName: string; username: string };
type PermGroup = { key: string; label: string; permissions: { key: string; label: string; hint: string | null }[] };

/** One block per page or feature. Ticking any permission also ticks that group's "View"; unticking "View" clears the group. */
@Component({
  selector: 'app-permission-checklist',
  standalone: true,
  template: `
    <div class="space-y-3">
      @if (!readOnly()) {
        <div class="flex flex-wrap items-center gap-3 text-xs text-slate-600">
          <span>{{ on().size }} of {{ total() }} permissions</span>
          <button type="button" class="font-medium text-orange-700 hover:underline" (click)="setAll(true)">Tick all</button>
          <button type="button" class="font-medium text-orange-700 hover:underline" (click)="viewOnly()">View only</button>
          <button type="button" class="font-medium text-orange-700 hover:underline" (click)="setAll(false)">Clear</button>
        </div>
      }
      <div class="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
        @for (g of groups(); track g.key) {
          <fieldset class="rounded-xl border border-slate-200 bg-slate-50/60 p-3.5" [disabled]="readOnly()">
            <legend class="sr-only">{{ g.label }}</legend>
            <div class="mb-2 flex items-center justify-between gap-2">
              <span class="text-sm font-semibold text-slate-900">{{ g.label }}</span>
              @if (!readOnly() && g.permissions.length > 1) {
                <button type="button" class="text-xs font-medium text-orange-700 hover:underline" (click)="setGroup(g, !allOn(g))">{{ allOn(g) ? 'None' : 'All' }}</button>
              }
            </div>
            <ul class="space-y-1.5">
              @for (p of g.permissions; track p.key) {
                <li>
                  <label class="flex items-start gap-2 text-sm text-slate-700">
                    <input type="checkbox" name="permission" [value]="p.key" [checked]="on().has(p.key)" (change)="toggle(g, p.key, $any($event.target).checked)" class="mt-1" />
                    <span>{{ p.label }} @if (p.hint) { <span class="block text-xs text-slate-500">{{ p.hint }}</span> }</span>
                  </label>
                </li>
              }
            </ul>
          </fieldset>
        }
      </div>
    </div>
  `,
})
export class PermissionChecklistComponent {
  groups = input.required<PermGroup[]>();
  readOnly = input(false);
  initial = input<string[]>([]);
  readonly on = signal(new Set<string>());

  constructor() {
    effect(() => this.on.set(new Set(this.initial())));
  }
  readonly total = computed(() => this.groups().reduce((n, g) => n + g.permissions.length, 0));

  allOn(g: PermGroup): boolean {
    return g.permissions.every((p) => this.on().has(p.key));
  }

  toggle(g: PermGroup, key: string, checked: boolean): void {
    const next = new Set(this.on());
    const view = `${g.key}.view`;
    const hasView = g.permissions.some((p) => p.key === view);
    if (checked) {
      next.add(key);
      if (hasView) next.add(view);
    } else if (key === view) {
      for (const p of g.permissions) next.delete(p.key);
    } else next.delete(key);
    this.on.set(next);
  }

  setGroup(g: PermGroup, checked: boolean): void {
    const next = new Set(this.on());
    for (const p of g.permissions) checked ? next.add(p.key) : next.delete(p.key);
    this.on.set(next);
  }

  setAll(checked: boolean): void {
    this.on.set(checked ? new Set(this.groups().flatMap((g) => g.permissions.map((p) => p.key))) : new Set());
  }

  viewOnly(): void {
    this.on.set(new Set(this.groups().flatMap((g) => g.permissions.filter((p) => p.key.endsWith('.view')).map((p) => p.key))));
  }
}

@Component({
  selector: 'app-roles',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, BadgeComponent],
  template: `
    <app-page-header title="Roles & Permissions" description="A role is a name and a list of permissions. Every user has exactly one role.">
      <a routerLink="/roles/new" [class]="btn">New role</a>
    </app-page-header>
    <app-card [title]="'Roles (' + roles().length + ')'">
      <div class="overflow-x-auto">
        <table [class]="table">
          <thead><tr><th [class]="th">Role</th><th [class]="th">Description</th><th [class]="th">Permissions</th><th [class]="th">Users</th></tr></thead>
          <tbody class="divide-y divide-slate-100">
            @for (r of roles(); track r.id) {
              <tr>
                <td [class]="td">
                  <a [routerLink]="['/roles', r.id]" class="font-medium text-orange-700 hover:underline">{{ r.name }}</a>
                  @if (r.builtIn) { <span class="ml-2"><app-badge tone="orange">Built in</app-badge></span> }
                </td>
                <td [class]="td + ' max-w-md text-slate-500'">{{ r.description }}</td>
                <td [class]="td">{{ r.builtIn ? 'All' : r.permissions + ' of ' + total() }}</td>
                <td [class]="td">{{ r.users }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </app-card>
  `,
})
export class RolesPage {
  private api = inject(Api);
  readonly roles = signal<RoleRow[]>([]);
  readonly total = signal(0);
  readonly btn = buttonClass();
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;

  async ngOnInit(): Promise<void> {
    const r = await this.api.get<{ roles: RoleRow[]; total: number }>('roles');
    this.roles.set(r.roles);
    this.total.set(r.total);
  }
}

@Component({
  selector: 'app-role',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, FieldComponent, FieldDirective, FormStatusComponent, BackLinkComponent, DeleteButtonComponent, PermissionChecklistComponent, EmptyComponent],
  template: `
    <app-page-header [title]="isNew ? 'New role' : role()?.name ?? ''" [description]="role()?.builtIn ? 'Built in: always has every permission.' : 'Tick what people with this role may do.'">
      <app-back-link to="/roles">← Roles</app-back-link>
    </app-page-header>
    @if (saved) { <p role="status" class="mb-4 rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">Role saved.</p> }
    @if (groups().length) {
      <div class="space-y-6">
        <app-card [title]="isNew ? 'Role' : 'Edit role'">
          <form class="space-y-5" (submit)="$event.preventDefault(); save(f)" #f>
            <div class="grid gap-4 md:grid-cols-[18rem_1fr]">
              <app-field label="Name"><input appField name="name" required maxlength="60" [value]="role()?.name ?? ''" [disabled]="!!role()?.builtIn" /></app-field>
              <app-field label="Description" hint='What this role is for, for example "Developers: move cards and write standups"'>
                <input appField name="description" maxlength="300" [value]="role()?.description ?? ''" [disabled]="!!role()?.builtIn" />
              </app-field>
            </div>
            <div>
              <h3 class="mb-2 text-sm font-semibold text-slate-900">Permissions</h3>
              <app-permission-checklist [groups]="groups()" [initial]="role()?.permissions ?? []" [readOnly]="!!role()?.builtIn" />
            </div>
            @if (!role()?.builtIn) { <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : isNew ? 'Create role' : 'Save role' }}</button> }
            <app-form-status [state]="form.state()" />
          </form>
        </app-card>
        @if (!isNew && role(); as r) {
          <app-card [title]="'Users with this role (' + users().length + ')'">
            @if (users().length === 0) { <app-empty>Nobody has this role.</app-empty> } @else {
              <ul class="divide-y divide-slate-100 text-sm">
                @for (u of users(); track u.id) { <li class="py-2"><a [routerLink]="['/users', u.id]" class="font-medium text-orange-700 hover:underline">{{ u.displayName }}</a> <span class="font-mono text-xs text-slate-500">{{ u.username }}</span></li> }
              </ul>
            }
            @if (!r.builtIn) {
              <div class="mt-6 border-t border-slate-200 pt-4">
                <app-delete-button [path]="'roles/' + r.id" label="Delete role" [confirmText]="'Delete the role ' + r.name + '?'" (done)="gone()" />
              </div>
            }
          </app-card>
        }
      </div>
    }
  `,
})
export class RolePage {
  private api = inject(Api);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  private session = inject(Session);
  private id = this.route.snapshot.paramMap.get('id');
  readonly isNew = !this.id;
  readonly saved = this.route.snapshot.queryParamMap.get('saved') === '1';
  readonly groups = signal<PermGroup[]>([]);
  readonly role = signal<RoleData | null>(null);
  readonly users = signal<RoleUser[]>([]);
  readonly form = new FormRunner();
  readonly btn = buttonClass();

  async ngOnInit(): Promise<void> {
    const groups = await this.api.get<PermGroup[]>('roles/permissions');
    if (this.id) {
      const r = await this.api.get<{ role: RoleData; users: RoleUser[] }>(`roles/${this.id}`);
      this.role.set(r.role);
      this.users.set(r.users);
    }
    this.groups.set(groups);
  }

  async save(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const body = { name: f.get('name'), description: f.get('description'), permissions: f.getAll('permission') };
    if (this.isNew) {
      const r = await this.form.run(() => this.api.post<{ redirect: string }>('roles', body), () => undefined);
      if (r) await this.router.navigateByUrl(r.redirect);
    } else {
      const r = await this.form.run(() => this.api.put(`roles/${this.id}`, body));
      if (r) await this.session.load(true);
    }
  }

  gone(): void {
    void this.router.navigateByUrl('/roles');
  }
}

// ===================== audit log =====================

interface AuditData {
  from: string; to: string; page: number; total: number; pages: number;
  rows: { id: string; at: string; userName: string | null; typedUsername: string | null; action: string; actionLabel: string; recordType: string | null; recordName: string | null; ip: string | null }[];
  users: { id: string; displayName: string }[];
  actions: { code: string; label: string }[];
}

const tone = (a: string): Tone =>
  a === 'SIGN_IN_FAILED' || a === 'ACCOUNT_LOCKED' || a === 'TEAMS_FETCH_FAILED' ? 'red' : a.endsWith('DELETED') || a === 'BULK_DELETE' ? 'amber' : a === 'SIGN_IN_SUCCESS' ? 'green' : 'slate';

@Component({
  selector: 'app-audit',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, BadgeComponent],
  template: `
    <app-page-header title="Audit log" description="Sign-ins, user and role changes, settings, backups and imports. Entries cannot be changed or deleted. Times are Cairo time.">
      <button type="button" [class]="dl" (click)="exportExcel()">Export to Excel</button>
    </app-page-header>
    @if (data(); as d) {
      <app-card sectionClass="mb-6">
        <form class="flex flex-wrap items-end gap-3 text-sm" (submit)="$event.preventDefault(); apply(f)" #f>
          <label class="space-y-1"><span class="block text-xs font-medium text-slate-600">From</span><input type="date" name="from" [value]="d.from" class="rounded-md border border-slate-300 px-2 py-1.5" /></label>
          <label class="space-y-1"><span class="block text-xs font-medium text-slate-600">To</span><input type="date" name="to" [value]="d.to" class="rounded-md border border-slate-300 px-2 py-1.5" /></label>
          <label class="space-y-1"><span class="block text-xs font-medium text-slate-600">User</span>
            <select name="user" class="rounded-md border border-slate-300 px-2 py-1.5">
              <option value="">Anyone</option>
              @for (u of d.users; track u.id) { <option [value]="u.id" [selected]="u.id === filters()['user']">{{ u.displayName }}</option> }
            </select>
          </label>
          <label class="space-y-1"><span class="block text-xs font-medium text-slate-600">Action</span>
            <select name="action" class="rounded-md border border-slate-300 px-2 py-1.5">
              <option value="">Any action</option>
              @for (a of d.actions; track a.code) { <option [value]="a.code" [selected]="a.code === filters()['action']">{{ a.label }}</option> }
            </select>
          </label>
          <button class="rounded-lg bg-orange-500 px-3.5 py-1.5 font-semibold text-neutral-950">Apply</button>
          <a routerLink="/audit" (click)="clear()" class="px-2 py-1.5 text-slate-600 hover:text-slate-900">Clear</a>
        </form>
      </app-card>
      <app-card [title]="'Entries (' + d.total + ')'">
        @if (d.rows.length === 0) {
          <app-empty>Nothing was recorded for these filters.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">When</th><th [class]="th">User</th><th [class]="th">Action</th><th [class]="th">Record</th><th [class]="th">IP address</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (r of d.rows; track r.id) {
                  <tr>
                    <td [class]="td + ' whitespace-nowrap'"><a [routerLink]="['/audit', r.id]" class="text-orange-700 hover:underline">{{ r.at }}</a></td>
                    <td [class]="td">
                      @if (r.userName) { {{ r.userName }} } @else if (r.typedUsername != null) { <span class="text-slate-500">Typed: <span class="font-mono text-xs">{{ r.typedUsername || '(empty)' }}</span></span> } @else { <span class="text-slate-400">—</span> }
                    </td>
                    <td [class]="td"><app-badge [tone]="tone(r.action)">{{ r.actionLabel }}</app-badge></td>
                    <td [class]="td">@if (r.recordType) { {{ r.recordType }}{{ r.recordName ? ': ' + r.recordName : '' }} } @else { <span class="text-slate-400">—</span> }</td>
                    <td [class]="td + ' font-mono text-xs'">{{ r.ip ?? '—' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        @if (d.pages > 1) {
          <div class="mt-4 flex items-center justify-between text-sm">
            @if (d.page > 1) { <button type="button" (click)="goPage(d.page - 1)" class="text-orange-700 hover:underline">← Newer</button> } @else { <span></span> }
            <span class="text-slate-500">Page {{ d.page }} of {{ d.pages }}</span>
            @if (d.page < d.pages) { <button type="button" (click)="goPage(d.page + 1)" class="text-orange-700 hover:underline">Older →</button> } @else { <span></span> }
          </div>
        }
      </app-card>
    }
  `,
})
export class AuditPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly data = signal<AuditData | null>(null);
  readonly filters = signal<Record<string, string>>(Object.fromEntries(['from', 'to', 'user', 'action', 'page'].map((k) => [k, this.route.snapshot.queryParamMap.get(k) ?? ''])));
  readonly dl = downloadClass;
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly tone = tone;

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  async load(): Promise<void> {
    this.data.set(await this.api.get<AuditData>('audit', this.filters()));
  }

  async apply(form: HTMLFormElement): Promise<void> {
    const f = Object.fromEntries([...new FormData(form).entries()].map(([k, v]) => [k, String(v)]));
    this.filters.set({ ...f, page: '' });
    await this.router.navigate([], { queryParams: Object.fromEntries(Object.entries(f).map(([k, v]) => [k, v || null])) });
    await this.load();
  }

  async clear(): Promise<void> {
    this.filters.set({});
    await this.load();
  }

  async goPage(page: number): Promise<void> {
    const d = this.data()!;
    this.filters.set({ ...this.filters(), from: d.from, to: d.to, page: String(page) });
    await this.router.navigate([], { queryParams: { from: d.from, to: d.to, user: this.filters()['user'] || null, action: this.filters()['action'] || null, page } });
    await this.load();
  }

  exportExcel(): void {
    const d = this.data();
    download('export/audit', { from: d?.from, to: d?.to, user: this.filters()['user'], action: this.filters()['action'] });
  }
}

@Component({
  selector: 'app-audit-entry',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, BackLinkComponent],
  template: `
    @if (e(); as e) {
      <app-page-header [title]="e.actionLabel" [description]="e.at + ' (Cairo time)'"><app-back-link to="/audit">← Audit log</app-back-link></app-page-header>
      <div class="grid gap-6 lg:grid-cols-[22rem_1fr]">
        <app-card title="Entry">
          <dl class="grid grid-cols-[7rem_1fr] gap-y-2 text-sm">
            <dt class="text-slate-500">Action code</dt><dd class="font-mono text-xs leading-6">{{ e.action }}</dd>
            <dt class="text-slate-500">User</dt><dd>{{ e.userName ?? '—' }}</dd>
            @if (e.typedUsername != null) { <dt class="text-slate-500">Typed name</dt><dd class="font-mono text-xs leading-6">{{ e.typedUsername || '(empty)' }}</dd> }
            <dt class="text-slate-500">Record</dt><dd>{{ e.recordType ? e.recordType + (e.recordName ? ': ' + e.recordName : '') : '—' }}</dd>
            @if (e.recordId) { <dt class="text-slate-500">Record ID</dt><dd class="break-all font-mono text-xs leading-6">{{ e.recordId }}</dd> }
            <dt class="text-slate-500">IP address</dt><dd class="font-mono text-xs leading-6">{{ e.ip ?? '—' }}</dd>
          </dl>
        </app-card>
        <div class="space-y-6">
          @if (keys().length > 0) {
            <app-card title="Changes">
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr><th [class]="th">Field</th><th [class]="th">Before</th><th [class]="th">After</th></tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (k of keys(); track k) {
                      <tr><td [class]="td + ' font-medium'">{{ k }}</td><td [class]="td + ' break-all text-slate-600'">{{ show(before()?.[k]) }}</td><td [class]="td + ' break-all'">{{ show(after()?.[k]) }}</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </app-card>
          }
          @if (rest()) {
            <app-card title="Details"><pre class="overflow-x-auto whitespace-pre-wrap break-all rounded-lg bg-slate-50 p-3 text-xs text-slate-700">{{ rest() }}</pre></app-card>
          }
          @if (e.raw) { <app-card title="Details"><pre class="whitespace-pre-wrap break-all text-xs">{{ e.raw }}</pre></app-card> }
        </div>
      </div>
    }
  `,
})
export class AuditEntryPage {
  private api = inject(Api);
  private id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  readonly e = signal<{ id: string; at: string; action: string; actionLabel: string; userName: string | null; typedUsername: string | null; recordType: string | null; recordId: string | null; recordName: string | null; ip: string | null; details: Record<string, unknown> | null; raw: string | null } | null>(null);
  readonly before = computed(() => this.obj(this.e()?.details?.['before']));
  readonly after = computed(() => this.obj(this.e()?.details?.['after']));
  readonly keys = computed(() => [...new Set([...Object.keys(this.before() ?? {}), ...Object.keys(this.after() ?? {})])]);
  readonly rest = computed(() => {
    const d = this.e()?.details;
    if (!d || typeof d !== 'object') return null;
    const r = Object.fromEntries(Object.entries(d).filter(([k]) => k !== 'before' && k !== 'after'));
    return Object.keys(r).length ? JSON.stringify(r, null, 2) : null;
  });
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;

  private obj(v: unknown): Record<string, unknown> | null {
    return v && typeof v === 'object' ? (v as Record<string, unknown>) : null;
  }

  show(v: unknown): string {
    return v === undefined ? '—' : v === null || v === '' ? '(empty)' : typeof v === 'object' ? JSON.stringify(v) : String(v);
  }

  async ngOnInit(): Promise<void> {
    this.e.set(await this.api.get(`audit/${this.id}`));
  }
}

