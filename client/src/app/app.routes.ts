import { Routes } from '@angular/router';
import { pageGuard } from './core/session';
import { ShellComponent } from './layout/shell';
import { LoginPage } from './pages/login';
import { PendingPage } from './pages/pending';
import { ProfilePage } from './pages/profile';
import { SettingsPage } from './pages/settings';
import { LobPage, LobsPage, SquadPage, SquadsPage } from './pages/org';
import { MemberPage, MembersPage } from './pages/members';

const pending = (path: string, title: string) => ({ path, component: PendingPage, canActivate: [pageGuard], data: { title } });

export const routes: Routes = [
  { path: 'login', component: LoginPage },
  {
    path: '',
    component: ShellComponent,
    canActivate: [pageGuard],
    children: [
      pending('', 'Dashboard'),
      { path: 'squads', component: SquadsPage, canActivate: [pageGuard] },
      { path: 'squads/:id', component: SquadPage, canActivate: [pageGuard] },
      { path: 'lobs', component: LobsPage, canActivate: [pageGuard] },
      { path: 'lobs/:id', component: LobPage, canActivate: [pageGuard] },
      { path: 'members', component: MembersPage, canActivate: [pageGuard] },
      { path: 'members/:id', component: MemberPage, canActivate: [pageGuard] },
      pending('backlog', 'Backlog'),
      pending('sprints', 'Sprints'),
      pending('board', 'Sprint Board'),
      pending('timeline', 'Timeline'),
      pending('standup', 'Daily Standup'),
      pending('utilization', 'Utilization'),
      pending('reports', 'Reports'),
      { path: 'settings', component: SettingsPage, canActivate: [pageGuard] },
      pending('data', 'Import & Backup'),
      pending('users', 'Users'),
      pending('roles', 'Roles & Permissions'),
      pending('audit', 'Audit log'),
      { path: 'profile', component: ProfilePage, canActivate: [pageGuard] },
    ],
  },
  { path: '**', redirectTo: '' },
];
