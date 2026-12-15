import { Component, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, ActionResult } from '../core/api';
import { buttonClass } from './ui';

/** A small button that asks for confirmation, calls the API and reports back (like the previous DeleteButton). */
@Component({
  selector: 'app-delete-button',
  standalone: true,
  template: `<span class="inline">
    <button type="button" [class]="cls" [disabled]="pending()" (click)="run()">{{ pending() ? '…' : label() }}</button>
    @if (error()) { <span role="alert" class="ml-2 text-xs text-red-600">{{ error() }}</span> }
  </span>`,
})
export class DeleteButtonComponent {
  private api = inject(Api);
  path = input.required<string>();
  label = input('Delete');
  confirmText = input('Are you sure you want to delete this?');
  method = input<'delete' | 'post'>('delete');
  body = input<unknown>(undefined);
  done = output<ActionResult>();
  readonly pending = signal(false);
  readonly error = signal<string | null>(null);
  readonly cls = buttonClass('danger', 'px-2 py-1 text-xs');

  async run(): Promise<void> {
    if (!confirm(this.confirmText())) return;
    this.pending.set(true);
    this.error.set(null);
    try {
      const r = this.method() === 'post' ? await this.api.post(this.path(), this.body() ?? {}) : await this.api.delete(this.path(), this.body());
      this.done.emit(r);
    } catch (e) {
      this.error.set(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      this.pending.set(false);
    }
  }
}

/** "← Back to …" link in a page header. */
@Component({
  selector: 'app-back-link',
  standalone: true,
  imports: [RouterLink],
  template: `<a [routerLink]="to()" [class]="cls"><ng-content /></a>`,
})
export class BackLinkComponent {
  to = input.required<string>();
  readonly cls = buttonClass('secondary');
}

/** The bar above a list with "Select all" and "Delete selected" (like the previous BulkDeleteBar). */
@Component({
  selector: 'app-bulk-delete',
  standalone: true,
  template: `<div class="mb-3 flex flex-wrap items-center gap-3 text-sm">
    <label class="flex items-center gap-1.5 text-slate-600">
      <input type="checkbox" [attr.aria-label]="'Select all ' + noun() + 's'" [checked]="allChecked()" (change)="toggleAll.emit($any($event.target).checked)" /> Select all
    </label>
    <button type="button" [class]="cls" [disabled]="count() === 0 || pending()" (click)="run()">
      {{ pending() ? 'Deleting…' : count() > 0 ? 'Delete selected (' + count() + ')' : 'Delete selected' }}
    </button>
    @if (message()) { <span role="status" class="text-green-700">{{ message() }}</span> }
    @if (error()) { <span role="alert" class="text-red-600">{{ error() }}</span> }
  </div>`,
})
export class BulkDeleteComponent {
  private api = inject(Api);
  path = input.required<string>();
  ids = input.required<string[]>();
  allChecked = input(false);
  noun = input('item');
  warning = input('');
  toggleAll = output<boolean>();
  done = output<ActionResult>();
  readonly pending = signal(false);
  readonly message = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly cls = buttonClass('danger', 'px-2.5 py-1 text-xs');
  count = () => this.ids().length;

  async run(): Promise<void> {
    const n = this.count();
    if (!confirm(`Delete ${n} ${this.noun()}${n === 1 ? '' : 's'}? ${this.warning()}`)) return;
    this.pending.set(true);
    this.error.set(null);
    this.message.set(null);
    try {
      const r = await this.api.post(this.path(), { ids: this.ids() });
      this.message.set(r.message ?? null);
      this.done.emit(r);
    } catch (e) {
      this.error.set(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      this.pending.set(false);
    }
  }
}
