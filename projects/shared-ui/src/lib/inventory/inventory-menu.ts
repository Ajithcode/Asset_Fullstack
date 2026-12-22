export interface InventoryModule {
  label: string;
  slug: string;
  // Sub pages: the module expands in the sidebar; each opens /inventory/<slug>/<child slug>
  children?: { label: string; slug: string }[];
}

export const INVENTORY_BASE_PATH = '/inventory';

// Sub modules of Inventory, in sidebar order. Each opens /inventory/<slug>.
// The inventory remote builds its routes from this list, so the sidebar and the pages stay in step.
export const INVENTORY_MENU: InventoryModule[] = [
  { label: 'Item Master', slug: 'item-master' },
  { label: 'Spare Parts & Consumables', slug: 'spare-parts-consumables' },
  { label: 'Item Category', slug: 'item-category' },
  { label: 'Warehouse / Store / Bin', slug: 'warehouse-store-bin' },
  {
    label: 'Stock Management',
    slug: 'stock-management',
    children: [
      { label: 'Stock Receipt', slug: 'stock-receipt' },
      { label: 'Stock Issue', slug: 'stock-issue' },
      { label: 'Stock Transfer', slug: 'stock-transfer' },
      { label: 'Stock Adjustment', slug: 'stock-adjustment' },
      { label: 'Reservation', slug: 'reservation' }
    ]
  },
  { label: 'Batch / Lot / Serial Number', slug: 'batch-lot-serial' },
  { label: 'Expiry Management', slug: 'expiry-management' },
  { label: 'Minimum / Reorder Level', slug: 'minimum-reorder-level' },
  { label: 'Supplier', slug: 'supplier' },
  { label: 'Unit Cost', slug: 'unit-cost' },
  { label: 'Integration with WO & WIP', slug: 'integration-wo-wip' }
];
