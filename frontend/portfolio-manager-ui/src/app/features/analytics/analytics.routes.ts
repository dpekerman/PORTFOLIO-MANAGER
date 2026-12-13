import { Routes } from '@angular/router';

export const ANALYTICS_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./analytics-shell.component').then((m) => m.AnalyticsShellComponent),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'performance' },
      {
        path: 'performance',
        loadComponent: () => import('./performance-page.component').then((m) => m.PerformancePageComponent),
      },
      {
        path: 'close-effectiveness',
        loadComponent: () =>
          import('./close-effectiveness-page.component').then((m) => m.CloseEffectivenessPageComponent),
      },
    ],
  },
];
