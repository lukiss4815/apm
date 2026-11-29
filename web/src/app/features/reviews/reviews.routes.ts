import { Routes } from '@angular/router';
import { PlaceholderPage } from '../../shared/placeholder-page/placeholder-page';

// Placeholder until F5.
export const reviewsRoutes: Routes = [
  { path: '', component: PlaceholderPage, data: { title: 'Pending reviews' } },
];
