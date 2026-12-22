import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', loadComponent: () => import('./locating/locating').then((m) => m.Locating) }
];
