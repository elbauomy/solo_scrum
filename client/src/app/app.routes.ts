import { Routes } from '@angular/router';
import { pageGuard } from './core/session';
import { ShellComponent } from './layout/shell';
import { LoginPage } from './pages/login';
import { PendingPage } from './pages/pending';

const pending = (path: string, title: string) => ({ path, component: PendingPage, canActivate: [pageGuard], data: { title } });

export const routes: Routes = [
  { path: 'login', component: LoginPage },
  {
    path: '',
    component: ShellComponent,
    canActivate: [pageGuard],
    children: [
      pending('', 'Dashboard'),
      pending('squads', 'Squads'),
      pending('lobs', 'Lines of Business'),
      pending('members', 'Members'),
      pending('backlog', 'Backlog'),
      pending('sprints', 'Sprints'),
      pending('board', 'Sprint Board'),
      pending('timeline', 'Timeline'),
      pending('standup', 'Daily Standup'),
      pending('utilization', 'Utilization'),
      pending('reports', 'Reports'),
      pending('settings', 'Settings'),
      pending('data', 'Import & Backup'),
      pending('users', 'Users'),
      pending('roles', 'Roles & Permissions'),
      pending('audit', 'Audit log'),
      pending('profile', 'Your profile'),
    ],
  },
  { path: '**', redirectTo: '' },
];
