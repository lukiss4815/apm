import { Routes } from '@angular/router';

// The Admin guard sits on the parent route (app.routes.ts).
export const adminRoutes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'host-groups' },
  {
    path: 'host-groups',
    loadComponent: () =>
      import('./host-groups-page/host-groups-page').then((m) => m.HostGroupsPage),
  },
  {
    path: 'modules',
    loadComponent: () => import('./modules-page/modules-page').then((m) => m.ModulesPage),
  },
  {
    path: 'audit',
    loadComponent: () => import('./audit-page/audit-page').then((m) => m.AuditPage),
  },
];
