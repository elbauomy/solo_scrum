import { Component, computed, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { filter } from 'rxjs';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { cn } from '../shared/ui';

type NavItem = { href: string; label: string; icon: string; also?: string[] };

/** Small line icons (24x24). */
const ICONS: Record<string, string> = {
  dashboard: '<rect x="3.5" y="3.5" width="7" height="7" rx="1.5" /><rect x="13.5" y="3.5" width="7" height="7" rx="1.5" /><rect x="3.5" y="13.5" width="7" height="7" rx="1.5" /><rect x="13.5" y="13.5" width="7" height="7" rx="1.5" />',
  squads: '<circle cx="9" cy="8.5" r="3" /><path d="M3.5 19c.5-3 2.7-4.8 5.5-4.8s5 1.8 5.5 4.8" /><circle cx="17" cy="9.5" r="2.3" /><path d="M16.5 14.4c2.3.1 3.7 1.6 4 4" />',
  lobs: '<rect x="3.5" y="7.5" width="17" height="12" rx="2" /><path d="M8.5 7.5v-1.5a2 2 0 012-2h3a2 2 0 012 2v1.5M3.5 13h17" />',
  members: '<circle cx="12" cy="8" r="3.5" /><path d="M5 20c.6-3.7 3.4-6 7-6s6.4 2.3 7 6" />',
  backlog: '<path d="M9 6.5h11M9 12h11M9 17.5h11" /><circle cx="4.8" cy="6.5" r="1" /><circle cx="4.8" cy="12" r="1" /><circle cx="4.8" cy="17.5" r="1" />',
  sprints: '<rect x="3.5" y="5" width="17" height="15" rx="2" /><path d="M3.5 10h17M8 3v4M16 3v4" />',
  board: '<rect x="3.5" y="4" width="5" height="16" rx="1.3" /><rect x="9.5" y="4" width="5" height="11" rx="1.3" /><rect x="15.5" y="4" width="5" height="7" rx="1.3" />',
  timeline: '<path d="M3.5 6.5h9M7.5 12h11M5.5 17.5h8" /><circle cx="15.5" cy="6.5" r="1.2" /><circle cx="3.5" cy="12" r="0.01" />',
  standup: '<path d="M4 6.5a2.5 2.5 0 012.5-2.5h11A2.5 2.5 0 0120 6.5v7a2.5 2.5 0 01-2.5 2.5H11l-4.5 4v-4A2.5 2.5 0 014 13.5v-7z" />',
  utilization: '<circle cx="12" cy="12" r="8.5" /><path d="M12 3.5V12l6 6" />',
  reports: '<path d="M4 20h16" /><rect x="5.5" y="11" width="3.5" height="7" rx="1" /><rect x="10.5" y="6" width="3.5" height="12" rx="1" /><rect x="15.5" y="9" width="3.5" height="9" rx="1" />',
  settings: '<path d="M4 8h9M17 8h3M4 16h3M11 16h9" /><circle cx="15" cy="8" r="2" /><circle cx="9" cy="16" r="2" />',
  data: '<path d="M12 4v10m0 0l-3.5-3.5M12 14l3.5-3.5" /><path d="M4.5 15.5v2A2.5 2.5 0 007 20h10a2.5 2.5 0 002.5-2.5v-2" />',
  users: '<circle cx="9" cy="8.5" r="3" /><path d="M3.5 19c.5-3 2.7-4.8 5.5-4.8 1.3 0 2.5.4 3.4 1.1" /><circle cx="17.5" cy="16.5" r="3" /><path d="M17.5 15v1.5l1 .8" />',
  audit: '<path d="M7 3.5h7.5L19 8v11a1.5 1.5 0 01-1.5 1.5h-10A1.5 1.5 0 016 19V5a1.5 1.5 0 011-1.5z" /><path d="M14 3.5V8h5M9.5 12.5h6M9.5 16h4" />',
  roles: '<path d="M12 3.5l7 3v5c0 4.2-3 7.6-7 9-4-1.4-7-4.8-7-9v-5l7-3z" /><path d="M9 12l2 2 4-4" />',
};

const SECTIONS: { title: string; items: NavItem[] }[] = [
  { title: 'Overview', items: [{ href: '/', label: 'Dashboard', icon: 'dashboard' }] },
  {
    title: 'Organization',
    items: [
      { href: '/squads', label: 'Squads', icon: 'squads' },
      { href: '/lobs', label: 'Lines of Business', icon: 'lobs' },
      { href: '/members', label: 'Members', icon: 'members' },
    ],
  },
  {
    title: 'Delivery',
    items: [
      { href: '/backlog', label: 'Backlog', icon: 'backlog', also: ['/items'] },
      { href: '/sprints', label: 'Sprints', icon: 'sprints' },
      { href: '/board', label: 'Sprint Board', icon: 'board' },
      { href: '/timeline', label: 'Timeline', icon: 'timeline' },
      { href: '/standup', label: 'Daily Standup', icon: 'standup' },
      { href: '/utilization', label: 'Utilization', icon: 'utilization' },
      { href: '/reports', label: 'Reports', icon: 'reports' },
    ],
  },
  {
    title: 'System',
    items: [
      { href: '/settings', label: 'Settings', icon: 'settings' },
      { href: '/data', label: 'Import & Backup', icon: 'data' },
    ],
  },
  {
    title: 'Administration',
    items: [
      { href: '/users', label: 'Users', icon: 'users' },
      { href: '/roles', label: 'Roles & Permissions', icon: 'roles' },
      { href: '/audit', label: 'Audit log', icon: 'audit' },
    ],
  },
];

/**
 * The dark ACT sidebar with the menu, the signed-in user and Sign out. On a phone it becomes a top bar with a menu
 * button; the menu closes by itself when a page opens.
 */
@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [RouterOutlet, RouterLink],
  template: `
    <div class="flex min-h-screen flex-col md:flex-row">
      <aside class="no-print z-20 bg-neutral-950 text-neutral-200 md:sticky md:top-0 md:flex md:h-screen md:w-64 md:shrink-0 md:flex-col md:border-r md:border-white/5">
        <div class="flex items-center justify-between px-5 py-3.5 md:py-6">
          <a routerLink="/" aria-label="Solo Scrum home" class="flex items-center gap-3">
            <img src="/brand/act-logo.png" alt="ACT" width="640" height="257" class="h-9 w-auto md:h-10" />
            <span class="hidden h-6 w-px bg-white/15 sm:block" aria-hidden="true"></span>
            <span class="hidden text-sm font-semibold tracking-tight text-neutral-200 sm:block">Solo Scrum</span>
          </a>
          <button type="button" [attr.aria-label]="open() ? 'Close menu' : 'Open menu'" [attr.aria-expanded]="open()" (click)="open.set(!open())"
            class="rounded-lg p-2 text-neutral-300 hover:bg-white/10 md:hidden">
            <svg viewBox="0 0 24 24" class="h-6 w-6 fill-none stroke-current" stroke-width="1.8" stroke-linecap="round">
              @if (open()) { <path d="M6 6l12 12M18 6L6 18" /> } @else { <path d="M4 7h16M4 12h16M4 17h16" /> }
            </svg>
          </button>
        </div>
        <div [class]="(open() ? 'flex' : 'hidden') + ' max-h-[calc(100vh-4.5rem)] flex-col md:flex md:max-h-none md:min-h-0 md:flex-1'">
          <div class="min-h-0 flex-1 overflow-y-auto px-3 pb-4 pt-1">
            <nav aria-label="Main" class="space-y-6">
              @for (section of sections(); track section.title) {
                <div>
                  <div class="px-3 pb-1.5 text-[11px] font-semibold uppercase tracking-wider text-neutral-500">{{ section.title }}</div>
                  <ul class="space-y-0.5">
                    @for (item of section.items; track item.href) {
                      <li>
                        <a [routerLink]="item.href" [attr.aria-current]="isActive(item) ? 'page' : null" [class]="linkClass(item)">
                          @if (isActive(item)) {
                            <span aria-hidden="true" class="absolute -left-3 top-2 bottom-2 w-[3px] rounded-r-full bg-orange-500"></span>
                          }
                          <svg viewBox="0 0 24 24" aria-hidden="true" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"
                            [class]="'h-[18px] w-[18px] shrink-0 fill-none stroke-current ' + (isActive(item) ? 'text-orange-400' : 'text-neutral-500 group-hover:text-neutral-300')"
                            [innerHTML]="icon(item.icon)"></svg>
                          {{ item.label }}
                        </a>
                      </li>
                    }
                  </ul>
                </div>
              }
            </nav>
          </div>
          <div class="border-t border-white/10 p-4">
            <a routerLink="/profile" class="-m-1.5 flex items-center gap-3 rounded-lg p-1.5 transition-colors hover:bg-white/5" title="Your profile and password">
              <div aria-hidden="true" class="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-gradient-to-br from-orange-500 to-[#f97a1f] text-sm font-semibold uppercase text-neutral-950">
                {{ (me()?.user?.displayName ?? '?').slice(0, 1) }}
              </div>
              <div class="min-w-0">
                <div class="truncate text-sm font-medium text-white">{{ me()?.user?.displayName }}</div>
                <span class="block truncate text-xs text-neutral-400">{{ me()?.user?.roleName }}</span>
              </div>
            </a>
            <button type="button" (click)="signOut()" class="mt-3 flex w-full items-center gap-2 rounded-lg px-2 py-1.5 text-sm text-neutral-400 transition-colors hover:bg-white/5 hover:text-white">
              <svg viewBox="0 0 24 24" aria-hidden="true" class="h-4 w-4 fill-none stroke-current" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round">
                <path d="M14 4h3.5A2.5 2.5 0 0120 6.5v11a2.5 2.5 0 01-2.5 2.5H14M10 8l-4 4m0 0l4 4m-4-4h11" />
              </svg>
              Sign out
            </button>
          </div>
        </div>
      </aside>
      <main class="min-w-0 flex-1 px-4 py-6 md:px-10 md:py-9">
        <div class="mx-auto max-w-[1500px]"><router-outlet /></div>
      </main>
    </div>
  `,
})
export class ShellComponent {
  private session = inject(Session);
  private api = inject(Api);
  private router = inject(Router);
  private sanitizer = inject(DomSanitizer);
  readonly me = this.session.me;
  readonly open = signal(false);
  readonly path = signal(this.router.url.split('?')[0]);

  readonly sections = computed(() => {
    const allowed = this.me()?.allowedPages ?? [];
    return SECTIONS.map((s) => ({ ...s, items: s.items.filter((i) => allowed.includes(i.href)) })).filter((s) => s.items.length > 0);
  });

  private icons = new Map(Object.entries(ICONS).map(([k, v]) => [k, this.sanitizer.bypassSecurityTrustHtml(v)]));

  constructor() {
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd)).subscribe((e) => {
      this.path.set((e as NavigationEnd).urlAfterRedirects.split('?')[0]);
      this.open.set(false);
    });
  }

  icon(name: string): SafeHtml {
    return this.icons.get(name)!;
  }

  isActive(item: NavItem): boolean {
    const p = this.path();
    return item.href === '/' ? p === '/' : [item.href, ...(item.also ?? [])].some((x) => p.startsWith(x));
  }

  linkClass(item: NavItem): string {
    return cn(
      'group relative flex items-center gap-3 rounded-lg px-3 py-2 text-[13.5px] transition-colors',
      this.isActive(item) ? 'bg-orange-500/15 font-medium text-orange-300' : 'text-neutral-300 hover:bg-white/[0.06] hover:text-white',
    );
  }

  async signOut(): Promise<void> {
    try {
      await this.api.post('auth/logout');
    } finally {
      this.session.clear();
      await this.router.navigateByUrl('/login');
    }
  }
}
