import { Routes } from '@angular/router';

export const reviewsRoutes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./review-queue-page/review-queue-page').then((m) => m.ReviewQueuePage),
  },
  {
    path: ':versionId',
    loadComponent: () => import('./review-page/review-page').then((m) => m.ReviewPage),
  },
];
