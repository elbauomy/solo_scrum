import { Routes } from '@angular/router';
import { pageGuard } from './core/session';
import { ShellComponent } from './layout/shell';
import { LoginPage } from './pages/login';
import { StandupPage } from './pages/standup';
import { UtilizationMonthPage, UtilizationPage } from './pages/utilization';
import { PendingPage } from './pages/pending';
import { ProfilePage } from './pages/profile';
import { SettingsPage } from './pages/settings';
import { LobPage, LobsPage, SquadPage, SquadsPage } from './pages/org';
import { MemberPage, MembersPage } from './pages/members';
import { BacklogPage } from './pages/backlog';
import { ItemPage } from './pages/item';
import { DataPage } from './pages/data';
import { SprintPage, SprintsPage } from './pages/sprints';
import { BoardPage } from './pages/board';
import { SprintImportPage } from './pages/sprint-import';
import { DailyPlanPage, TimelinePage } from './pages/timeline';
import { AuditEntryPage, AuditPage, RolePage, RolesPage, UserPage, UsersPage } from './pages/admin';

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
      { path: 'backlog', component: BacklogPage, canActivate: [pageGuard] },
      { path: 'items/:id', component: ItemPage, canActivate: [pageGuard], data: { anyOf: ['backlog.view'] } },
      { path: 'sprints', component: SprintsPage, canActivate: [pageGuard] },
      { path: 'sprints/import', component: SprintImportPage, canActivate: [pageGuard], data: { anyOf: ['sprints.import'] } },
      { path: 'sprints/:id', component: SprintPage, canActivate: [pageGuard], data: { anyOf: ['sprints.view'] } },
      { path: 'board', component: BoardPage, canActivate: [pageGuard] },
      { path: 'timeline', component: TimelinePage, canActivate: [pageGuard] },
      { path: 'timeline/daily', component: DailyPlanPage, canActivate: [pageGuard], data: { anyOf: ['timeline.view'] } },
      { path: 'standup', component: StandupPage, canActivate: [pageGuard] },
      { path: 'utilization', component: UtilizationPage, canActivate: [pageGuard] },
      { path: 'utilization/month', component: UtilizationMonthPage, canActivate: [pageGuard], data: { anyOf: ['utilization.view'] } },
      pending('reports', 'Reports'),
      { path: 'settings', component: SettingsPage, canActivate: [pageGuard] },
      { path: 'data', component: DataPage, canActivate: [pageGuard] },
      { path: 'users', component: UsersPage, canActivate: [pageGuard] },
      { path: 'users/:id', component: UserPage, canActivate: [pageGuard] },
      { path: 'roles', component: RolesPage, canActivate: [pageGuard] },
      { path: 'roles/new', component: RolePage, canActivate: [pageGuard] },
      { path: 'roles/:id', component: RolePage, canActivate: [pageGuard] },
      { path: 'audit', component: AuditPage, canActivate: [pageGuard] },
      { path: 'audit/:id', component: AuditEntryPage, canActivate: [pageGuard] },
      { path: 'profile', component: ProfilePage, canActivate: [pageGuard] },
    ],
  },
  { path: '**', redirectTo: '' },
];
