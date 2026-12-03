import { Routes } from '@angular/router';

export const playbooksRoutes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./playbook-list/playbook-list-page').then((m) => m.PlaybookListPage),
  },
  {
    path: ':id',
    loadComponent: () => import('./playbook-page/playbook-page').then((m) => m.PlaybookPage),
  },
];
