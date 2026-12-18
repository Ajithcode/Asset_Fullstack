import { SAMPLE_ASSETS, SAMPLE_COMPANY, SAMPLE_SITES, mockOnly, sampleDateTime } from 'shared-ui';
import type { SampleAsset } from 'shared-ui';

/**
 * Asset Hierarchy views (shared sample dataset, review 4.5 / gap 11): location, organizational, physical and functional
 * structures are kept SEPARATE instead of one mixed tree.
 *  - Location: Site > Building > Floor > Room, read-only, owned by Administration › Location Master (LM).
 *  - Organizational: Organization > Department, read-only, owned by Administration › Organization Master (LM).
 *  - Physical: System > Equipment > Assembly, the parent-child asset tree edited on this page (FE).
 *  - Functional: assets grouped by the operational function they serve (FE).
 * A location change never changes the physical parent asset (and the other way round).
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
  { key: 'functional', label: 'Functional', levels: 'Function → Asset', owner: 'Asset Hierarchy (this page)', source: 'FE', readOnly: false },
];

export interface ViewNode {
  id: string;
  /** "Site", "Building", "Floor", "Room", "Organization", "Department", "Function", "Asset" */
  level: string;
  name: string;
  code: string;
  /** Registered asset fields (asset leaves only). */
  assetTag?: string;
  type?: string;
  model?: string;
  manufacturer?: string;
  department?: string;
  location?: string;
  children: ViewNode[];
}

let seq = 0;
function n(level: string, name: string, code: string, children: ViewNode[] = []): ViewNode {
  return { id: `v${++seq}`, level, name, code, children };
}
function a(name: string, tag: string, type: string, model: string, manufacturer: string, department: string, location: string): ViewNode {
  return { id: `v${++seq}`, level: 'Asset', name, code: tag, assetTag: tag, type, model, manufacturer, department, location, children: [] };
}

// Registered assets used by the views: the shared sample register (disposed assets are not part of the hierarchy).
const LIVE = (): SampleAsset[] => SAMPLE_ASSETS.filter((x) => x.status !== 'Disposed');
const assetNode = (x: SampleAsset): ViewNode =>
  a(x.name, x.tag, x.type, x.model, x.manufacturer, x.department, `${x.siteName} › ${x.building} › ${x.floor} › ${x.zone}`);

const slug = (t: string) => t.replace(/[^A-Za-z0-9]+/g, '').toUpperCase();

function buildLocationTree(): ViewNode {
  return n('Root', 'All Sites', 'LM', SAMPLE_SITES.map((site) => {
    const inSite = LIVE().filter((x) => x.siteId === site.id);
    const floors = [...new Set(inSite.map((x) => x.floor))];
    return n('Site', site.name, site.code, [
      n('Building', site.building, `${site.code}-B1`, floors.map((fl) => {
        const onFloor = inSite.filter((x) => x.floor === fl);
        const rooms = [...new Set(onFloor.map((x) => x.zone))];
        return n('Floor', fl, `${site.code}-B1-${slug(fl)}`, rooms.map((z) =>
          n('Room', z, `${site.code}-B1-${slug(fl)}-${slug(z)}`, onFloor.filter((x) => x.zone === z).map(assetNode))));
      })),
    ]);
  }));
}

function buildOrgTree(): ViewNode {
  const live = LIVE();
  const depts = [...new Set(live.map((x) => x.department))].sort();
  return n('Root', 'All Organizations', 'LM', [
    n('Organization', SAMPLE_COMPANY.name, 'ORG-01', depts.map((d) => n('Department', d, `DEP-${slug(d).slice(0, 3)}`, live.filter((x) => x.department === d).map(assetNode)))),
  ]);
}

/** Operational function served by each asset category. */
const FUNCTION_OF: Record<string, [string, string]> = {
  'Power Generation': ['Power Supply & Backup', 'FN-PWR'],
  Electrical: ['Power Supply & Backup', 'FN-PWR'],
  'Renewable Energy': ['Power Supply & Backup', 'FN-PWR'],
  HVAC: ['Cooling & Ventilation', 'FN-HVAC'],
  'Safety & Security': ['Life Safety', 'FN-SAFE'],
  Security: ['Surveillance', 'FN-SEC'],
  'IT Equipment': ['IT End-User Computing', 'FN-IT'],
  'Material Handling': ['Material Handling', 'FN-MH'],
};

function buildFunctionalTree(): ViewNode {
  const live = LIVE();
  const fns = new Map<string, { code: string; assets: SampleAsset[] }>();
  for (const x of live) {
    const [name, code] = FUNCTION_OF[x.category] ?? [x.category, `FN-${slug(x.category).slice(0, 4)}`];
    if (!fns.has(name)) fns.set(name, { code, assets: [] });
    fns.get(name)!.assets.push(x);
  }
  return n('Root', 'All Functions', 'FE', [...fns].map(([name, v]) => n('Function', name, v.code, v.assets.map(assetNode))));
}

const EMPTY = (name: string, code: string) => n('Root', name, code);
export const LOCATION_TREE: ViewNode = mockOnly(buildLocationTree, EMPTY('All Sites', 'LM'));
export const ORG_TREE: ViewNode = mockOnly(buildOrgTree, EMPTY('All Organizations', 'LM'));
export const FUNCTIONAL_TREE: ViewNode = mockOnly(buildFunctionalTree, EMPTY('All Functions', 'FE'));

/** Read-only trees for the non-physical views (the Physical view is the editable asset tree on this page). */
export const VIEW_TREES: Record<Exclude<HierarchyView, 'physical'>, ViewNode> = {
  location: LOCATION_TREE,
  organizational: ORG_TREE,
  functional: FUNCTIONAL_TREE,
};

/** One entry of the hierarchy change history (kept for the session; new changes are added on top). */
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

const GEN_A = SAMPLE_ASSETS[0];
const UPS_A = SAMPLE_ASSETS.find((x) => x.typeKey === 'ups' && x.siteId === GEN_A.siteId) ?? SAMPLE_ASSETS[1];

export const HIERARCHY_HISTORY: HierarchyChange[] = mockOnly(() => [
  {
    date: sampleDateTime(-13, '10:42').replace('T', ' '), tag: GEN_A.tag, name: GEN_A.name, change: 'Location Changed', hierarchy: 'Location',
    from: `${GEN_A.building} › ${GEN_A.floor} › Zone D`, to: `${GEN_A.building} › ${GEN_A.floor} › ${GEN_A.zone}`, by: 'Kabir Shah', source: 'LM',
    note: 'Moved by Movement & Custody transfer. Physical parent (Standby Power System) unchanged.',
  },
  {
    date: sampleDateTime(-29, '15:08').replace('T', ' '), tag: 'BCH-0001', name: 'Battery Charger', change: 'Parent Changed', hierarchy: 'Physical',
    from: `${UPS_A.name} (${UPS_A.tag})`, to: `${GEN_A.name} (${GEN_A.tag})`, by: 'Isha Verma', source: 'FE',
    note: 'Charger re-wired to the generator starter batteries.',
  },
  {
    date: sampleDateTime(-42, '09:15').replace('T', ' '), tag: GEN_A.tag, name: GEN_A.name, change: 'Circular Link Blocked', hierarchy: 'Physical',
    from: GEN_A.name, to: 'Engine Control Panel (ECP-0001)', by: 'System', source: 'BE',
    note: `Rejected: ECP-0001 is a descendant of ${GEN_A.tag}, so it cannot become its parent.`,
  },
  {
    date: sampleDateTime(-84, '11:30').replace('T', ' '), tag: GEN_A.tag, name: GEN_A.name, change: 'Department Changed', hierarchy: 'Organizational',
    from: 'Engineering', to: GEN_A.department, by: 'HR sync (Organization Master)', source: 'EXT',
    note: 'Department realigned in Organization Master; location and physical parent unchanged.',
  },
  {
    date: sampleDateTime(-130, '08:55').replace('T', ' '), tag: 'SYS-PWR-S01', name: 'Standby Power System', change: 'Node Created', hierarchy: 'Physical',
    from: '–', to: 'All Systems', by: 'Isha Verma', source: 'FE', note: `System node created for ${GEN_A.siteName} standby power.`,
  },
], []);
