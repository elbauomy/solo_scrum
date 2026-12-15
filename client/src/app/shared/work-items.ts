import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { Api, ApiError } from '../core/api';
import { FieldComponent, FieldDirective, FormRunner, FormStatusComponent, buttonClass, cn } from './ui';

// The same rules and labels as the server (SoloScrum.Domain.Work.WorkItems).

export type ItemType = 'EPIC' | 'FEATURE' | 'STORY' | 'BUG' | 'TASK';
export type ItemStatus = 'NEW' | 'APPROVED' | 'COMMITTED' | 'IN_PROGRESS' | 'DONE';
export type Priority = 'HIGH' | 'MEDIUM' | 'LOW';

export const TYPES: ItemType[] = ['EPIC', 'FEATURE', 'STORY', 'BUG', 'TASK'];
export const PRIORITIES: Priority[] = ['HIGH', 'MEDIUM', 'LOW'];
export const ALL_STATUSES: ItemStatus[] = ['NEW', 'APPROVED', 'COMMITTED', 'IN_PROGRESS', 'DONE'];
export const TYPE_LABEL: Record<ItemType, string> = { EPIC: 'Epic', FEATURE: 'Feature', STORY: 'User Story', BUG: 'Bug', TASK: 'Task' };
export const STATUS_LABEL: Record<ItemStatus, string> = { NEW: 'New', APPROVED: 'Approved', COMMITTED: 'Committed', IN_PROGRESS: 'In Progress', DONE: 'Done' };
export const PRIORITY_LABEL: Record<Priority, string> = { HIGH: 'High', MEDIUM: 'Medium', LOW: 'Low' };
export const PARENT_TYPES: Record<ItemType, ItemType[]> = { EPIC: [], FEATURE: ['EPIC'], STORY: ['FEATURE'], BUG: ['FEATURE'], TASK: ['STORY', 'BUG'] };
export const PARENT_REQUIRED: Record<ItemType, boolean> = { EPIC: false, FEATURE: true, STORY: false, BUG: false, TASK: true };

export function statusesFor(type: ItemType): ItemStatus[] {
  if (type === 'STORY' || type === 'BUG') return ['NEW', 'APPROVED', 'COMMITTED', 'DONE'];
  if (type === 'TASK') return ['NEW', 'IN_PROGRESS', 'DONE'];
  return [];
}

export function childTypesOf(type: ItemType): ItemType[] {
  return TYPES.filter((t) => PARENT_TYPES[t].includes(type));
}

/** "6h", "1.5h". */
export function formatHours(h: number): string {
  return `${Number.isInteger(h) ? h : h.toFixed(1)}h`;
}

const TYPE_STYLE: Record<ItemType, string> = {
  EPIC: 'bg-purple-100 text-purple-800',
  FEATURE: 'bg-sky-100 text-sky-800',
  STORY: 'bg-emerald-100 text-emerald-800',
  BUG: 'bg-red-100 text-red-700',
  TASK: 'bg-slate-100 text-slate-700',
};
const SHORT: Record<ItemType, string> = { EPIC: 'Epic', FEATURE: 'Feat', STORY: 'Story', BUG: 'Bug', TASK: 'Task' };

@Component({
  selector: 'app-type-badge',
  standalone: true,
  template: `<span [class]="cls()">{{ short() ? SHORT[type()] : TYPE_LABEL[type()] }}</span>`,
})
export class TypeBadgeComponent {
  type = input.required<ItemType>();
  short = input(false);
  readonly SHORT = SHORT;
  readonly TYPE_LABEL = TYPE_LABEL;
  readonly cls = computed(() => cn('inline-flex shrink-0 rounded px-1.5 py-0.5 text-[11px] font-semibold', TYPE_STYLE[this.type()]));
}

const PRIORITY_STYLE: Record<Priority, string> = { HIGH: 'text-red-700', MEDIUM: 'text-amber-700', LOW: 'text-slate-500' };

@Component({
  selector: 'app-priority',
  standalone: true,
  template: `<span [class]="'text-xs font-medium ' + style[priority()]">{{ label[priority()] }}</span>`,
})
export class PriorityLabelComponent {
  priority = input.required<Priority>();
  readonly style = PRIORITY_STYLE;
  readonly label = PRIORITY_LABEL;
}

@Component({
  selector: 'app-progress',
  standalone: true,
  template: `@if (value() == null) {
      <span class="text-xs text-slate-400">—</span>
    } @else {
      <div class="flex items-center gap-2" [title]="value() + '% done'">
        <div class="h-1.5 w-16 overflow-hidden rounded-full bg-slate-200"><div class="h-full rounded-full bg-orange-500" [style.width.%]="value()"></div></div>
        <span class="text-xs text-slate-600">{{ value() }}%</span>
      </div>
    }`,
})
export class ProgressBarComponent {
  value = input<number | null>(null);
}

/** Status dropdown that saves as soon as it changes. */
@Component({
  selector: 'app-status-select',
  standalone: true,
  template: `<span class="inline-flex items-center gap-1">
    <select aria-label="Status" [disabled]="pending() || readOnly()" (change)="change($any($event.target))" [class]="cls()">
      @for (s of options(); track s) { <option [value]="s" [selected]="s === value()">{{ label[s] }}</option> }
    </select>
    @if (error()) { <span role="alert" class="text-xs text-red-600">{{ error() }}</span> }
  </span>`,
})
export class StatusSelectComponent {
  private api = inject(Api);
  id = input.required<string>();
  status = input.required<ItemStatus>();
  options = input.required<ItemStatus[]>();
  readOnly = input(false);
  changed = output<ItemStatus>();
  readonly value = signal<ItemStatus>('NEW');
  readonly pending = signal(false);
  readonly error = signal<string | null>(null);
  readonly label = STATUS_LABEL;
  readonly cls = computed(() =>
    cn('rounded-md border border-slate-300 bg-white px-1.5 py-1 text-xs focus:border-orange-500 focus:outline-none', this.value() === 'DONE' && 'border-green-300 bg-green-50 text-green-800', this.pending() && 'opacity-60'),
  );

  constructor() {
    effect(() => this.value.set(this.status()), { allowSignalWrites: true });
  }

  async change(el: HTMLSelectElement): Promise<void> {
    const next = el.value as ItemStatus;
    const previous = this.value();
    this.value.set(next);
    this.error.set(null);
    this.pending.set(true);
    try {
      await this.api.put(`items/${this.id()}/status`, { status: next });
      this.changed.emit(next);
    } catch (e) {
      this.value.set(previous);
      el.value = previous;
      this.error.set(e instanceof ApiError && e.status !== 0 ? e.message : 'This change was not saved. You may be signed out, or this is a view-only account.');
    } finally {
      this.pending.set(false);
    }
  }
}

export interface LobOption { id: string; name: string; key: string; squadId: string }
export interface ParentOption { id: string; key: string; title: string; type: ItemType; lobId: string }
export interface MemberOption { id: string; name: string }
export interface ItemFormOptions { lobs: LobOption[]; parents: ParentOption[]; membersBySquad: Record<string, MemberOption[]> }

/** The "new item" form of the backlog (any type) and of an item page (its children). */
@Component({
  selector: 'app-new-item-form',
  standalone: true,
  imports: [FieldComponent, FieldDirective, FormStatusComponent],
  template: `
    <form class="grid gap-3 md:grid-cols-6 md:items-end" (submit)="$event.preventDefault(); add(f)" #f>
      <app-field label="Type" class="md:col-span-1">
        <select appField name="type" (change)="setType($any($event.target).value)">
          @for (t of allowedTypes(); track t) { <option [value]="t" [selected]="t === type()">{{ typeLabel[t] }}</option> }
        </select>
      </app-field>
      @if (!fixedParent()) {
        <app-field label="Line of Business" class="md:col-span-1">
          <select appField name="lobId" [required]="!parent()" (change)="lobId.set($any($event.target).value); parentId.set('')">
            <option value="">Choose…</option>
            @for (l of options().lobs; track l.id) { <option [value]="l.id" [selected]="l.id === lobId()">{{ l.key }} · {{ l.name }}</option> }
          </select>
        </app-field>
        @if (needsParent()) {
          <app-field [label]="parentRequired() ? 'Parent' : 'Parent (optional)'" class="md:col-span-2">
            <select appField name="parentId" [required]="parentRequired()" (change)="parentId.set($any($event.target).value)">
              <option value="" [selected]="!parentId()">{{ parentRequired() ? 'Choose…' : 'No parent' }}</option>
              @for (p of parentChoices(); track p.id) { <option [value]="p.id" [selected]="p.id === parentId()">{{ p.key }} · {{ typeLabel[p.type] }}: {{ p.title }}</option> }
            </select>
          </app-field>
        }
      }
      <app-field label="Title" [class]="fixedParent() || !needsParent() ? 'md:col-span-3' : 'md:col-span-2'">
        <input appField name="title" required maxlength="200" [placeholder]="'New ' + typeLabel[type()].toLowerCase() + ' title'" />
      </app-field>
      <app-field label="Priority" class="md:col-span-1">
        <select appField name="priority">
          @for (p of priorities; track p) { <option [value]="p" [selected]="p === 'MEDIUM'">{{ priorityLabel[p] }}</option> }
        </select>
      </app-field>
      @if (type() === 'TASK') {
        <app-field label="Assignee" class="md:col-span-2">
          <select appField name="assigneeId">
            <option value="">Unassigned</option>
            @for (m of members(); track m.id) { <option [value]="m.id">{{ m.name }}</option> }
          </select>
        </app-field>
        <app-field label="Estimate (hours)" class="md:col-span-1">
          <input appField type="number" name="estimateHours" min="0" max="1000" step="0.25" placeholder="e.g. 6" />
        </app-field>
      }
      <div class="md:col-span-1">
        <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Add ' + typeLabel[type()] }}</button>
      </div>
      @if (needsParent() && !fixedParent() && parentChoices().length === 0 && parentRequired()) {
        <p class="text-xs text-amber-700 md:col-span-6">There is no {{ parentTypeNames() }} {{ lobId() ? 'in this line of business' : '' }} yet. Create one first.</p>
      }
      <div class="md:col-span-6"><app-form-status [state]="form.state()" /></div>
    </form>
  `,
})
export class NewItemFormComponent {
  private api = inject(Api);
  options = input.required<ItemFormOptions>();
  /** When adding a child from an item page */
  fixedParent = input<ParentOption | null>(null);
  defaultLobId = input<string | null>(null);
  added = output<void>();

  readonly type = signal<ItemType>('EPIC');
  readonly lobId = signal('');
  readonly parentId = signal('');
  readonly form = new FormRunner();
  readonly typeLabel = TYPE_LABEL;
  readonly priorityLabel = PRIORITY_LABEL;
  readonly priorities = PRIORITIES;
  readonly btn = buttonClass('primary', 'w-full');

  private readonly fixedId = computed(() => this.fixedParent()?.id ?? null);
  readonly allowedTypes = computed(() => (this.fixedParent() ? childTypesOf(this.fixedParent()!.type) : TYPES));
  readonly needsParent = computed(() => PARENT_TYPES[this.type()].length > 0);
  readonly parentRequired = computed(() => PARENT_REQUIRED[this.type()]);
  readonly parentChoices = computed(() => this.options().parents.filter((p) => PARENT_TYPES[this.type()].includes(p.type) && (!this.lobId() || p.lobId === this.lobId())));
  readonly parent = computed(() => this.fixedParent() ?? this.options().parents.find((p) => p.id === this.parentId()));
  readonly members = computed(() => {
    const lob = this.parent()?.lobId ?? this.lobId();
    const squadId = this.options().lobs.find((l) => l.id === lob)?.squadId;
    return squadId ? this.options().membersBySquad[squadId] ?? [] : [];
  });
  readonly parentTypeNames = computed(() => PARENT_TYPES[this.type()].map((t) => TYPE_LABEL[t]).join(' or '));

  constructor() {
    // Set the starting choices once per parent / filter, not on every reload of the options.
    effect(
      () => {
        this.fixedId();
        const defaultLob = this.defaultLobId();
        untracked(() => {
          const fixed = this.fixedParent();
          const lobs = this.options().lobs;
          this.type.set(this.allowedTypes()[0]);
          this.lobId.set(fixed?.lobId ?? defaultLob ?? (lobs.length === 1 ? lobs[0].id : ''));
          this.parentId.set(fixed?.id ?? '');
        });
      },
      { allowSignalWrites: true },
    );
  }

  setType(t: ItemType): void {
    this.type.set(t);
    if (!this.fixedParent()) this.parentId.set('');
  }

  async add(f: HTMLFormElement): Promise<void> {
    const d = new FormData(f);
    const r = await this.form.run(() =>
      this.api.post('items', {
        type: this.type(),
        title: d.get('title'),
        lobId: this.fixedParent() ? null : this.lobId(),
        parentId: this.fixedParent()?.id ?? this.parentId(),
        priority: d.get('priority'),
        assigneeId: d.get('assigneeId') ?? null,
        estimateHours: d.get('estimateHours') ?? null,
      }),
    );
    if (r) {
      // The chosen type, line of business and parent stay, so similar items are quick to add.
      (f.elements.namedItem('title') as HTMLInputElement).value = '';
      const est = f.elements.namedItem('estimateHours') as HTMLInputElement | null;
      if (est) est.value = '';
      this.added.emit();
    }
  }
}
