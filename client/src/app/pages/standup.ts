import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, ApiError, toQuery } from '../core/api';
import { localToday } from '../shared/format';
import { BadgeComponent, CardComponent, EmptyComponent, FormStatusComponent, FormState, PageHeaderComponent, applyCls, buttonClass, fieldClass, selectCls, tableClass, tdClass, thClass } from '../shared/ui';

interface Named { id: string; name: string }
interface MemberCard {
  member: Named;
  saved: boolean;
  updatedAt: string | null;
  off: boolean;
  leaveNote: string | null;
  suggestion: string;
  blockedList: string;
  initialStatus: string;
  initialBlockers: string;
  initialOffReason: string;
}
interface HistoryRow { id: string; date: string; dateLabel: string; squadId: string; squad: string; member: string; off: boolean; offReason: string; status: string; blockers: string }
interface StandupData {
  squads: Named[];
  allMembers: Named[];
  squadId: string;
  squadName: string | null;
  squadMembers: Named[];
  member: string;
  date: string;
  dayLabel: string;
  canEdit: boolean;
  cards: MemberCard[];
  history: { from: string; to: string; squad: string; member: string; rows: HistoryRow[] };
}

/** One member's status for the day, typed by hand. The suggestion from task activity is only inserted when asked for. */
@Component({
  selector: 'app-standup-member-form',
  standalone: true,
  imports: [FormStatusComponent],
  template: `
    <form class="space-y-3" (submit)="$event.preventDefault(); save()">
      <fieldset [disabled]="readOnly()" class="space-y-3">
        <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
          <label class="flex items-center gap-2 text-sm font-medium text-slate-800">
            <input type="checkbox" name="off" [checked]="off()" [disabled]="c().leaveNote != null" (change)="off.set($any($event.target).checked)" />
            Off today
          </label>
          @if (off() && c().leaveNote == null) {
            <input name="offReason" [value]="reason()" maxlength="200" (input)="reason.set($any($event.target).value)"
              placeholder="Reason (optional), e.g. sick, annual leave" aria-label="Reason for being off"
              class="w-72 max-w-full rounded-md border border-slate-300 px-2 py-1 text-sm" />
          }
          @if (c().leaveNote != null) {
            <span class="text-xs text-amber-800">On leave: {{ c().leaveNote }}. Change it on the member's page.</span>
          }
        </div>

        @if (off()) {
          <p class="rounded-md bg-slate-50 px-3 py-2 text-sm text-slate-600">
            Not working this day{{ c().leaveNote == null ? '. Saving adds a day of leave, so capacity and the timeline plan around it.' : '.' }}
          </p>
        } @else {
          <div class="grid gap-3 md:grid-cols-[2fr_1fr]">
            <label class="block space-y-1">
              <span class="text-sm font-medium text-slate-700">Status</span>
              <textarea name="status" rows="4" maxlength="4000" [class]="field" [value]="status()" (input)="status.set($any($event.target).value)"
                placeholder="What is this person working on? Anything worth noting?"></textarea>
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-medium text-slate-700">Blockers (optional)</span>
              <textarea name="blockers" rows="4" maxlength="4000" [class]="field" [value]="blockers()" (input)="blockers.set($any($event.target).value)"></textarea>
            </label>
          </div>
          <div class="flex flex-wrap items-center gap-3">
            @if (c().suggestion) {
              <button type="button" class="text-xs text-orange-700 hover:underline" (click)="status.set(add(status(), c().suggestion))">Add task activity to the status</button>
            }
            @if (c().blockedList) {
              <button type="button" class="text-xs text-orange-700 hover:underline" (click)="blockers.set(add(blockers(), c().blockedList))">Add blocked tasks</button>
            }
          </div>
          @if (c().suggestion) {
            <pre class="whitespace-pre-wrap rounded-md bg-slate-50 px-3 py-2 font-sans text-xs text-slate-500">{{ c().suggestion }}</pre>
          }
        }
        @if (!readOnly()) {
          <button type="submit" [class]="btn" [disabled]="sending()">{{ sending() ? 'Saving…' : 'Save' }}</button>
        }
      </fieldset>
      <app-form-status [state]="state()" />
    </form>
  `,
})
export class StandupMemberFormComponent implements OnInit {
  private api = inject(Api);
  readonly c = input.required<MemberCard>();
  readonly date = input.required<string>();
  readonly squadId = input.required<string>();
  readonly readOnly = input(false);
  readonly saved = output<void>();
  readonly status = signal('');
  readonly blockers = signal('');
  readonly off = signal(false);
  readonly reason = signal('');
  readonly sending = signal(false);
  readonly state = signal<FormState>({});
  readonly field = fieldClass;
  readonly btn = buttonClass('primary');

  ngOnInit(): void {
    const c = this.c();
    this.status.set(c.initialStatus);
    this.blockers.set(c.initialBlockers);
    this.off.set(c.off);
    this.reason.set(c.initialOffReason);
  }

  add(current: string, extra: string): string {
    return current.trim() ? `${current.trimEnd()}\n${extra}` : extra;
  }

  async save(): Promise<void> {
    this.sending.set(true);
    this.state.set({});
    try {
      const r = await this.api.post('standup', {
        date: this.date(), squadId: this.squadId(), memberId: this.c().member.id,
        // Leave entered on the member's page is not "off" in the standup: that page owns it (the box is locked here).
        ...(this.c().leaveNote != null ? { status: '', blockers: '', off: false, offReason: '' } : { status: this.status(), blockers: this.blockers(), off: this.off(), offReason: this.reason() }),
      });
      this.state.set({ message: r.message ?? 'Saved.' });
      this.saved.emit();
    } catch (e) {
      this.state.set(e instanceof ApiError ? { error: e.message, details: e.details } : { error: 'Something went wrong. Please try again.' });
    } finally {
      this.sending.set(false);
    }
  }
}

@Component({
  selector: 'app-standup',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, EmptyComponent, BadgeComponent, StandupMemberFormComponent],
  template: `
    <app-page-header title="Daily Standup" description="Choose the squad and the day, then type each person's status. Your notes are kept as history." />
    @if (d(); as d) {
      <app-card sectionClass="mb-4">
        <div class="flex flex-wrap items-end gap-3">
          <label class="space-y-1 text-xs font-medium text-slate-600">
            1. Squad
            <select [class]="sel + ' block'" aria-label="Squad" (change)="go({ squad: $any($event.target).value, member: null })">
              @for (s of d.squads; track s.id) { <option [value]="s.id" [selected]="s.id === d.squadId">{{ s.name }}</option> }
            </select>
          </label>
          <label class="space-y-1 text-xs font-medium text-slate-600">
            2. Date
            <input type="date" [class]="sel + ' block'" aria-label="Date" [value]="d.date" (change)="$any($event.target).value && go({ date: $any($event.target).value })" />
          </label>
          <label class="space-y-1 text-xs font-medium text-slate-600">
            Member (optional)
            <select [class]="sel + ' block'" aria-label="Member" (change)="go({ member: $any($event.target).value || null })">
              <option value="">All members</option>
              @for (m of d.squadMembers; track m.id) { <option [value]="m.id" [selected]="m.id === d.member">{{ m.name }}</option> }
            </select>
          </label>
          <a routerLink="/standup" [queryParams]="{ squad: d.squadId }" class="pb-2 text-sm text-orange-700 hover:underline">Today</a>
          <span class="pb-2 text-sm text-slate-500">{{ d.dayLabel }}</span>
        </div>
      </app-card>

      @if (!d.squadName) {
        <app-card><app-empty>Create a squad and add members first.</app-empty></app-card>
      } @else if (d.cards.length === 0) {
        <app-card><app-empty>No active members in {{ d.squadName }}. Add them on the Members page.</app-empty></app-card>
      } @else {
        <div class="space-y-4">
          <p class="text-sm text-slate-600">
            {{ d.cards.length - offNames().length }} present
            @if (offNames().length > 0) {
              · <strong class="text-amber-800">{{ offNames().length }} off</strong> ({{ offNames().join(', ') }})
            }
          </p>
          @for (c of d.cards; track cardKey(c)) {
            <app-card [title]="c.member.name" hasActions>
              <span actions class="flex items-center gap-2 text-xs text-slate-500">
                @if (c.off) { <app-badge tone="amber">Off today</app-badge> }
                {{ c.saved ? 'Saved ' + savedAt(c.updatedAt) : c.off ? 'From leave' : 'Not entered yet' }}
              </span>
              <app-standup-member-form [c]="c" [date]="d.date" [squadId]="d.squadId" [readOnly]="!d.canEdit" (saved)="reload()" />
            </app-card>
          }
        </div>
      }

      <app-card [title]="'Standup history (' + d.history.rows.length + ')'" sectionClass="mt-6" hasActions>
        <a actions [href]="'/api/export/standup' + exportQuery()" class="rounded-md border border-slate-300 bg-white px-2 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50">Export Excel</a>
        <form #hf class="mb-4 flex flex-wrap items-end gap-2" (submit)="$event.preventDefault(); filterHistory(hf)">
          <select name="hsquad" [class]="sel" aria-label="History squad">
            <option value="">All squads</option>
            @for (s of d.squads; track s.id) { <option [value]="s.id" [selected]="s.id === d.history.squad">{{ s.name }}</option> }
          </select>
          <select name="hmember" [class]="sel" aria-label="History member">
            <option value="">All members</option>
            @for (m of d.allMembers; track m.id) { <option [value]="m.id" [selected]="m.id === d.history.member">{{ m.name }}</option> }
          </select>
          <input type="date" name="from" [value]="d.history.from" [class]="sel" aria-label="History from" /> –
          <input type="date" name="to" [value]="d.history.to" [class]="sel" aria-label="History to" />
          <button [class]="apply_">Filter history</button>
        </form>
        @if (d.history.rows.length === 0) {
          <app-empty>No saved standups in this range.</app-empty>
        } @else {
          <div class="overflow-x-auto">
            <table [class]="table">
              <thead><tr><th [class]="th">Date</th><th [class]="th">Squad</th><th [class]="th">Member</th><th [class]="th">Status</th><th [class]="th">Blockers</th></tr></thead>
              <tbody class="divide-y divide-slate-100">
                @for (h of d.history.rows; track h.id) {
                  <tr class="align-top">
                    <td [class]="td + ' whitespace-nowrap'"><a class="hover:underline" routerLink="/standup" [queryParams]="{ squad: h.squadId, date: h.date }">{{ h.dateLabel }}</a></td>
                    <td [class]="td">{{ h.squad }}</td>
                    <td [class]="td">{{ h.member }}</td>
                    <td [class]="td + ' whitespace-pre-wrap text-xs'">
                      @if (h.off) { <span class="font-medium text-amber-800">Off{{ h.offReason ? ': ' + h.offReason : '' }}</span> } @else { {{ h.status || '—' }} }
                    </td>
                    <td [class]="td + ' whitespace-pre-wrap text-xs' + (h.blockers ? ' text-red-700' : '')">{{ h.blockers || '—' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </app-card>
    } @else {
      <p class="text-sm text-slate-500">Loading…</p>
    }
  `,
})
export class StandupPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  readonly d = signal<StandupData | null>(null);
  private q: Record<string, string> = {};
  readonly sel = selectCls;
  readonly apply_ = applyCls;
  readonly table = tableClass;
  readonly th = thClass;
  readonly td = tdClass;
  readonly offNames = computed(() => (this.d()?.cards ?? []).filter((c) => c.off).map((c) => c.member.name));
  readonly exportQuery = computed(() => {
    const h = this.d()?.history;
    return h ? toQuery({ squad: h.squad, member: h.member, from: h.from, to: h.to }) : '';
  });

  constructor() {
    this.route.queryParamMap.subscribe((p) => {
      this.q = Object.fromEntries(p.keys.map((k) => [k, p.get(k) ?? '']));
      void this.reload();
    });
  }

  /** With no date in the address, the date on this computer's clock is used (the server may be in another time zone). */
  async reload(): Promise<void> {
    this.d.set(await this.api.get<StandupData>('standup', { ...this.q, date: this.q['date'] || localToday() }));
  }

  go(change: Record<string, string | null>): void {
    void this.router.navigate([], { queryParams: change, queryParamsHandling: 'merge' });
  }

  filterHistory(form: HTMLFormElement): void {
    const v = new FormData(form);
    const val = (k: string) => ((v.get(k) as string | null) ?? '').trim() || null;
    this.go({ hsquad: val('hsquad'), hmember: val('hmember'), from: val('from'), to: val('to') });
  }

  cardKey(c: MemberCard): string {
    const d = this.d();
    return `${d?.squadId}-${d?.date}-${c.member.id}`;
  }

  savedAt(iso: string | null): string {
    if (!iso) return '';
    return new Date(iso).toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });
  }
}
