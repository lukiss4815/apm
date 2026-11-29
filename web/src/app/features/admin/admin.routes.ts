import { Routes } from '@angular/router';
import { PlaceholderPage } from '../../shared/placeholder-page/placeholder-page';

// Placeholders until F6. The Admin guard sits on the parent route (app.routes.ts).
export const adminRoutes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'host-groups' },
  { path: 'host-groups', component: PlaceholderPage, data: { title: 'Host groups' } },
  { path: 'modules', component: PlaceholderPage, data: { title: 'Modules' } },
  { path: 'audit', component: PlaceholderPage, data: { title: 'Audit log' } },
];
