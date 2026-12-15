import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, ApiError } from '../core/api';
import { Session } from '../core/session';
import { fmtH } from '../shared/sprint-ui';
import { BadgeComponent, CardComponent, PageHeaderComponent, Tone, buttonClass, selectCls, tableClass, tdClass, thClass } from '../shared/ui';

type MemberStatus = 'matched' | 'added-to-squad' | 'new' | 'ambiguous';
interface Preview {
  sprint: { name: string; lobName: string; lobKey: string; squadName: string; from: string; to: string; days: number | null; calendarDays: number; exists: boolean; releaseName: string | null };
  members: { header: string; name: string; role: string; status: MemberStatus; capacity: number; initialHours: number; meetingsHours: number; vacationHours: number; otherHours: number; assigned: number; remaining: number }[];
  stories: { number: string; title: string; isNew: boolean; hours: number; note: string; tasks: { type: string; member: string; hours: number; action: 'new' | 'update' | 'same' }[] }[];
  skipped: string[];
  totals: { stories: number; newStories: number; tasks: number; newTasks: number; updatedTasks: number; hours: number; newMembers: number; addedToSquad: number };
  warnings: string[];
  errors: string[];
}
interface Result { mode: 'check' | 'import'; ok?: boolean; message?: string; error?: string; details?: string[]; preview?: Preview; link?: { href: string; label: string } }

const STATUS: Record<MemberStatus, { label: string; tone: Tone }> = {
  matched: { label: 'In the system', tone: 'green' },
  'added-to-squad': { label: 'Added to the squad', tone: 'amber' },
  new: { label: 'New member', tone: 'orange' },
  ambiguous: { label: 'Unclear', tone: 'red' },
};

@Component({
  selector: 'app-sprint-import',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, BadgeComponent],
  template: `
    <app-page-header title="Import sprint planning" description="Bring the sprint, each member's capacity, the user stories and their tasks from your planning sheet.">
      <a routerLink="/sprints" [class]="secondaryBtn">← Sprints</a>
    </app-page-header>

    @if (!session.can('sprints.import')) {
      <app-card><p class="py-4 text-center text-sm text-slate-600">Your role does not allow importing sprint planning sheets.</p></app-card>
    } @else {
      <div class="space-y-6">
        <app-card title="1. Choose your sprint planning sheet">
          <div class="space-y-4">
            <div>
              <input type="file" accept=".xlsx,.csv" aria-label="Sprint planning file" (change)="pick($any($event.target).files)"
                class="block w-full text-sm text-slate-700 file:mr-3 file:rounded-md file:border file:border-slate-300 file:bg-white file:px-3 file:py-2 file:text-sm file:font-medium hover:file:bg-slate-50" />
              <p class="mt-1 text-xs text-slate-500">The sheet you use in sprint planning, as Excel (.xlsx) or CSV. If the workbook has several tabs, the one with the “Team Member” table is used.</p>
            </div>
            <label class="block max-w-md space-y-1">
              <span class="text-sm font-medium text-slate-700">Line of Business</span>
              <select [class]="sel + ' w-full'" aria-label="Line of Business" (change)="lobId.set($any($event.target).value)">
                <option value="">Detect from the sheet title</option>
                @for (l of lobs(); track l.id) { <option [value]="l.id">{{ l.key }} · {{ l.name }} ({{ l.squadName }})</option> }
              </select>
              <span class="block text-xs text-slate-500">“Sonata - Release 6 - Sprint 62” means line of business Sonata{{ releasesEnabled() ? ', release “Release 6”' : '' }}, sprint “Sprint 62”.</span>
            </label>
            <div class="flex flex-wrap gap-2">
              <button type="button" [class]="secondaryBtn" [disabled]="pending() || !file()" (click)="run('check')">{{ pending() ? 'Working…' : '2. Check the sheet' }}</button>
              <button type="button" [class]="primaryBtn" [disabled]="pending() || !file()" (click)="run('import')">3. Import into the system</button>
            </div>
          </div>
        </app-card>

        @if (result(); as r) {
          @if (r.error) {
            <div role="alert" class="rounded-md bg-red-50 px-4 py-3 text-sm text-red-700">
              <p class="font-medium">{{ r.error }}</p>
              @if (r.details?.length) { <ul class="mt-2 list-disc space-y-0.5 pl-5">@for (d of r.details!; track $index) { <li>{{ d }}</li> }</ul> }
            </div>
          }
          @if (r.ok && r.message) {
            <div role="status" class="flex flex-wrap items-center justify-between gap-3 rounded-md bg-green-50 px-4 py-3 text-sm text-green-800">
              <span>{{ r.message }}</span>
              @if (r.link) { <a [routerLink]="r.link.href" class="rounded-md bg-green-700 px-3 py-1.5 font-medium text-white hover:bg-green-800">{{ r.link.label }} →</a> }
            </div>
          }
          @if (r.preview; as p) {
            <app-card [title]="p.sprint.lobKey + ' · ' + p.sprint.name + (imported() ? ' (imported)' : ' (preview)')">
              <dl class="grid gap-x-8 gap-y-2 text-sm sm:grid-cols-2 lg:grid-cols-3">
                <div><dt class="text-slate-500">Line of Business</dt><dd>{{ p.sprint.lobName }} · {{ p.sprint.squadName }}</dd></div>
                <div><dt class="text-slate-500">Dates</dt><dd>{{ p.sprint.from }} → {{ p.sprint.to }}</dd></div>
                <div><dt class="text-slate-500">Working days</dt><dd>{{ p.sprint.days ?? '—' }} in the sheet · {{ p.sprint.calendarDays }} in Settings</dd></div>
                <div><dt class="text-slate-500">Sprint</dt><dd>{{ p.sprint.exists ? 'Existing sprint ' + verb() + ' updated' : 'New sprint ' + verb() + ' created' }}</dd></div>
                @if (releasesEnabled()) { <div><dt class="text-slate-500">Release</dt><dd>{{ p.sprint.releaseName ?? 'Not attached' }}</dd></div> }
                <div><dt class="text-slate-500">Work</dt>
                  <dd>{{ p.totals.stories }} stories ({{ p.totals.newStories }} new) · {{ p.totals.tasks }} tasks ({{ p.totals.newTasks }} new, {{ p.totals.updatedTasks }} updated) · {{ h(p.totals.hours) }}</dd></div>
              </dl>
              @if (p.totals.newMembers > 0 || p.totals.addedToSquad > 0) {
                <p class="mt-3 rounded-md bg-amber-50 px-3 py-2 text-sm text-amber-900">
                  {{ p.totals.newMembers > 0 ? p.totals.newMembers + ' member(s) ' + verb() + ' created. ' : '' }}{{ p.totals.addedToSquad > 0 ? p.totals.addedToSquad + ' existing member(s) ' + verb() + ' added to ' + p.sprint.squadName + '. ' : '' }}Their weekly hours come from the sheet; you can change them on the Members page.
                </p>
              }
            </app-card>

            @if (warnings().length > 0) {
              <div class="rounded-md bg-amber-50 px-4 py-3 text-sm text-amber-900">
                <p class="font-medium">Please read ({{ warnings().length }})</p>
                <ul class="mt-1 list-disc space-y-0.5 pl-5">@for (w of warnings(); track $index) { <li>{{ w }}</li> }</ul>
              </div>
            }

            <app-card [title]="'Team capacity (' + p.members.length + ' members)'">
              <div class="overflow-x-auto">
                <table [class]="table">
                  <thead><tr>
                    <th [class]="th">Member</th><th [class]="th">In the system</th><th [class]="th + ' text-right'">Initial</th><th [class]="th + ' text-right'">Meetings</th>
                    <th [class]="th + ' text-right'">Vacation</th><th [class]="th + ' text-right'">Other</th><th [class]="th + ' text-right'">Capacity</th>
                    <th [class]="th + ' text-right'">Assigned</th><th [class]="th + ' text-right'">Remaining</th>
                  </tr></thead>
                  <tbody class="divide-y divide-slate-100">
                    @for (m of p.members; track m.header) {
                      <tr>
                        <td [class]="td">{{ m.name }}@if (m.role) { <span class="ml-1 text-xs text-slate-500">{{ m.role }}</span> }</td>
                        <td [class]="td"><app-badge [tone]="status[m.status].tone">{{ status[m.status].label }}</app-badge></td>
                        <td [class]="td + ' text-right'">{{ h(m.initialHours) }}</td>
                        <td [class]="td + ' text-right'">{{ h(m.meetingsHours) }}</td>
                        <td [class]="td + ' text-right'">{{ h(m.vacationHours) }}</td>
                        <td [class]="td + ' text-right'">{{ h(m.otherHours) }}</td>
                        <td [class]="td + ' text-right font-medium'">{{ h(m.capacity) }}</td>
                        <td [class]="td + ' text-right'">{{ h(m.assigned) }}</td>
                        <td [class]="td + ' text-right font-medium ' + (m.remaining < 0 ? 'text-red-700' : m.assigned > 0 && m.remaining < 8 ? 'text-amber-700' : 'text-slate-700')">{{ h(m.remaining) }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <p class="mt-2 text-xs text-slate-500">Capacity = initial hours − meetings − vacation − other fixed work (the sheet's Final Buffer). Remaining = capacity − assigned hours (the sheet's Remaining Buffer).</p>
            </app-card>

            <app-card [title]="'Stories and tasks (' + p.stories.length + ')'">
              @if (p.stories.length === 0) {
                <p class="py-4 text-center text-sm text-slate-500">No story has hours in this sheet.</p>
              } @else {
                <ul class="divide-y divide-slate-100">
                  @for (s of p.stories; track s.number + s.title) {
                    <li class="py-2">
                      <details>
                        <summary class="flex cursor-pointer flex-wrap items-center gap-3 text-sm">
                          <span class="font-mono text-xs text-slate-500">#{{ s.number }}</span>
                          <span class="min-w-0 flex-1 font-medium text-slate-900">{{ s.title }}</span>
                          <app-badge [tone]="s.isNew ? 'orange' : 'slate'">{{ s.note }}</app-badge>
                          <span class="text-slate-600">{{ s.tasks.length }} task(s) · {{ h(s.hours) }}</span>
                        </summary>
                        <ul class="mt-2 space-y-1 pl-6 text-sm text-slate-700">
                          @for (t of s.tasks; track $index) {
                            <li class="flex flex-wrap items-center gap-3">
                              <span class="w-48 max-w-full truncate">{{ t.type }}</span>
                              <span class="w-32 truncate text-slate-500">{{ t.member }}</span>
                              <span class="w-12 text-right">{{ h(t.hours) }}</span>
                              <app-badge [tone]="t.action === 'new' ? 'orange' : t.action === 'update' ? 'amber' : 'slate'">{{ t.action === 'new' ? 'new task' : t.action === 'update' ? 'hours changed' : 'no change' }}</app-badge>
                            </li>
                          }
                        </ul>
                      </details>
                    </li>
                  }
                </ul>
              }
              @if (p.skipped.length > 0) { <p class="mt-3 text-xs text-slate-500">Left out because they have no hours: {{ p.skipped.join(', ') }}.</p> }
            </app-card>
          }
        }
      </div>
    }

    <app-card title="How the sheet is read" sectionClass="mt-6">
      <ul class="list-disc space-y-1.5 pl-5 text-sm text-slate-600">
        <li><strong>Title row</strong>: “Line of business - Release - Sprint”, then <em>From</em> and <em>To</em> dates and the number of days.</li>
        <li><strong>Team Member row</strong>: one column per member (“Dev (1)” on the first line is the role, the second line is the name). Members that are not in the system are created and added to the squad of the line of business.</li>
        <li><strong>Capacity rows</strong>: availability %, initial buffer hours, meetings, vacations (days), excuses (hours), done-definition and special tasks. They give each member's capacity for the sprint (the sheet's Final Buffer).</li>
        <li><strong>Stories</strong>: a numbered row with the story title, then one row per task type (UI Task, Back End Task, Test Execution…). A number of hours in a member's column creates one task for that member. Stories with no hours are left out.</li>
        <li><strong>Columns to the right of the members</strong> (for example <em>Branch</em>) are added to the new story's description.</li>
        <li><strong>Uploading again</strong> updates the same sprint: stories and tasks are matched by name, changed hours are updated, nothing is deleted, and Done work is never touched.</li>
        <li>Afterwards the <strong>Timeline</strong> plans every task's dates automatically from its hours and the member's availability, and the board, standup and reports follow the sprint daily.</li>
      </ul>
    </app-card>
  `,
})
export class SprintImportPage {
  private api = inject(Api);
  readonly session = inject(Session);
  readonly lobs = signal<{ id: string; name: string; key: string; squadName: string }[]>([]);
  readonly releasesEnabled = signal(false);
  readonly file = signal<File | null>(null);
  readonly lobId = signal('');
  readonly pending = signal(false);
  readonly result = signal<Result | null>(null);
  readonly imported = computed(() => !!this.result()?.ok && this.result()?.mode === 'import');
  readonly verb = computed(() => (this.imported() ? 'was' : 'will be'));
  // While releases are switched off, the "release not found" note would only confuse.
  readonly warnings = computed(() => {
    const w = this.result()?.preview?.warnings ?? [];
    return this.releasesEnabled() ? w : w.filter((x) => !x.startsWith('Release '));
  });
  readonly status = STATUS;
  readonly sel = selectCls;
  readonly primaryBtn = buttonClass();
  readonly secondaryBtn = buttonClass('secondary');
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  h = fmtH;

  constructor() {
    if (this.session.can('sprints.import'))
      void this.api.get<{ lobs: { id: string; name: string; key: string; squadName: string }[]; releasesEnabled: boolean }>('import/sprints').then((d) => {
        this.lobs.set(d.lobs);
        this.releasesEnabled.set(d.releasesEnabled);
      });
  }

  pick(files: FileList | null): void {
    this.file.set(files?.[0] ?? null);
    this.result.set(null);
  }

  async run(mode: 'check' | 'import'): Promise<void> {
    const file = this.file();
    if (!file) {
      this.result.set({ mode, error: 'Please choose your sprint planning file first.' });
      return;
    }
    const fd = new FormData();
    fd.set('file', file);
    fd.set('mode', mode);
    if (this.lobId()) fd.set('lobId', this.lobId());
    this.result.set(null);
    this.pending.set(true);
    try {
      this.result.set({ ...(await this.api.upload<Omit<Result, 'mode'>>('import/sprints', fd)), mode });
    } catch (e) {
      if (e instanceof ApiError) {
        const body = (e.body ?? {}) as { preview?: Preview };
        this.result.set({ mode, error: e.message, details: e.details, preview: body.preview });
      } else this.result.set({ mode, error: 'Something went wrong while reading the file. Please try again.' });
    } finally {
      this.pending.set(false);
    }
  }
}
