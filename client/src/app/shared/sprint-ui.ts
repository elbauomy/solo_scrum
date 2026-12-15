import { Component, computed, input } from '@angular/core';
import { cn } from './ui';

export type SprintState = 'PLANNED' | 'ACTIVE' | 'PAUSED' | 'CLOSED';
export type HealthLevel = 'green' | 'amber' | 'red';
export interface Health { score: number; level: HealthLevel; parts: { burndown: number; reliability: number; scope: number; load: number; blocked: number } }

const LEVEL: Record<HealthLevel, string> = { green: 'bg-green-100 text-green-800', amber: 'bg-amber-100 text-amber-800', red: 'bg-red-100 text-red-700' };
const LEVEL_DOT: Record<HealthLevel, string> = { green: 'bg-green-500', amber: 'bg-amber-500', red: 'bg-red-500' };
const LEVEL_TEXT: Record<HealthLevel, string> = { green: 'Healthy', amber: 'Watch', red: 'Needs action' };
export const healthText = (level: HealthLevel) => LEVEL_TEXT[level];

/** "6h", "1.5h". */
export const fmtH = (h: number) => `${Number.isInteger(h) ? h : h.toFixed(1)}h`;

@Component({
  selector: 'app-health-badge',
  standalone: true,
  template: `<span [class]="cls()" [title]="text()"><span [class]="dot()"></span>{{ health().score }}</span>`,
})
export class HealthBadgeComponent {
  health = input.required<Health>();
  readonly cls = computed(() => cn('inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-xs font-semibold', LEVEL[this.health().level]));
  readonly dot = computed(() => cn('h-2 w-2 rounded-full', LEVEL_DOT[this.health().level]));
  readonly text = computed(() => LEVEL_TEXT[this.health().level]);
}

const STATE: Record<SprintState, string> = {
  PLANNED: 'bg-slate-100 text-slate-700',
  ACTIVE: 'bg-orange-100 text-orange-800',
  PAUSED: 'bg-amber-100 text-amber-900',
  CLOSED: 'bg-green-100 text-green-800',
};
export const STATE_LABEL: Record<SprintState, string> = { PLANNED: 'Planned', ACTIVE: 'Active', PAUSED: 'Paused', CLOSED: 'Closed' };

@Component({
  selector: 'app-sprint-state',
  standalone: true,
  template: `<span [class]="'inline-flex rounded-full px-2 py-0.5 text-xs font-medium ' + style[state()]">{{ label[state()] }}</span>`,
})
export class SprintStateBadgeComponent {
  state = input.required<SprintState>();
  readonly style = STATE;
  readonly label = STATE_LABEL;
}

@Component({
  selector: 'app-health-parts',
  standalone: true,
  template: `<ul class="space-y-1.5">
    @for (r of rows(); track r[0]) {
      <li class="text-xs">
        <div class="flex justify-between text-slate-600"><span>{{ r[0] }} <span class="text-slate-400">({{ r[2] }})</span></span><span>{{ r[1] }}%</span></div>
        <div class="mt-0.5 h-1.5 overflow-hidden rounded-full bg-slate-200">
          <div [class]="'h-full rounded-full ' + (r[1] >= 80 ? 'bg-green-500' : r[1] >= 60 ? 'bg-amber-500' : 'bg-red-500')" [style.width.%]="r[1]"></div>
        </div>
      </li>
    }
  </ul>`,
})
export class HealthPartsComponent {
  parts = input.required<Health['parts']>();
  readonly rows = computed<[string, number, string][]>(() => {
    const p = this.parts();
    return [
      ['Burndown on track', p.burndown, '30%'],
      ['Commitment reliability', p.reliability, '25%'],
      ['Scope stability', p.scope, '15%'],
      ['Load balance', p.load, '15%'],
      ['Blocked / slipped', p.blocked, '15%'],
    ];
  });
}

@Component({
  selector: 'app-load-bar',
  standalone: true,
  template: `<div class="flex items-center gap-2" [title]="assigned() + 'h assigned of ' + capacity() + 'h capacity'">
    <div class="h-2 w-24 overflow-hidden rounded-full bg-slate-200"><div [class]="bar()" [style.width.%]="min(100, pct())"></div></div>
    <span [class]="over() ? 'text-xs font-semibold text-red-700' : 'text-xs text-slate-600'">{{ pct() > 900 ? 'no capacity' : pct() + '%' }}</span>
  </div>`,
})
export class LoadBarComponent {
  assigned = input.required<number>();
  capacity = input.required<number>();
  readonly pct = computed(() => (this.capacity() > 0 ? Math.round((this.assigned() / this.capacity()) * 100) : this.assigned() > 0 ? 999 : 0));
  readonly over = computed(() => this.assigned() > this.capacity() + 0.01);
  readonly bar = computed(() => cn('h-full rounded-full', this.over() ? 'bg-red-500' : this.pct() >= 70 ? 'bg-green-500' : 'bg-amber-400'));
  min = Math.min;
}
