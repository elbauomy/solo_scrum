import { Component, Directive, ElementRef, Input, booleanAttribute, computed, inject, input, signal } from '@angular/core';
import { ApiError } from '../core/api';

/** Joins class names, leaving out empty ones. */
export function cn(...classes: (string | false | null | undefined)[]): string {
  return classes.filter(Boolean).join(' ');
}

/** ACT look: orange with dark text, soft shadow. */
export const primaryButton =
  'bg-gradient-to-br from-orange-500 to-[#f97a1f] font-semibold text-neutral-950 shadow-sm shadow-orange-500/20 hover:from-orange-400 hover:to-orange-500 disabled:opacity-50';

const focusRing = 'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-orange-500/50 focus-visible:ring-offset-1';

const buttonStyles = {
  primary: primaryButton,
  secondary: 'border border-slate-300 bg-white text-slate-700 shadow-sm hover:border-slate-400 hover:bg-slate-50 disabled:opacity-50',
  danger: 'border border-red-200 bg-white text-red-600 hover:bg-red-50 disabled:opacity-50',
};
export type ButtonVariant = keyof typeof buttonStyles;

export function buttonClass(variant: ButtonVariant = 'primary', extra = ''): string {
  return cn('inline-flex items-center justify-center gap-1.5 rounded-lg px-3.5 py-2 text-sm font-medium transition-all disabled:cursor-not-allowed', focusRing, buttonStyles[variant], extra);
}

export const fieldClass =
  'block w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 shadow-sm transition-colors placeholder:text-slate-400 hover:border-slate-400 focus:border-orange-500 focus:outline-none focus:ring-2 focus:ring-orange-500/25 disabled:bg-slate-50 disabled:text-slate-500';

/** The small filter-bar controls. */
export const selectCls = 'rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm';
export const applyCls = 'rounded-md bg-orange-600 px-3 py-1.5 text-sm font-medium text-white hover:bg-orange-700';

/** Pill-style tab used for report and timeline switchers. */
export function tabClass(active: boolean): string {
  return cn(
    'rounded-lg px-3.5 py-2 text-sm transition-colors',
    active ? 'bg-orange-500 font-semibold text-neutral-950 shadow-sm shadow-orange-500/25' : 'bg-white text-slate-600 ring-1 ring-slate-200 hover:bg-orange-50 hover:text-orange-800 hover:ring-orange-200',
  );
}

export const thClass = 'bg-slate-50/80 px-3 py-2.5 text-left text-[11px] font-semibold uppercase tracking-wider text-slate-500 first:rounded-tl-lg last:rounded-tr-lg';
export const tdClass = 'px-3 py-2.5 align-middle text-slate-700';
export const tableClass = 'min-w-full divide-y divide-slate-100 text-sm [&_tbody_tr]:transition-colors [&_tbody_tr:hover]:bg-orange-50/50';
export const downloadClass = 'inline-flex items-center rounded-lg border border-slate-300 bg-white px-3.5 py-2 text-sm font-medium text-slate-700 shadow-sm transition-colors hover:border-slate-400 hover:bg-slate-50';

/** Applies the field look to an input, select or textarea: <input appField>. */
@Directive({ selector: '[appField]', standalone: true, host: { '[class]': 'cls' } })
export class FieldDirective {
  @Input() extraClass = '';
  get cls(): string {
    return cn(fieldClass, this.extraClass);
  }
}

/** A labelled form field, like the previous version's Field. */
@Component({
  selector: 'app-field',
  standalone: true,
  host: { class: 'block' },
  template: `<label [class]="'block space-y-1 ' + extraClass()">
    <span class="text-[13px] font-medium text-slate-700">{{ label() }}</span>
    <ng-content />
    @if (hint()) {
      <span class="block text-xs text-slate-500">{{ hint() }}</span>
    }
  </label>`,
})
export class FieldComponent {
  label = input.required<string>();
  hint = input<string | null | undefined>();
  extraClass = input('', { alias: 'class' });
}

@Component({
  selector: 'app-card',
  standalone: true,
  host: { class: 'block min-w-0' },
  template: `<section [class]="'min-w-0 rounded-xl border border-slate-200/80 bg-white shadow-[0_1px_2px_rgba(0,0,0,0.04),0_8px_24px_-12px_rgba(0,0,0,0.10)] ' + sectionClass()">
    @if (title() || hasActions()) {
      <header class="flex flex-wrap items-center justify-between gap-2 border-b border-slate-100 px-5 py-3.5">
        @if (title()) {
          <h2 class="flex items-center gap-2 text-sm font-semibold text-slate-900">
            <span aria-hidden="true" class="h-4 w-1 rounded-full bg-orange-500"></span>
            {{ title() }}
          </h2>
        }
        <ng-content select="[actions]" />
      </header>
    }
    <div class="p-5"><ng-content /></div>
  </section>`,
})
export class CardComponent {
  title = input<string | null | undefined>();
  hasActions = input(false, { transform: booleanAttribute });
  sectionClass = input('');
}

@Component({
  selector: 'app-page-header',
  standalone: true,
  host: { class: 'block' },
  template: `<div class="mb-7 flex flex-wrap items-end justify-between gap-3">
    <div>
      <h1 class="text-2xl font-semibold tracking-tight text-slate-900">{{ title() }}</h1>
      @if (description()) {
        <p class="mt-1 max-w-3xl text-sm text-slate-500">{{ description() }}</p>
      }
    </div>
    <ng-content />
  </div>`,
})
export class PageHeaderComponent {
  title = input.required<string>();
  description = input<string | null>();
}

@Component({
  selector: 'app-empty',
  standalone: true,
  template: `<p class="py-6 text-center text-sm text-slate-500"><ng-content /></p>`,
})
export class EmptyComponent {}

export type Tone = 'slate' | 'green' | 'amber' | 'red' | 'orange';
const tones: Record<Tone, string> = {
  slate: 'bg-slate-100 text-slate-700 ring-1 ring-inset ring-slate-200',
  green: 'bg-green-100 text-green-800',
  amber: 'bg-amber-100 text-amber-800',
  red: 'bg-red-100 text-red-700',
  orange: 'bg-orange-100 text-orange-800',
};

@Component({
  selector: 'app-badge',
  standalone: true,
  template: `<span [class]="'inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-medium ' + toneClass()"><ng-content /></span>`,
})
export class BadgeComponent {
  tone = input<Tone>('slate');
  toneClass = computed(() => tones[this.tone()]);
}

@Component({
  selector: 'app-stat',
  standalone: true,
  template: `<div class="relative overflow-hidden rounded-xl border border-slate-200/80 bg-white p-4 shadow-[0_1px_2px_rgba(0,0,0,0.04),0_8px_24px_-12px_rgba(0,0,0,0.10)]">
    <span aria-hidden="true" class="absolute inset-x-0 top-0 h-0.5 bg-gradient-to-r from-orange-500 to-transparent"></span>
    <div class="text-[11px] font-semibold uppercase tracking-wider text-slate-500">{{ label() }}</div>
    <div class="mt-1.5 text-2xl font-semibold tracking-tight text-slate-900">{{ value() }}</div>
    @if (hint()) {
      <div class="mt-1 text-xs text-slate-500">{{ hint() }}</div>
    }
  </div>`,
})
export class StatComponent {
  label = input.required<string>();
  value = input<string | number | null>();
  hint = input<string | null | undefined>();
}

/** The error or success line under a form. */
@Component({
  selector: 'app-form-status',
  standalone: true,
  template: `@if (state().error) {
      <p role="alert" class="mt-2 rounded-md bg-red-50 px-3 py-2 text-sm text-red-700">{{ state().error }}</p>
      @if (state().details?.length) {
        <ul class="mt-1 list-disc pl-6 text-xs text-red-700">
          @for (d of state().details; track $index) {
            <li>{{ d }}</li>
          }
        </ul>
      }
    } @else if (state().message) {
      <p role="status" class="mt-2 rounded-md bg-green-50 px-3 py-2 text-sm text-green-700">{{ state().message }}</p>
      @if (state().details?.length) {
        <ul class="mt-1 list-disc pl-6 text-xs text-amber-800">
          @for (d of state().details; track $index) {
            <li>{{ d }}</li>
          }
        </ul>
      }
    }`,
})
export class FormStatusComponent {
  state = input.required<FormState>();
}

export interface FormState {
  error?: string | null;
  message?: string | null;
  details?: string[];
}

/**
 * The state of one form: sending, the error or success message. `run` calls the API and keeps what the person typed
 * when the server refuses (only a success clears it, when asked).
 */
export class FormRunner {
  readonly pending = signal(false);
  readonly state = signal<FormState>({});

  async run<T>(call: () => Promise<T>, success?: string | ((r: T) => string | undefined)): Promise<T | null> {
    if (this.pending()) return null;
    this.pending.set(true);
    this.state.set({});
    try {
      const r = await call();
      const msg = typeof success === 'function' ? success(r) : (r as { message?: string } | null)?.message ?? success;
      this.state.set({ message: msg ?? null });
      return r;
    } catch (e) {
      this.state.set({ error: e instanceof ApiError || e instanceof Error ? e.message : 'Something went wrong. Please try again.', details: e instanceof ApiError ? e.details : undefined });
      return null;
    } finally {
      this.pending.set(false);
    }
  }

  clear(): void {
    this.state.set({});
  }
}

/** Password field with a button that shows or hides what was typed. */
@Component({
  selector: 'app-password-input',
  standalone: true,
  template: `<div class="relative">
    <input #el [type]="visible() ? 'text' : 'password'" [attr.name]="name()" [attr.autocomplete]="autocomplete()" [required]="required()"
      [class]="fieldCls + ' pr-10'" (input)="value.set(el.value)" [attr.aria-label]="ariaLabel()" />
    <button type="button" (click)="visible.set(!visible())" [attr.aria-label]="visible() ? 'Hide password' : 'Show password'" [title]="visible() ? 'Hide password' : 'Show password'"
      class="absolute inset-y-0 right-0 flex items-center px-3 text-slate-500 hover:text-orange-700">
      @if (visible()) {
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
          <path d="M17.94 17.94A10.94 10.94 0 0 1 12 20c-7 0-11-8-11-8a19.77 19.77 0 0 1 5.06-5.94" /><path d="M9.9 4.24A10.94 10.94 0 0 1 12 4c7 0 11 8 11 8a19.86 19.86 0 0 1-2.16 3.19" /><path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" /><line x1="1" y1="1" x2="23" y2="23" />
        </svg>
      } @else {
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" /><circle cx="12" cy="12" r="3" /></svg>
      }
    </button>
  </div>`,
})
export class PasswordInputComponent {
  name = input<string>('password');
  autocomplete = input<string>('current-password');
  required = input(false, { transform: booleanAttribute });
  ariaLabel = input<string | null>(null);
  readonly value = signal('');
  readonly visible = signal(false);
  readonly fieldCls = fieldClass;
}

/** Puts the cursor in this field when the page opens. */
@Directive({ selector: '[appAutofocus]', standalone: true })
export class AutofocusDirective {
  private el = inject(ElementRef<HTMLElement>);
  ngAfterViewInit(): void {
    setTimeout(() => this.el.nativeElement.focus());
  }
}

export const UI = [FieldDirective, FieldComponent, CardComponent, PageHeaderComponent, EmptyComponent, BadgeComponent, StatComponent, FormStatusComponent, PasswordInputComponent, AutofocusDirective];
