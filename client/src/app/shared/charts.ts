import { Component, Directive, ElementRef, OnDestroy, computed, inject, input, signal } from '@angular/core';

const ORANGE = '#f97316';
const SLATE = '#64748b';
const SKY = '#0ea5e9';
const GREEN = '#16a34a';
const PALETTE = [ORANGE, SKY, GREEN, SLATE];

/** A round step for the axis: 1, 2, 5, 10, 20, 50… */
function niceMax(v: number): { max: number; step: number } {
  if (v <= 0) return { max: 1, step: 1 };
  const raw = v / 4;
  const pow = Math.pow(10, Math.floor(Math.log10(raw)));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * pow).find((s) => s >= raw) ?? 10 * pow;
  return { max: Math.ceil(v / step) * step, step };
}

/** Follows the chart's real width so text is never stretched. */
@Directive()
abstract class Sized implements OnDestroy {
  private el = inject(ElementRef<HTMLElement>);
  readonly width = signal(720);
  private ro = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver((e) => this.width.set(Math.max(280, Math.round(e[0].contentRect.width))));
  constructor() {
    this.ro?.observe(this.el.nativeElement);
  }
  ngOnDestroy(): void {
    this.ro?.disconnect();
  }
}

const PAD = { l: 44, r: 12, t: 10, b: 26 };

export interface BurndownPoint { date: string; ideal: number; actual: number | null }

/** Remaining hours per day (steps) against the ideal line. */
@Component({
  selector: 'app-burndown-chart',
  standalone: true,
  host: { class: 'block min-w-0' },
  template: `
    <div role="img" aria-label="Burndown chart: remaining hours per day against the ideal line">
      <svg [attr.viewBox]="'0 0 ' + width() + ' ' + height()" [attr.width]="width()" [attr.height]="height()" class="block" (mouseleave)="hover.set(null)">
        @for (t of ticks(); track t) {
          <line [attr.x1]="PAD.l" [attr.x2]="width() - PAD.r" [attr.y1]="y(t)" [attr.y2]="y(t)" stroke="#e5e5e5" stroke-dasharray="3 3" />
          <text [attr.x]="PAD.l - 6" [attr.y]="y(t) + 4" text-anchor="end" font-size="11" fill="#64748b">{{ t }}</text>
        }
        @for (p of data(); track p.date; let i = $index) {
          @if (i % labelEvery() === 0) {
            <text [attr.x]="x(i)" [attr.y]="height() - 8" text-anchor="middle" font-size="11" fill="#64748b">{{ p.date.slice(5) }}</text>
          }
          <rect [attr.x]="x(i) - step() / 2" y="0" [attr.width]="step()" [attr.height]="height() - PAD.b" fill="transparent" (mouseenter)="hover.set(i)" />
        }
        <path [attr.d]="idealPath()" fill="none" [attr.stroke]="SLATE" stroke-dasharray="5 4" stroke-width="1.5" />
        <path [attr.d]="actualPath()" fill="none" [attr.stroke]="ORANGE" stroke-width="2" />
        @for (p of data(); track p.date; let i = $index) {
          @if (p.actual != null) { <circle [attr.cx]="x(i)" [attr.cy]="y(p.actual)" r="3" [attr.fill]="ORANGE" /> }
        }
        @if (hover() != null) {
          <line [attr.x1]="x(hover()!)" [attr.x2]="x(hover()!)" [attr.y1]="PAD.t" [attr.y2]="height() - PAD.b" stroke="#cbd5e1" />
        }
      </svg>
      <div class="mt-1 flex flex-wrap items-center justify-center gap-4 text-xs text-slate-600">
        <span class="flex items-center gap-1"><span class="inline-block h-0.5 w-5 border-t-2 border-dashed border-slate-500"></span> Ideal</span>
        <span class="flex items-center gap-1"><span class="inline-block h-0.5 w-5 bg-orange-500"></span> Remaining hours</span>
        @if (hover() != null) {
          <span class="rounded bg-slate-100 px-2 py-0.5">{{ data()[hover()!].date }} · ideal {{ data()[hover()!].ideal }} · remaining {{ data()[hover()!].actual ?? '—' }}</span>
        }
      </div>
    </div>
  `,
})
export class BurndownChartComponent extends Sized {
  data = input.required<BurndownPoint[]>();
  height = input(280);
  readonly hover = signal<number | null>(null);
  readonly PAD = PAD;
  readonly ORANGE = ORANGE;
  readonly SLATE = SLATE;
  private readonly scale = computed(() => niceMax(Math.max(0, ...this.data().flatMap((p) => [p.ideal, p.actual ?? 0]))));
  readonly ticks = computed(() => {
    const { max, step } = this.scale();
    const out: number[] = [];
    for (let v = 0; v <= max + 1e-9; v += step) out.push(Math.round(v * 100) / 100);
    return out;
  });
  readonly step = computed(() => (this.width() - PAD.l - PAD.r) / Math.max(1, this.data().length - 1));
  readonly labelEvery = computed(() => Math.max(1, Math.ceil(this.data().length / 12)));
  x = (i: number) => PAD.l + (this.data().length <= 1 ? (this.width() - PAD.l - PAD.r) / 2 : i * this.step());
  y = (v: number) => PAD.t + (1 - v / this.scale().max) * (this.height() - PAD.t - PAD.b);
  readonly idealPath = computed(() => this.data().map((p, i) => `${i ? 'L' : 'M'}${this.x(i)},${this.y(p.ideal)}`).join(' '));
  /** Steps: the value holds until the next day. */
  readonly actualPath = computed(() => {
    let d = '';
    let prev: number | null = null;
    this.data().forEach((p, i) => {
      if (p.actual == null) {
        prev = null;
        return;
      }
      if (prev == null) d += `M${this.x(i)},${this.y(p.actual)}`;
      else d += `L${this.x(i)},${this.y(prev)}L${this.x(i)},${this.y(p.actual)}`;
      prev = p.actual;
    });
    return d;
  });
}

export interface BarSeries { key: string; name: string; color?: string }

/** Grouped bars: one group per `label`, one bar per series. */
@Component({
  selector: 'app-grouped-bars',
  standalone: true,
  host: { class: 'block min-w-0' },
  template: `
    <div role="img" aria-label="Bar chart">
      <svg [attr.viewBox]="'0 0 ' + width() + ' ' + height()" [attr.width]="width()" [attr.height]="height()" class="block">
        @for (t of ticks(); track t) {
          <line [attr.x1]="PAD.l" [attr.x2]="width() - PAD.r" [attr.y1]="y(t)" [attr.y2]="y(t)" stroke="#e5e5e5" stroke-dasharray="3 3" />
          <text [attr.x]="PAD.l - 6" [attr.y]="y(t) + 4" text-anchor="end" font-size="11" fill="#64748b">{{ t }}{{ unit() }}</text>
        }
        @for (row of data(); track $index; let gi = $index) {
          @if (gi % labelEvery() === 0) {
            <text [attr.x]="groupX(gi) + groupW() / 2" [attr.y]="height() - 8" text-anchor="middle" font-size="11" fill="#64748b">{{ row['label'] }}</text>
          }
          @for (s of series(); track s.key; let si = $index) {
            @if (num(row[s.key]) > 0) {
              <rect [attr.x]="groupX(gi) + groupW() * 0.1 + si * barW()" [attr.y]="y(num(row[s.key]))" [attr.width]="barW() - 2"
                [attr.height]="y(0) - y(num(row[s.key]))" [attr.fill]="color(s, si)" rx="3">
                <title>{{ row['label'] }} · {{ s.name }}: {{ row[s.key] }}{{ unit() }}</title>
              </rect>
            }
          }
        }
      </svg>
      <div class="mt-1 flex flex-wrap items-center justify-center gap-4 text-xs text-slate-600">
        @for (s of series(); track s.key; let si = $index) {
          <span class="flex items-center gap-1"><span class="inline-block h-2.5 w-2.5 rounded-sm" [style.background]="color(s, si)"></span>{{ s.name }}</span>
        }
      </div>
    </div>
  `,
})
export class GroupedBarsComponent extends Sized {
  data = input.required<Record<string, string | number | null>[]>();
  series = input.required<BarSeries[]>();
  height = input(280);
  unit = input('');
  readonly PAD = PAD;
  private readonly scale = computed(() => niceMax(Math.max(0, ...this.data().flatMap((r) => this.series().map((s) => this.num(r[s.key]))))));
  readonly ticks = computed(() => {
    const { max, step } = this.scale();
    const out: number[] = [];
    for (let v = 0; v <= max + 1e-9; v += step) out.push(Math.round(v * 100) / 100);
    return out;
  });
  readonly groupW = computed(() => (this.width() - PAD.l - PAD.r) / Math.max(1, this.data().length));
  /** With many groups, only every n-th label is written so they do not run into each other (each bar's tooltip still names it). */
  readonly labelEvery = computed(() => {
    const longest = Math.max(1, ...this.data().map((r) => String(r['label'] ?? '').length));
    return Math.max(1, Math.ceil((longest * 6.5 + 8) / Math.max(1, this.groupW())));
  });
  readonly barW = computed(() => (this.groupW() * 0.8) / Math.max(1, this.series().length));
  groupX = (i: number) => PAD.l + i * this.groupW();
  y = (v: number) => PAD.t + (1 - v / this.scale().max) * (this.height() - PAD.t - PAD.b);
  num = (v: string | number | null | undefined) => (typeof v === 'number' ? v : 0);
  color = (s: BarSeries, i: number) => s.color ?? PALETTE[i % PALETTE.length];
}
