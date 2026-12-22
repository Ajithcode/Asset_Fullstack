import { Route, Routes } from '@angular/router';
import { INVENTORY_MENU, ModulePlaceholder } from 'shared-ui';

// Screen for each menu path ('<module>' or '<module>/<sub page>'); a path without one shows the placeholder.
const PAGES: Record<string, Route['loadComponent']> = {
  'item-master': () => import('./pages/item-master/item-master').then((m) => m.ItemMasterPage),
  'spare-parts-consumables': () => import('./pages/spare-parts-consumables/spare-parts-consumables').then((m) => m.SparePartsConsumablesPage),
  'item-category': () => import('./pages/item-category/item-category').then((m) => m.ItemCategoryPage),
  'warehouse-store-bin': () => import('./pages/warehouse-store-bin/warehouse-store-bin').then((m) => m.WarehouseStoreBinPage),
  'stock-management/stock-receipt': () => import('./pages/stock-management/stock-receipt/stock-receipt').then((m) => m.StockReceiptPage),
  'stock-management/stock-issue': () => import('./pages/stock-management/stock-issue/stock-issue').then((m) => m.StockIssuePage),
  'stock-management/stock-transfer': () => import('./pages/stock-management/stock-transfer/stock-transfer').then((m) => m.StockTransferPage),
  'stock-management/stock-adjustment': () => import('./pages/stock-management/stock-adjustment/stock-adjustment').then((m) => m.StockAdjustmentPage),
  'stock-management/reservation': () => import('./pages/stock-management/reservation/reservation').then((m) => m.ReservationPage),
  'batch-lot-serial': () => import('./pages/batch-lot-serial/batch-lot-serial').then((m) => m.BatchLotSerialPage),
  'expiry-management': () => import('./pages/expiry-management/expiry-management').then((m) => m.ExpiryManagementPage),
  'minimum-reorder-level': () => import('./pages/minimum-reorder-level/minimum-reorder-level').then((m) => m.MinimumReorderLevelPage),
  'supplier': () => import('./pages/supplier/supplier').then((m) => m.SupplierPage),
  'unit-cost': () => import('./pages/unit-cost/unit-cost').then((m) => m.UnitCostPage),
  'integration-wo-wip': () => import('./pages/integration-wo-wip/integration-wo-wip').then((m) => m.IntegrationWoWipPage),
};

function page(path: string, title: string): Route {
  const slug = path.split('/').pop()!;
  const load = PAGES[path];
  return load ? { path: slug, loadComponent: load, title } : { path: slug, component: ModulePlaceholder, data: { title } };
}

// Mounted by the shell at /inventory; paths match INVENTORY_MENU in shared-ui, which the shell's sidebar is built from.
// Modules with sub pages (Stock Management) open their first sub page on the bare path.
export const routes: Routes = [
  { path: '', redirectTo: INVENTORY_MENU[0].slug, pathMatch: 'full' },
  ...INVENTORY_MENU.map((m): Route =>
    m.children?.length
      ? {
          path: m.slug,
          children: [
            { path: '', redirectTo: m.children[0].slug, pathMatch: 'full' },
            ...m.children.map((c) => page(`${m.slug}/${c.slug}`, `${m.label} – ${c.label}`))
          ]
        }
      : page(m.slug, m.label)
  )
];
