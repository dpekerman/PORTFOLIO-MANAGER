import { Routes } from '@angular/router';

export const TRADING_DECISIONS_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./trading-decisions-page.component').then(
        (module) => module.TradingDecisionsPageComponent,
      ),
  },
];
