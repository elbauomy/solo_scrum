import { Injectable, computed, inject, signal } from '@angular/core';
import { ActivatedRouteSnapshot, CanActivateFn, Router, RouterStateSnapshot } from '@angular/router';
import { Api, ApiError } from './api';

export interface Me {
  user: {
    id: string;
    username: string;
    displayName: string;
    email: string | null;
    roleName: string;
    isAdmin: boolean;
    permissions: string[];
    mustChangePassword: boolean;
    hasPassword: boolean;
    memberId: string | null;
  };
  allowedPages: string[];
  firstPage: string;
  passwordRule: string;
  minPasswordLength: number;
  features: { releases: boolean; microsoft: boolean };
}

/** The menu pages and the permissions that open each (the server checks the same on every request). */
const PAGES: { path: string; anyOf: string[] }[] = [
  { path: '/', anyOf: ['dashboard.view'] },
  { path: '/squads', anyOf: ['squads.view'] },
  { path: '/lobs', anyOf: ['lobs.view'] },
  { path: '/members', anyOf: ['members.view'] },
  { path: '/backlog', anyOf: ['backlog.view'] },
  { path: '/sprints', anyOf: ['sprints.view'] },
  { path: '/board', anyOf: ['board.view'] },
  { path: '/timeline', anyOf: ['timeline.view'] },
  { path: '/standup', anyOf: ['standup.view'] },
  { path: '/utilization', anyOf: ['utilization.view'] },
  { path: '/reports', anyOf: ['reports.view'] },
  { path: '/settings', anyOf: ['settings.view'] },
  { path: '/data', anyOf: ['data.import', 'data.backup'] },
  { path: '/users', anyOf: ['users.manage'] },
  { path: '/roles', anyOf: ['roles.manage'] },
  { path: '/audit', anyOf: ['audit.view'] },
];

/** Who is signed in. Loaded once, refreshed after sign-in, sign-out and profile changes. */
@Injectable({ providedIn: 'root' })
export class Session {
  private api = inject(Api);
  readonly me = signal<Me | null>(null);
  readonly permissions = computed(() => new Set(this.me()?.user.permissions ?? []));

  can(permission: string): boolean {
    return this.permissions().has(permission);
  }

  canAny(...anyOf: string[]): boolean {
    return anyOf.some((p) => this.permissions().has(p));
  }

  async load(force = false): Promise<Me | null> {
    if (this.me() && !force) return this.me();
    try {
      this.me.set(await this.api.get<Me>('auth/me'));
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) this.me.set(null);
      else throw e;
    }
    return this.me();
  }

  clear(): void {
    this.me.set(null);
  }

  /** The permissions a menu page needs, or undefined for pages outside the menu. */
  pageFor(path: string): { path: string; anyOf: string[] } | undefined {
    return PAGES.find((p) => (p.path === '/' ? path === '/' : path === p.path || path.startsWith(`${p.path}/`)));
  }
}

/**
 * Every page except sign-in: signed in, a temporary password changed first, and the page's permission.
 * Without it, go to the first page this user may open.
 */
export const pageGuard: CanActivateFn = async (route: ActivatedRouteSnapshot, state: RouterStateSnapshot) => {
  const session = inject(Session);
  const router = inject(Router);
  const me = await session.load();
  if (!me) return router.parseUrl('/login');
  const path = state.url.split('?')[0].split('#')[0];
  if (me.user.mustChangePassword && path !== '/profile') return router.parseUrl('/profile');
  const anyOf = (route.data?.['anyOf'] as string[] | undefined) ?? session.pageFor(path)?.anyOf;
  if (anyOf && !session.canAny(...anyOf)) return router.parseUrl(me.firstPage);
  return true;
};
