import type { AssetRegistrationListItem } from '../services/asset-registration/asset-registration';

/**
 * Asset Hierarchy views: location, organizational, physical and functional structures are kept SEPARATE instead of
 * one mixed tree.
 *  - Location: Site > Building > Floor > Room, read-only, built from each registered asset's location (LM).
 *  - Organizational: Department > Asset, read-only, built from each registered asset's department (LM).
 *  - Physical: System > Equipment > Assembly, the parent-child asset tree edited on this page (FE).
 *  - Functional: assets grouped by the category (function) they serve (FE).
 * All trees are built from GET /api/asset-registrations; nothing here is sample data.
 */

/** Data-source codes from the owner review (common rules). */
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string; hint: string }[] = [
  { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured manually on this screen' },
  { code: 'LM', label: 'Linked Master', hint: 'Selected from another module’s master (read-only here)' },
  { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated by the system' },
  { code: 'FD', label: 'Field Device', hint: 'RFID / BLE / GPS / sensors / PLC' },
  { code: 'EXT', label: 'External Integration', hint: 'ERP / HRMS / MES / BMS' },
];

export type HierarchyView = 'location' | 'organizational' | 'physical' | 'functional';

export interface HierarchyViewTab {
  key: HierarchyView;
  label: string;
  levels: string;
  owner: string;
  source: DataSource;
  readOnly: boolean;
}

export const HIERARCHY_VIEW_TABS: HierarchyViewTab[] = [
  { key: 'location', label: 'Location', levels: 'Site → Building → Floor → Room', owner: 'Administration › Location Master', source: 'LM', readOnly: true },
  { key: 'organizational', label: 'Organizational', levels: 'Organization → Department', owner: 'Administration › Organization & Department Master', source: 'LM', readOnly: true },
  { key: 'physical', label: 'Physical', levels: 'System → Equipment → Assembly', owner: 'Asset Hierarchy (this page)', source: 'FE', readOnly: false },
  { key: 'functional', label: 'Functional', levels: 'Function → Asset', owner: 'Asset Hierarchy (this page)', source: 'FE', readOnly: true },
];

export interface ViewNode {
  id: string;
  /** "Root", "Site", "Building", "Floor", "Room", "Department", "Function", "Asset" */
  level: string;
  name: string;
  code: string;
  /** Registered asset fields (asset leaves only). */
  assetTag?: string;
  /** Registered asset record id (asset leaves only). */
  recordId?: string;
  type?: string;
  model?: string;
  manufacturer?: string;
  department?: string;
  location?: string;
  children: ViewNode[];
}

const NONE = '–';
const slug = (t: string) => t.replace(/[^A-Za-z0-9]+/g, '').toUpperCase();
const clean = (v: string | null | undefined) => (v ?? '').trim();

function group(level: string, name: string, code: string, id: string, children: ViewNode[] = []): ViewNode {
  return { id, level, name, code, children };
}

function assetNode(x: AssetRegistrationListItem, viewKey: string): ViewNode {
  const location = [x.siteName, x.buildingName, x.floorName, x.zoneName, x.roomName].map(clean).filter(Boolean).join(' › ') || clean(x.locationPath);
  return {
    id: `${viewKey}:a:${x.id}`,
    level: 'Asset',
    name: x.assetName || x.assetRegistrationId,
    code: x.assetTag || x.assetRegistrationId,
    assetTag: x.assetTag || x.assetRegistrationId,
    recordId: x.id,
    type: clean(x.assetType) || NONE,
    model: NONE,
    manufacturer: clean(x.manufacturer) || NONE,
    department: clean(x.department) || NONE,
    location: location || NONE,
    children: [],
  };
}

/** Disposed assets are not part of the hierarchy. */
const live = (items: AssetRegistrationListItem[]) => items.filter((x) => !/^disposed$/i.test(clean(x.status)));

/** Groups items by a key (empty keys under "Unassigned"), sorted by name. */
function groupBy<T>(items: T[], key: (x: T) => string): [string, T[]][] {
  const map = new Map<string, T[]>();
  for (const x of items) {
    const k = key(x) || 'Unassigned';
    if (!map.has(k)) map.set(k, []);
    map.get(k)!.push(x);
  }
  return [...map].sort(([a], [b]) => a.localeCompare(b));
}

export function buildLocationTree(items: AssetRegistrationListItem[]): ViewNode {
  const sites = groupBy(live(items), (x) => clean(x.siteName));
  return group('Root', 'All Sites', 'LM', 'location:root', sites.map(([site, inSite]) =>
    group('Site', site, slug(site), `location:s:${site}`, groupBy(inSite, (x) => clean(x.buildingName)).map(([b, inB]) =>
      group('Building', b, slug(b), `location:b:${site}|${b}`, groupBy(inB, (x) => clean(x.floorName)).map(([fl, onFloor]) =>
        group('Floor', fl, slug(fl), `location:f:${site}|${b}|${fl}`, groupBy(onFloor, (x) => clean(x.roomName) || clean(x.zoneName)).map(([room, inRoom]) =>
          group('Room', room, slug(room), `location:r:${site}|${b}|${fl}|${room}`, inRoom.map((x) => assetNode(x, 'location')))))))))));
}

export function buildOrgTree(items: AssetRegistrationListItem[], organization: string): ViewNode {
  const depts = groupBy(live(items), (x) => clean(x.department));
  return group('Root', 'All Organizations', 'LM', 'organizational:root', [
    group('Organization', organization || NONE, 'ORG', 'organizational:org', depts.map(([d, inDept]) =>
      group('Department', d, `DEP-${slug(d).slice(0, 3)}`, `organizational:d:${d}`, inDept.map((x) => assetNode(x, 'organizational'))))),
  ]);
}

export function buildFunctionalTree(items: AssetRegistrationListItem[]): ViewNode {
  const fns = groupBy(live(items), (x) => clean(x.category));
  return group('Root', 'All Functions', 'FE', 'functional:root', fns.map(([fn, inFn]) =>
    group('Function', fn, `FN-${slug(fn).slice(0, 4)}`, `functional:fn:${fn}`, inFn.map((x) => assetNode(x, 'functional')))));
}

/** One entry of the hierarchy change history (changes made on this page in this session; new ones on top). */
export interface HierarchyChange {
  date: string;
  /** Asset tag or node code */
  tag: string;
  name: string;
  change: 'Parent Changed' | 'Location Changed' | 'Node Created' | 'Node Edited' | 'Node Removed' | 'Department Changed' | 'Circular Link Blocked';
  hierarchy: 'Physical' | 'Location' | 'Organizational' | 'Functional';
  from: string;
  to: string;
  by: string;
  note: string;
  source: DataSource;
}
