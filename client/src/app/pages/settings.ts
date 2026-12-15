import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { WEEKDAYS, formatDate, weekday } from '../shared/format';
import {
  CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, PageHeaderComponent, buttonClass, selectCls, tableClass, tdClass, thClass,
} from '../shared/ui';

interface SettingsData {
  workingDays: number[];
  defaultDailyHours: number;
  defaultSprintLengthDays: number;
  minPasswordLength: number;
  maxFailedSignIns: number;
  lockMinutes: number;
  idleMinutes: number;
  securityLimits: Record<string, { min: number; max: number; label: string }>;
  holidays: { id: string; date: string; name: string }[];
  products: { id: string; name: string; sortOrder: number; active: boolean; entries: number }[];
}

const SECURITY_KEYS = ['minPasswordLength', 'maxFailedSignIns', 'lockMinutes', 'idleMinutes'] as const;

@Component({
  selector: 'app-settings',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, FieldComponent, FieldDirective, FormStatusComponent, EmptyComponent],
  template: `
    <app-page-header title="Settings" description="Working calendar and defaults used for capacity and sprint planning." />
    @if (data(); as s) {
      <div class="grid gap-6 lg:grid-cols-2">
        <app-card title="Working calendar">
          <form class="space-y-4" (submit)="$event.preventDefault(); saveCalendar(cal)" #cal>
            <fieldset [disabled]="!edit()" class="contents">
              <div>
                <span class="text-sm font-medium text-slate-700">Working days</span>
                <div class="mt-2 flex flex-wrap gap-2">
                  @for (day of weekdays; track $index) {
                    <label class="flex items-center gap-1.5 rounded-md border border-slate-300 px-2.5 py-1.5 text-sm">
                      <input type="checkbox" name="workingDays" [value]="$index" [checked]="s.workingDays.includes($index)" />
                      {{ day.slice(0, 3) }}
                    </label>
                  }
                </div>
              </div>
              <div class="grid gap-4 sm:grid-cols-2">
                <app-field label="Default working hours per day" hint="Used to suggest a member's weekly hours.">
                  <input appField type="number" name="defaultDailyHours" step="0.5" min="0.5" max="24" [value]="s.defaultDailyHours" required />
                </app-field>
                <app-field label="Default sprint length (days)" hint="Squads and LOBs can override this.">
                  <input appField type="number" name="defaultSprintLengthDays" min="1" max="365" [value]="s.defaultSprintLengthDays" required />
                </app-field>
              </div>
            </fieldset>
            @if (edit()) { <button type="submit" [class]="btn" [disabled]="calForm.pending()">{{ calForm.pending() ? 'Saving…' : 'Save settings' }}</button> }
            <app-form-status [state]="calForm.state()" />
          </form>
        </app-card>

        <app-card title="Sign-in security" class="lg:col-span-2">
          <form class="space-y-4" (submit)="$event.preventDefault(); saveSecurity(sec)" #sec>
            <fieldset [disabled]="!edit()" class="contents">
              <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
                @for (key of securityKeys; track key) {
                  <app-field [label]="s.securityLimits[key].label" [hint]="s.securityLimits[key].min + ' to ' + s.securityLimits[key].max">
                    <input appField type="number" [name]="key" [min]="s.securityLimits[key].min" [max]="s.securityLimits[key].max" step="1" [value]="s[key]" required />
                  </app-field>
                }
              </div>
            </fieldset>
            <p class="text-xs text-slate-500">
              Passwords need letters and numbers and must differ from the current one; existing passwords change at the next change.
              Every change here is recorded in the audit log.
            </p>
            @if (edit()) { <button type="submit" [class]="btn" [disabled]="secForm.pending()">{{ secForm.pending() ? 'Saving…' : 'Save sign-in security' }}</button> }
            <app-form-status [state]="secForm.state()" />
          </form>
        </app-card>

        <app-card title="Products (for utilization)" class="lg:col-span-2">
          <p class="mb-3 text-sm text-slate-600">
            The products members can be recorded on in <strong>Utilization</strong>, in the order of the monthly Excel sheet. Switch a product off
            instead of removing it: its history stays in the reports.
          </p>
          @if (s.products.length === 0) {
            <app-empty>No products yet.</app-empty>
          } @else {
            <ul class="divide-y divide-slate-100">
              @for (p of s.products; track p.id) {
                <li class="py-2">
                  <form class="flex flex-wrap items-center gap-2" (submit)="$event.preventDefault(); saveProduct(p.id, pf)" #pf>
                    <fieldset [disabled]="!edit()" class="contents">
                      <input appField extraClass="w-20" name="sortOrder" type="number" min="0" max="999" step="1" [value]="p.sortOrder" [attr.aria-label]="'Order of ' + p.name" />
                      <input appField extraClass="min-w-0 flex-1 sm:max-w-xs" name="name" required maxlength="100" [value]="p.name" aria-label="Product name" />
                      <label class="flex items-center gap-1.5 text-sm text-slate-700"><input type="checkbox" name="active" [checked]="p.active" /> Active</label>
                    </fieldset>
                    <span class="text-xs text-slate-400">{{ p.entries }} day selection(s)</span>
                    @if (edit()) { <button type="submit" [class]="btn">Save</button> }
                    @if (productForms[p.id]?.state(); as st) {
                      @if (st.error) { <span role="alert" class="text-xs text-red-600">{{ st.error }}</span> }
                      @if (st.message) { <span role="status" class="text-xs text-green-700">{{ st.message }}</span> }
                    }
                  </form>
                </li>
              }
            </ul>
          }
          @if (edit()) {
            <form class="mt-4 flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); addProduct(np)" #np>
              <app-field label="New product" class="min-w-0 flex-1 sm:max-w-xs">
                <input appField name="name" required maxlength="100" placeholder="e.g. FATORTY OMAN" />
              </app-field>
              <button type="submit" [class]="btn">Add product</button>
            </form>
            <app-form-status [state]="productForm.state()" />
          }
        </app-card>

        <app-card title="Public holidays">
          @if (edit()) {
            <form class="mb-4 grid gap-3 sm:grid-cols-[10rem_1fr_auto] sm:items-end" (submit)="$event.preventDefault(); addHoliday(hf)" #hf>
              <app-field label="Date"><input appField type="date" name="date" required /></app-field>
              <app-field label="Name"><input appField name="name" placeholder="e.g. National Day" required /></app-field>
              <button type="submit" [class]="btn">Add</button>
            </form>
            <app-form-status [state]="holidayForm.state()" />
          }
          @if (years().length > 1) {
            <div class="mb-3 flex items-center gap-2 text-sm">
              <span class="text-slate-500">Year:</span>
              <select [class]="selectCls" [value]="year() ?? ''" (change)="setYear($any($event.target).value)">
                <option value="">All</option>
                @for (y of years(); track y) { <option [value]="y">{{ y }}</option> }
              </select>
            </div>
          }
          @if (shown().length === 0) {
            <app-empty>No holidays added.</app-empty>
          } @else {
            <div class="overflow-x-auto">
              <table [class]="table">
                <thead><tr><th [class]="th">Date</th><th [class]="th">Day</th><th [class]="th">Name</th><th [class]="th"></th></tr></thead>
                <tbody class="divide-y divide-slate-100">
                  @for (h of shown(); track h.id) {
                    <tr>
                      <td [class]="td"><time [attr.datetime]="h.date">{{ fmt(h.date) }}</time></td>
                      <td [class]="td">{{ weekdayOf(h.date) }}</td>
                      <td [class]="td">{{ h.name }}</td>
                      <td [class]="td + ' text-right'">
                        @if (edit()) { <button type="button" [class]="del" (click)="deleteHoliday(h)">Delete</button> }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </app-card>
      </div>
    }
  `,
})
export class SettingsPage {
  private api = inject(Api);
  private session = inject(Session);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly data = signal<SettingsData | null>(null);
  readonly edit = computed(() => this.session.can('settings.manage'));
  readonly year = signal<string | null>(this.route.snapshot.queryParamMap.get('year'));
  readonly weekdays = WEEKDAYS;
  readonly securityKeys = SECURITY_KEYS;
  readonly calForm = new FormRunner();
  readonly secForm = new FormRunner();
  readonly holidayForm = new FormRunner();
  readonly productForm = new FormRunner();
  readonly productForms: Record<string, FormRunner> = {};
  readonly btn = buttonClass();
  readonly del = buttonClass('danger', 'px-2 py-1 text-xs');
  readonly selectCls = selectCls;
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly fmt = formatDate;
  readonly weekdayOf = weekday;

  readonly years = computed(() => [...new Set((this.data()?.holidays ?? []).map((h) => h.date.slice(0, 4)))].sort());
  readonly shown = computed(() => (this.data()?.holidays ?? []).filter((h) => !this.year() || h.date.startsWith(this.year()!)));

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  private async load(): Promise<void> {
    const d = await this.api.get<SettingsData>('settings');
    for (const p of d.products) this.productForms[p.id] ??= new FormRunner();
    this.data.set(d);
  }

  setYear(y: string): void {
    this.year.set(y || null);
    void this.router.navigate([], { queryParams: { year: y || null }, replaceUrl: true });
  }

  async saveCalendar(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.calForm.run(() =>
      this.api.put('settings/calendar', {
        workingDays: f.getAll('workingDays').map(Number),
        defaultDailyHours: f.get('defaultDailyHours'),
        defaultSprintLengthDays: f.get('defaultSprintLengthDays'),
      }),
    );
    if (r) await this.load();
  }

  async saveSecurity(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.secForm.run(() => this.api.put('settings/security', Object.fromEntries(SECURITY_KEYS.map((k) => [k, f.get(k)]))));
    if (r) {
      await this.load();
      await this.session.load(true);
    }
  }

  async addHoliday(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.holidayForm.run(() => this.api.post('settings/holidays', { date: f.get('date'), name: f.get('name') }), () => undefined);
    if (r) {
      form.reset();
      await this.load();
    }
  }

  async deleteHoliday(h: { id: string; name: string }): Promise<void> {
    if (!confirm(`Delete holiday "${h.name}"?`)) return;
    const r = await this.holidayForm.run(() => this.api.delete(`settings/holidays/${h.id}`), () => undefined);
    if (r) await this.load();
  }

  async addProduct(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const r = await this.productForm.run(() => this.api.post('settings/products', { name: f.get('name') }));
    if (r) {
      form.reset();
      await this.load();
    }
  }

  async saveProduct(id: string, form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const runner = (this.productForms[id] ??= new FormRunner());
    const r = await runner.run(() => this.api.put(`settings/products/${id}`, { name: f.get('name'), sortOrder: f.get('sortOrder'), active: f.get('active') === 'on' }));
    if (r) await this.load();
  }
}
