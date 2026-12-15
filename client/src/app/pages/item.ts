import { Component, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ActionResult, Api, ApiError } from '../core/api';
import { Session } from '../core/session';
import { CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, StatComponent, buttonClass } from '../shared/ui';
import { DeleteButtonComponent } from '../shared/widgets';
import {
  ItemStatus, ItemType, NewItemFormComponent, PRIORITIES, PRIORITY_LABEL, ParentOption, Priority, PriorityLabelComponent, ProgressBarComponent, STATUS_LABEL,
  StatusSelectComponent, TYPE_LABEL, TypeBadgeComponent, formatHours,
} from '../shared/work-items';

interface ItemData {
  item: {
    id: string; type: ItemType; key: string; title: string; description: string; acceptanceCriteria: string; status: ItemStatus; priority: Priority;
    parentId: string | null; assigneeId: string | null; estimateHours: number | null; blocked: boolean; blockedReason: string; sprintId: string | null;
    updatedAt: string; created: string; done: string | null;
  };
  lob: { id: string; name: string; key: string; squadId: string; squadName: string };
  crumbs: { id: string; label: string }[];
  rollup: { totalHours: number; doneHours: number; unestimatedTasks: number; progress: number | null };
  statuses: ItemStatus[];
  childTypes: ItemType[];
  parentRequired: boolean;
  canHaveParent: boolean;
  parentChoices: { id: string; key: string; title: string }[];
  squadMembers: { id: string; name: string }[];
  assigneeOutsideSquad: { id: string; name: string } | null;
  sprintChoices: { id: string; name: string }[];
  sprintName: string | null;
  children: {
    id: string; type: ItemType; key: string; title: string; blocked: boolean; priority: Priority; status: ItemStatus; estimateHours: number | null;
    assigneeName: string | null; progress: number | null; statuses: ItemStatus[];
  }[];
  history: { id: string; at: string; by: string | null; field: string; oldValue: string; newValue: string }[];
  canManageSprints: boolean;
}

@Component({
  selector: 'app-item',
  standalone: true,
  imports: [
    RouterLink, CardComponent, EmptyComponent, FieldComponent, FieldDirective, FormStatusComponent, StatComponent, DeleteButtonComponent, NewItemFormComponent,
    PriorityLabelComponent, ProgressBarComponent, StatusSelectComponent, TypeBadgeComponent,
  ],
  template: `
    @if (data(); as d) {
      <nav class="mb-2 flex flex-wrap items-center gap-1 text-xs text-slate-500">
        <a routerLink="/backlog" [queryParams]="{ lob: d.lob.id }" class="hover:underline">{{ d.lob.key }} · {{ d.lob.name }}</a>
        @for (c of d.crumbs; track c.id) { <span> / <a [routerLink]="['/items', c.id]" class="hover:underline">{{ c.label }}</a></span> }
      </nav>
      <div class="mb-6 flex flex-wrap items-start justify-between gap-3">
        <div>
          <div class="flex items-center gap-2">
            <app-type-badge [type]="d.item.type" />
            <span class="font-mono text-sm text-slate-500">{{ d.item.key }}</span>
            @if (d.item.blocked) { <span class="rounded bg-red-100 px-2 py-0.5 text-xs font-semibold text-red-700">Blocked</span> }
          </div>
          <h1 class="mt-1 text-2xl font-semibold text-slate-900">{{ d.item.title }}</h1>
        </div>
        <a routerLink="/backlog" [queryParams]="{ lob: d.lob.id }" [class]="secondaryBtn">← Backlog</a>
      </div>

      @if (!isTask()) {
        <div class="mb-6 grid grid-cols-2 gap-4 lg:grid-cols-4">
          <app-stat label="Total hours" [value]="hours(d.rollup.totalHours)" hint="Sum of task estimates" />
          <app-stat label="Done hours" [value]="hours(d.rollup.doneHours)" />
          <app-stat label="Progress" [value]="d.rollup.progress == null ? '—' : d.rollup.progress + '%'" />
          <app-stat label="Tasks without estimate" [value]="d.rollup.unestimatedTasks" />
        </div>
      }

      <div class="grid gap-6 xl:grid-cols-[1fr_24rem]">
        <div class="space-y-6">
          <app-card title="Details">
            <form class="space-y-4" (submit)="$event.preventDefault(); save(f)" #f>
              <fieldset [disabled]="!canEdit()" class="space-y-4">
                <app-field label="Title"><input appField name="title" required maxlength="200" [value]="d.item.title" /></app-field>
                <div class="grid gap-4 sm:grid-cols-3">
                  @if (d.statuses.length > 0) {
                    <app-field label="Status">
                      <select appField name="status">
                        @for (s of d.statuses; track s) { <option [value]="s" [selected]="s === d.item.status">{{ statusLabel[s] }}</option> }
                      </select>
                    </app-field>
                  }
                  <app-field label="Priority">
                    <select appField name="priority">
                      @for (p of priorities; track p) { <option [value]="p" [selected]="p === d.item.priority">{{ priorityLabel[p] }}</option> }
                    </select>
                  </app-field>
                  @if (d.canHaveParent) {
                    <app-field [label]="d.parentRequired ? 'Parent' : 'Parent (optional)'">
                      <select appField name="parentId" [required]="d.parentRequired">
                        @if (!d.parentRequired) { <option value="">No parent</option> }
                        @for (p of d.parentChoices; track p.id) { <option [value]="p.id" [selected]="p.id === d.item.parentId">{{ p.key }} · {{ p.title }}</option> }
                      </select>
                    </app-field>
                  }
                </div>
                @if (isTask()) {
                  <div class="grid gap-4 sm:grid-cols-3">
                    <app-field label="Assignee" class="sm:col-span-2">
                      <select appField name="assigneeId">
                        <option value="">Unassigned</option>
                        @if (d.assigneeOutsideSquad; as o) { <option [value]="o.id" selected>{{ o.name }} (not in squad)</option> }
                        @for (m of d.squadMembers; track m.id) { <option [value]="m.id" [selected]="m.id === d.item.assigneeId">{{ m.name }}</option> }
                      </select>
                    </app-field>
                    <app-field label="Estimate (hours)">
                      <input appField type="number" name="estimateHours" min="0" max="1000" step="0.25" [value]="d.item.estimateHours ?? ''" />
                    </app-field>
                  </div>
                }
                <app-field label="Description"><textarea appField name="description" rows="5" maxlength="10000" [value]="d.item.description"></textarea></app-field>
                @if (d.item.type === 'STORY' || d.item.type === 'BUG') {
                  <app-field label="Acceptance criteria"><textarea appField name="acceptanceCriteria" rows="4" maxlength="10000" [value]="d.item.acceptanceCriteria"></textarea></app-field>
                }
                <div class="rounded-md border border-slate-200 p-3">
                  <label class="flex items-center gap-2 text-sm font-medium text-slate-700"><input type="checkbox" name="blocked" [checked]="d.item.blocked" /> Blocked</label>
                  <input appField name="blockedReason" maxlength="500" placeholder="Why is it blocked? (optional)" [value]="d.item.blockedReason" class="mt-2" />
                </div>
                @if (canEdit()) {
                  <button type="submit" [class]="primaryBtn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Save changes' }}</button>
                }
              </fieldset>
              <app-form-status [state]="form.state()" />
            </form>
          </app-card>

          @if (d.childTypes.length > 0) {
            <app-card [title]="childTitle()">
              @if (canEdit()) {
                <div class="mb-4"><app-new-item-form [options]="childOptions()" [fixedParent]="fixedParent()" (added)="load()" /></div>
              }
              @if (d.children.length === 0) {
                <app-empty>Nothing here yet.</app-empty>
              } @else {
                <ul class="divide-y divide-slate-100">
                  @for (c of d.children; track c.id) {
                    <li class="flex flex-wrap items-center gap-3 py-2 text-sm">
                      <app-type-badge [type]="c.type" [short]="true" />
                      <a [routerLink]="['/items', c.id]" class="font-mono text-xs text-slate-500 hover:underline">{{ c.key }}</a>
                      <a [routerLink]="['/items', c.id]" class="min-w-0 flex-1 truncate hover:underline">{{ c.title }}</a>
                      @if (c.blocked) { <span class="rounded bg-red-100 px-1.5 py-0.5 text-[11px] font-semibold text-red-700">Blocked</span> }
                      <app-priority [priority]="c.priority" />
                      @if (c.type === 'TASK') {
                        <span class="text-xs text-slate-600">@if (c.assigneeName) { {{ c.assigneeName }} } @else { <span class="text-amber-700">Unassigned</span> }</span>
                        <span class="w-20 text-right text-xs">@if (c.estimateHours == null) { <span class="text-amber-700">No estimate</span> } @else { {{ hours(c.estimateHours) }} }</span>
                      } @else {
                        <app-progress [value]="c.progress" />
                      }
                      @if (c.statuses.length > 0) { <app-status-select [id]="c.id" [status]="c.status" [options]="c.statuses" [readOnly]="!canEdit()" (changed)="load()" /> }
                    </li>
                  }
                </ul>
              }
            </app-card>
          }
        </div>

        <div class="space-y-6">
          <app-card title="Summary">
            <dl class="space-y-2 text-sm">
              <div class="flex justify-between"><dt class="text-slate-500">Line of Business</dt><dd>{{ d.lob.name }}</dd></div>
              <div class="flex justify-between"><dt class="text-slate-500">Squad</dt><dd>{{ d.lob.squadName }}</dd></div>
              @if (d.statuses.length > 0) {
                <div class="flex items-center justify-between"><dt class="text-slate-500">Status</dt>
                  <dd><app-status-select [id]="d.item.id" [status]="d.item.status" [options]="d.statuses" [readOnly]="!canEdit()" (changed)="load()" /></dd></div>
              }
              @if (d.item.type === 'STORY' || d.item.type === 'BUG') {
                <div class="flex items-center justify-between gap-2">
                  <dt class="text-slate-500">Sprint</dt>
                  <dd class="flex flex-col items-end gap-1">
                    <select aria-label="Sprint" [disabled]="sprintPending() || !d.canManageSprints" (change)="setSprint($any($event.target))" class="rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm">
                      <option value="" [selected]="!d.item.sprintId">No sprint (backlog)</option>
                      @for (s of d.sprintChoices; track s.id) { <option [value]="s.id" [selected]="s.id === d.item.sprintId">{{ s.name }}</option> }
                    </select>
                    @if (sprintError()) { <span role="alert" class="text-xs text-red-600">{{ sprintError() }}</span> }
                  </dd>
                </div>
              }
              @if (isTask() && d.item.sprintId) {
                <div class="flex justify-between"><dt class="text-slate-500">Sprint</dt><dd><a [routerLink]="['/sprints', d.item.sprintId]" class="text-orange-700 hover:underline">{{ d.sprintName }}</a></dd></div>
              }
              @if (!isTask()) { <div class="flex justify-between"><dt class="text-slate-500">Progress</dt><dd><app-progress [value]="d.rollup.progress" /></dd></div> }
              <div class="flex justify-between"><dt class="text-slate-500">Created</dt><dd>{{ d.item.created }}</dd></div>
              @if (d.item.done) { <div class="flex justify-between"><dt class="text-slate-500">Done</dt><dd>{{ d.item.done }}</dd></div> }
            </dl>
          </app-card>

          <app-card title="History">
            @if (d.history.length === 0) {
              <app-empty>No changes yet.</app-empty>
            } @else {
              <ol class="space-y-2 text-sm">
                @for (h of d.history; track h.id) {
                  <li class="border-l-2 border-orange-200 pl-3">
                    <div class="text-xs text-slate-500">{{ h.at }}@if (h.by) { · {{ h.by }} }</div>
                    @if (h.field === 'created') {
                      <div>Created as {{ h.newValue }}</div>
                    } @else {
                      <div><span class="font-medium capitalize">{{ h.field }}</span>: {{ h.oldValue }} → {{ h.newValue }}</div>
                    }
                  </li>
                }
              </ol>
            }
          </app-card>

          @if (canDelete()) {
            <app-card title="Delete">
              <p class="mb-3 text-sm text-slate-500">Items with children cannot be deleted until the children are removed or moved.</p>
              <app-delete-button [path]="'items/' + d.item.id" [label]="'Delete ' + typeLabel[d.item.type]"
                [confirmText]="'Delete ' + d.item.key + ' &quot;' + d.item.title + '&quot;? This cannot be undone.'" (done)="deleted($event)" />
            </app-card>
          }
        </div>
      </div>
    } @else if (notFound()) {
      <app-card><app-empty>This item no longer exists. <a routerLink="/backlog" class="text-orange-700 hover:underline">Back to the backlog</a></app-empty></app-card>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class ItemPage {
  private api = inject(Api);
  private router = inject(Router);
  private session = inject(Session);
  id = input.required<string>();
  readonly data = signal<ItemData | null>(null);
  readonly notFound = signal(false);
  readonly form = new FormRunner();
  readonly sprintPending = signal(false);
  readonly sprintError = signal<string | null>(null);
  readonly canEdit = computed(() => this.session.can('backlog.edit'));
  readonly canDelete = computed(() => this.session.can('backlog.delete'));
  readonly isTask = computed(() => this.data()?.item.type === 'TASK');
  readonly childTitle = computed(() => {
    const d = this.data()!;
    return `${d.childTypes.map((t) => TYPE_LABEL[t]).join(' / ')} items (${d.children.length})`;
  });
  readonly fixedParent = computed<ParentOption | null>(() => {
    const d = this.data();
    return d ? { id: d.item.id, key: d.item.key, title: d.item.title, type: d.item.type, lobId: d.lob.id } : null;
  });
  readonly childOptions = computed(() => {
    const d = this.data()!;
    return { lobs: [{ id: d.lob.id, name: d.lob.name, key: d.lob.key, squadId: d.lob.squadId }], parents: [], membersBySquad: { [d.lob.squadId]: d.squadMembers } };
  });

  readonly primaryBtn = buttonClass();
  readonly secondaryBtn = buttonClass('secondary');
  readonly statusLabel = STATUS_LABEL;
  readonly priorities = PRIORITIES;
  readonly priorityLabel = PRIORITY_LABEL;
  readonly typeLabel = TYPE_LABEL;
  hours = formatHours;

  private loadedId = '';

  async ngOnChanges(): Promise<void> {
    if (this.id() === this.loadedId) return;
    this.loadedId = this.id();
    this.data.set(null);
    this.form.clear();
    await this.load();
  }

  async load(): Promise<void> {
    try {
      this.data.set(await this.api.get<ItemData>(`items/${this.id()}`));
      this.notFound.set(false);
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) this.notFound.set(true);
      else throw e;
    }
  }

  async save(f: HTMLFormElement): Promise<void> {
    const v = new FormData(f);
    const r = await this.form.run(() =>
      this.api.put(`items/${this.id()}`, {
        title: v.get('title'),
        description: v.get('description') ?? '',
        acceptanceCriteria: v.get('acceptanceCriteria') ?? '',
        priority: v.get('priority'),
        status: v.get('status'),
        parentId: v.get('parentId') ?? null,
        assigneeId: v.get('assigneeId') ?? null,
        estimateHours: v.get('estimateHours') ?? null,
        blocked: v.get('blocked') === 'on',
        blockedReason: v.get('blockedReason') ?? '',
      }),
    );
    if (r) await this.load();
  }

  async setSprint(el: HTMLSelectElement): Promise<void> {
    const previous = this.data()!.item.sprintId ?? '';
    this.sprintError.set(null);
    this.sprintPending.set(true);
    try {
      await this.api.put(`items/${this.id()}/sprint`, { sprintId: el.value || null });
      await this.load();
    } catch (e) {
      el.value = previous;
      this.sprintError.set(e instanceof Error ? e.message : 'This change was not saved.');
    } finally {
      this.sprintPending.set(false);
    }
  }

  deleted(r: ActionResult): void {
    void this.router.navigateByUrl((r['redirect'] as string | undefined) ?? '/backlog');
  }
}
