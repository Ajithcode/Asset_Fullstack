import { AssetRegistrationListItem, AssetRegistrationListQuery } from '../services/asset-registration/asset-registration';

/*
 * Asset List view model (review §4.2 / §4.13 / §11), fed by GET /api/asset-registrations.
 * The list shows the register fields plus the consolidated values owned by other modules (Location Engine, Tracking &
 * IoT, Health engine, Maintenance, Inspection, Warranty, Audit). A value the list API does not return stays null and
 * is shown as "–": nothing here is sample data. "Disposed" is a lifecycle stage as well as a status in the API.
 */

export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string }[] = [
  { code: 'FE', label: 'Frontend Input (manual / configured)' },
  { code: 'LM', label: 'Linked Master (selected from another module)' },
  { code: 'BE', label: 'Backend Processing (generated / calculated / aggregated)' },
  { code: 'FD', label: 'Field Device (RFID / BLE / GPS / sensors / PLC)' },
  { code: 'EXT', label: 'External Integration (ERP / HRMS / MES / BMS)' },
];

/** Standard lifecycle stages, used until GET /api/asset-registrations/filters returns lifecycleStages. */
export const LIFECYCLE_STAGES = ['Procured', 'Installed', 'In Service', 'Retired', 'Disposed'];

export type AssetIconKey = 'generator' | 'chiller' | 'ups' | 'forklift' | 'fire' | 'ac' | 'laptop' | 'cctv' | 'transformer' | 'solar' | 'box';

/**
 * List item fields the Asset API returns (AssetListItemResponse) beyond the shared contract in
 * services/asset-registration; optional so an older API without them still works.
 */
export interface AssetListItemExtras {
  model?: string | null;
  condition?: string | null;
  subCategory?: string | null;
  serialNumber?: string | null;
  warrantyExpiry?: string | null;
  lifecycleStage?: string | null;
}

export type AssetListApiItem = AssetRegistrationListItem & AssetListItemExtras;

/** List query parameters the Asset API accepts beyond the shared contract (lifecycle stage filter). */
export type AssetListApiQuery = AssetRegistrationListQuery & { lifecycle?: string };

/** GET /api/asset-registrations/filters fields beyond the shared contract. */
export interface AssetListFilterExtras {
  lifecycleStages?: string[] | null;
  models?: string[] | null;
}

/** One row of the asset list (table and grid). */
export interface AssetListRow {
  /** Record id (Mongo); registrationId is the business id such as "AR000003". */
  id: string;
  registrationId: string;
  name: string;
  tag: string;
  imageUrl: string | null;
  category: string;
  subcategory: string;
  type: string;
  manufacturer: string;
  model: string;
  serialNumber: string;
  site: string;
  /** Location below the site, e.g. "Street One > Third Right > Second Colony". */
  area: string;
  locationPath: string;
  custodian: string;
  department: string;
  /** Operational status (basic information status). */
  opStatus: string;
  condition: string;
  criticality: string;
  lifecycle: string;
  /** yyyy-mm-dd, or null when not scheduled. */
  nextMaintenance: string | null;
  /** yyyy-mm-dd, from Warranty & Contracts. */
  warrantyExpiry: string | null;
  /** Not in the list API: always null (shown as "–" / Not tracked / Not Assessed). */
  healthScore: number | null;
  tracking: string;
  lastKnownLocation: string | null;
  lastSeenMins: number | null;
  nextInspection: string | null;
  openWorkOrders: number | null;
  verification: string;
  icon: AssetIconKey;
}

/** Picks a row icon from the asset type / category name. */
const ICON_KEYWORDS: [RegExp, AssetIconKey][] = [
  [/generator/i, 'generator'],
  [/transformer|switchgear|panel/i, 'transformer'],
  [/chiller|cooling|hvac|ahu|air handling/i, 'chiller'],
  [/\bups\b|battery/i, 'ups'],
  [/forklift|truck|vehicle/i, 'forklift'],
  [/fire/i, 'fire'],
  [/air ?con|\bac\b/i, 'ac'],
  [/laptop|computer|server|it /i, 'laptop'],
  [/cctv|camera/i, 'cctv'],
  [/solar/i, 'solar'],
];

const isoDay = (v: string | null | undefined): string | null => (v ? v.slice(0, 10) : null);

export function toListRow(item: AssetListApiItem): AssetListRow {
  const below = [item.buildingName, item.floorName, item.zoneName, item.roomName].filter(Boolean).join(' > ');
  const kind = `${item.assetType ?? ''} ${item.category ?? ''}`;
  return {
    id: item.id,
    registrationId: item.assetRegistrationId,
    name: item.assetName ?? '',
    tag: item.assetTag ?? '',
    imageUrl: item.imageUrl,
    category: item.category ?? '',
    subcategory: item.subCategory ?? '',
    type: item.assetType ?? '',
    manufacturer: item.manufacturer ?? '',
    model: item.model ?? '',
    serialNumber: item.serialNumber ?? '',
    site: item.siteName ?? '',
    area: below,
    locationPath: item.locationPath ?? '',
    custodian: item.custodianName ?? '',
    department: item.department ?? '',
    opStatus: item.status ?? '',
    condition: item.condition ?? '',
    criticality: item.criticality ?? '',
    lifecycle: item.lifecycleStage ?? '',
    nextMaintenance: isoDay(item.nextMaintenanceDate),
    warrantyExpiry: isoDay(item.warrantyExpiry),
    healthScore: null,
    tracking: '',
    lastKnownLocation: null,
    lastSeenMins: null,
    nextInspection: null,
    openWorkOrders: null,
    verification: '',
    icon: ICON_KEYWORDS.find(([re]) => re.test(kind))?.[1] ?? 'box',
  };
}
