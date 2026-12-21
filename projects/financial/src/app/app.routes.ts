import { Routes } from '@angular/router';
import { FINANCIAL_MENU } from 'shared-ui';
import { FinPage } from './shared/fin-page/fin-page';
import { FIN_PAGES } from './pages';

// Mounted by the shell at /financial; paths match the Financial menu in the shell's sidebar.
// Sub modules with a page config open FinPage; the rest (no design yet) ask the user to contact the admin.
export const routes: Routes = [
  // The sidebar menu only expands its submenu; a direct visit to /financial opens the first sub module
  { path: '', redirectTo: FINANCIAL_MENU[0].slug, pathMatch: 'full' },
  ...FINANCIAL_MENU.map((m) =>
    FIN_PAGES[m.slug]
      ? { path: m.slug, component: FinPage, data: { config: FIN_PAGES[m.slug] } }
      : { path: m.slug, loadComponent: () => import('./shared/contact-admin').then((m) => m.ContactAdminPage), data: { title: m.label } }
  )
];
