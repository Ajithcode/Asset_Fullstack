import { Routes } from '@angular/router';
import { FINANCIAL_MENU, environment } from 'shared-ui';
import { FinPage } from './shared/fin-page/fin-page';
import { FIN_PAGES } from './pages';

/** Live data: every sub module on the Financial service. Demo: the sample ledger, and "contact the admin" where there is no design yet. */
const LIVE = environment.dataMode === 'api';

// Mounted by the shell at /financial; paths match the Financial menu in the shell's sidebar.
export const routes: Routes = [
  // The sidebar menu only expands its submenu; a direct visit to /financial opens the first sub module
  { path: '', redirectTo: FINANCIAL_MENU[0].slug, pathMatch: 'full' },
  ...FINANCIAL_MENU.map((m) =>
    LIVE
      ? { path: m.slug, loadComponent: () => import('./live/fin-live-page').then((x) => x.FinLivePage), data: { slug: m.slug } }
      : FIN_PAGES[m.slug]
        ? { path: m.slug, component: FinPage, data: { config: FIN_PAGES[m.slug] } }
        : { path: m.slug, loadComponent: () => import('./shared/contact-admin').then((m) => m.ContactAdminPage), data: { title: m.label } }
  )
];
