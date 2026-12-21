import { SAMPLE_ASSETS } from 'shared-ui';

/**
 * Component replacement + entity classification (review 4.6), static demo data.
 * Spare parts and consumables are owned by Inventory and work orders by Maintenance: shown read-only here and
 * referenced from the Replace Component workflow, which records the change in the component history.
 */

export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string; hint: string }[] = [
  { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured manually on this screen' },
  { code: 'LM', label: 'Linked Master', hint: 'Selected from another module’s master (read-only here)' },
  { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated by the system' },
  { code: 'FD', label: 'Field Device', hint: 'RFID / BLE / GPS / sensors / PLC' },
  { code: 'EXT', label: 'External Integration', hint: 'ERP / HRMS / MES / BMS' },
];

/** Entity classification: what is managed where (review 4.6). */
export type EntityKind = 'Asset' | 'Sub-asset' | 'Installed Component' | 'Spare Part' | 'Consumable';

export const ENTITY_TYPES: { kind: EntityKind; example: string; ownedBy: string; tracked: string; source: DataSource }[] = [
  { kind: 'Asset', example: 'Diesel Generator 250 kVA (AST-0001)', ownedBy: 'Assets › Asset Register', tracked: 'Own asset record, tag, lifecycle, location and custodian', source: 'FE' },
  { kind: 'Sub-asset', example: 'Engine Assembly C9.3B (ENG-001), independently managed', ownedBy: 'Assets (child asset via Asset Hierarchy)', tracked: 'Own asset record with a parent asset; own maintenance plan', source: 'LM' },
  { kind: 'Installed Component', example: 'Air Filter (AF-001)', ownedBy: 'Assets › Asset Components', tracked: 'Serial, install / removal dates, life, warranty, history under its parent', source: 'FE' },
  { kind: 'Spare Part', example: 'Replacement Air Filter 1R-1808 (SP-AF-1R1808)', ownedBy: 'Inventory', tracked: 'Stock quantity by store; issued against a work order when installed', source: 'LM' },
  { kind: 'Consumable', example: 'Engine Oil 15W-40 (CON-OIL-1540)', ownedBy: 'Inventory', tracked: 'Quantity consumed (litres), not serialized or tracked as a component', source: 'LM' },
];

/** Inventory spare part (owned by Inventory; quantity read-only here, reduced when issued in this session). */
export interface SparePart {
  code: string;
  name: string;
  partNumber: string;
  store: string;
  stock: number;
  unitCost: number;
}

export const SPARE_PARTS: SparePart[] = [
  { code: 'SP-AF-1R1808', name: 'Replacement Air Filter', partNumber: '1R-1808', store: 'Main Store - Bin A12', stock: 6, unitCost: 145 },
  { code: 'SP-FF-1R0751', name: 'Fuel Filter Element', partNumber: '1R-0751', store: 'Main Store - Bin A14', stock: 4, unitCost: 62 },
  { code: 'SP-OF-1R0739', name: 'Engine Oil Filter', partNumber: '1R-0739', store: 'Main Store - Bin A15', stock: 9, unitCost: 38 },
  { code: 'SP-TC-3581471', name: 'Turbocharger Cartridge', partNumber: '358-1471', store: 'Central Warehouse', stock: 1, unitCost: 2850 },
  { code: 'SP-BAT-12V', name: 'Starter Battery 12V 200Ah', partNumber: '153-5720', store: 'Main Store - Bin C03', stock: 2, unitCost: 410 },
  { code: 'SP-FAN-3614511', name: 'Radiator Fan Blade', partNumber: '361-4511', store: 'Central Warehouse', stock: 0, unitCost: 520 },
  { code: 'SP-GEN-UNI', name: 'Generic Replacement Part', partNumber: 'GEN-UNI', store: 'Main Store', stock: 12, unitCost: 75 },
];

/** Open work orders from Maintenance (read-only reference). */
export interface WorkOrderRef {
  id: string;
  title: string;
  status: 'Open' | 'In Progress' | 'Scheduled';
  assetTag: string;
}

/** Tag of the n-th sample asset of a type (gen, chl, ups …). */
const tagAt = (typeKey: string, n = 0): string => SAMPLE_ASSETS.filter((a) => a.typeKey === typeKey)[n]?.tag ?? '';

export const WORK_ORDERS: WorkOrderRef[] = [
  { id: 'WO-2026-0418', title: 'Replace engine filters - 500 hr service', status: 'In Progress', assetTag: tagAt('gen') },
  { id: 'WO-2026-0431', title: 'Starter battery replacement', status: 'Open', assetTag: tagAt('gen') },
  { id: 'WO-2026-0447', title: 'Cooling system corrective repair', status: 'Scheduled', assetTag: tagAt('gen') },
  { id: 'WO-2026-0452', title: 'Compressor overhaul', status: 'Open', assetTag: tagAt('chl') },
  { id: 'WO-2026-0460', title: 'Battery string replacement', status: 'Scheduled', assetTag: tagAt('ups') },
];

/** One replacement / installation event in a component's history. */
export interface ComponentReplacement {
  date: string;
  action: 'Installed' | 'Replaced' | 'Removed';
  removedSerial: string;
  newSerial: string;
  reason: string;
  sparePart: string;
  workOrder: string;
  partCost: number;
  labourCost: number;
  warrantyExpiry: string;
  by: string;
}

export const REPLACEMENT_REASONS = ['End of rated life', 'Failure / breakdown', 'Preventive replacement', 'Upgrade / modification', 'Damaged'];
