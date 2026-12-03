import { Routes } from '@angular/router';
import { adminGuard } from './core/guards/admin.guard';
import { authGuard } from './core/guards/auth.guard';
import { Shell } from './core/layout/shell';
import { ForbiddenPage } from './core/pages/forbidden-page';
import { NotFoundPage } from './core/pages/not-found-page';

export const routes: Routes = [
  {
    path: '',
    component: Shell,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'playbooks' },
      {
        path: 'playbooks',
        loadChildren: () =>
          import('./features/playbooks/playbooks.routes').then((m) => m.playbooksRoutes),
      },
      {
        // One top-level `versions` route (frontend.md §3): `:id` (read-only view) from
        // features/playbooks; `:id/edit` (draft editor) is added from features/editor in F3.
        path: 'versions',
        children: [
          {
            path: ':id',
            loadComponent: () =>
              import('./features/playbooks/version-page/version-page').then((m) => m.VersionPage),
          },
        ],
      },
      {
        path: 'reviews',
        loadChildren: () =>
          import('./features/reviews/reviews.routes').then((m) => m.reviewsRoutes),
      },
      {
        path: 'admin',
        canMatch: [adminGuard],
        loadChildren: () => import('./features/admin/admin.routes').then((m) => m.adminRoutes),
      },
      { path: 'forbidden', component: ForbiddenPage },
      { path: 'not-found', component: NotFoundPage },
      { path: '**', component: NotFoundPage },
    ],
  },
];
