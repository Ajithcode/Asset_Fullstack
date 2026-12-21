/**
 * Asset Hierarchy (static demo): sites > buildings / areas > floors > systems > assets, where an asset can parent
 * other assets (its sub assets / components). The registered assets use the same tags as the asset register
 * (ASSET_RECORDS in shared-ui, built from the shared sample dataset), so Asset List can show each asset's sub assets.
 * The tree is kept in memory for the browser session: the Asset Hierarchy page edits it, Asset List reads it.
 */
import { ASSET_RECORDS, AssetRecord, SAMPLE_ASSETS, SAMPLE_SITES, mockOnly } from 'shared-ui';

/** Grouping levels plus the assets themselves. Assets can also parent other assets (sub-components). */
export type NodeKind = 'root' | 'site' | 'building' | 'area' | 'floor' | 'system' | 'asset';
export type HierarchyStatus = 'Active' | 'Under Maintenance' | 'In Repair' | 'Inactive';
export type HierarchyIcon =
  | 'generic' | 'chiller' | 'ahu' | 'compressor' | 'pump' | 'panel' | 'switchgear' | 'transformer' | 'fire' | 'alarm'
  | 'server' | 'ups' | 'generator' | 'solar' | 'conveyor' | 'forklift' | 'pallet';

export interface HierarchyNode {
  id: number;
  kind: NodeKind;
  name: string;
  /** Asset tag for assets, short code for grouping levels. */
  tag: string;
  type: string;
  model: string;
  manufacturer: string;
  status: HierarchyStatus;
  description: string;
  icon: HierarchyIcon;
  /** Created with "Create Hierarchy Node" in this session: shown with a "New" badge. */
  isNew?: boolean;
  children: HierarchyNode[];
}

let nextId = 1;

/** Id for a node created in this session. */
export function nextHierarchyId(): number {
  return nextId++;
}

export function group(kind: NodeKind, name: string, tag: string, children: HierarchyNode[] = []): HierarchyNode {
  return { id: nextId++, kind, name, tag, type: '', model: '', manufacturer: '', status: 'Active', description: '', icon: 'generic', children };
}

export function asset(
  name: string,
  tag: string,
  type: string,
  model: string,
  manufacturer: string,
  icon: HierarchyIcon,
  status: HierarchyStatus = 'Active',
  children: HierarchyNode[] = [],
): HierarchyNode {
  return { id: nextId++, kind: 'asset', name, tag, type, model, manufacturer, status, description: '', icon, children };
}

const RECORD_ICONS: Record<AssetRecord['icon'], HierarchyIcon> = {
  generator: 'generator',
  chiller: 'chiller',
  ups: 'ups',
  forklift: 'forklift',
  fire: 'fire',
  ac: 'ahu',
  laptop: 'server',
  cctv: 'generic',
  transformer: 'transformer',
  solar: 'solar',
};

/** Hierarchy status of a registered asset (Disposed / In Storage show as Inactive). */
export function hierarchyStatus(record: AssetRecord): HierarchyStatus {
  if (record.status === 'Under Maintenance' || record.status === 'In Repair') return record.status;
  if (record.status === 'Disposed' || record.status === 'In Storage') return 'Inactive';
  return 'Active';
}

/** Hierarchy node for a registered asset (same name, tag, type, model and manufacturer as the register). */
export function registeredAsset(record: AssetRecord, children: HierarchyNode[] = []): HierarchyNode {
  const icon = record.type === 'AHU' ? 'ahu' : record.type === 'Pallet Jack' ? 'pallet' : record.type === 'Fire Alarm Panel' ? 'alarm' : RECORD_ICONS[record.icon];
  return asset(record.name, record.tag, record.type, record.model, record.manufacturer, icon, hierarchyStatus(record), children);
}

/** Sub assets (components) per sample asset type: name, type, icon. Tags are the parent tag + "-C<n>". */
const PARTS: Record<string, [string, string, HierarchyIcon][]> = {
  gen: [['Alternator', 'Alternator', 'generator'], ['Engine Control Panel', 'Control Panel', 'panel'], ['Fuel Day Tank', 'Fuel Tank', 'generic']],
  chl: [['Compressor A', 'Compressor', 'compressor'], ['Compressor B', 'Compressor', 'compressor'], ['Chilled Water Pump', 'Pump', 'pump']],
  ahu: [['Supply Fan', 'Fan', 'ahu'], ['Filter Bank', 'Filter', 'generic']],
  ups: [['Battery Cabinet', 'Battery Cabinet', 'ups'], ['Static Bypass Switch', 'Switch', 'switchgear']],
  trf: [['On-Load Tap Changer', 'Tap Changer', 'switchgear'], ['Cooling Fans', 'Fan', 'ahu']],
  flt: [['Traction Battery', 'Battery', 'ups']],
  fpm: [['Jockey Pump', 'Pump', 'pump'], ['Fire Pump Controller', 'Control Panel', 'panel']],
};

function reg(record: AssetRecord): HierarchyNode {
  const typeKey = SAMPLE_ASSETS.find((x) => x.tag === record.tag)?.typeKey ?? '';
  const parts = (PARTS[typeKey] ?? []).map(([name, type, icon], i) => asset(name, `${record.tag}-C${i + 1}`, type, '', record.manufacturer, icon));
  return registeredAsset(record, parts);
}

/** All Assets > site > building > zone > assets, built from the shared register. */
function buildTree(): HierarchyNode {
  return group('root', 'All Assets', 'ALL',
    mockOnly(() => SAMPLE_SITES, [] as typeof SAMPLE_SITES).map((site) =>
      group('site', site.name, site.code, [
        group('building', site.building, `${site.code}-B1`,
          site.zones.map((zone, zi) =>
            group('area', zone, `${site.code}-Z${zi + 1}`,
              ASSET_RECORDS.filter((r) => r.site === site.name && r.area === `${site.building} - ${zone}`).map((r) => reg(r)),
            ),
          ),
        ),
      ]),
    ),
  );
}

/** The hierarchy, shared by Asset Hierarchy (edits it) and Asset List (shows sub assets). */
export const HIERARCHY_ROOT: HierarchyNode = buildTree();

/** A child of an asset in the hierarchy, as Asset List shows it under the asset's name. */
export interface HierarchySubItem {
  id: string;
  name: string;
  tag: string;
  /** "Asset", "System", "Floor" … */
  kind: string;
  type: string;
  status: string;
  /** Items under this child in the hierarchy. */
  childCount: number;
}

/**
 * Children of every hierarchy asset, by its tag (upper case), and the parent asset's name by child asset tag
 * (upper case), for the "Sub asset of" note.
 */
export function hierarchySubAssets(): { byTag: Map<string, HierarchySubItem[]>; parentByTag: Map<string, string> } {
  const byTag = new Map<string, HierarchySubItem[]>();
  const parentByTag = new Map<string, string>();
  const visit = (n: HierarchyNode) => {
    if (n.kind === 'asset' && n.tag && n.children.length) {
      byTag.set(
        n.tag.toUpperCase(),
        n.children
          .map((c) => ({
            id: String(c.id),
            name: c.name,
            tag: c.tag,
            kind: c.kind.charAt(0).toUpperCase() + c.kind.slice(1),
            type: c.type,
            status: c.status,
            childCount: c.children.length,
          }))
          .sort((x, y) => x.name.localeCompare(y.name)),
      );
      n.children.forEach((c) => {
        if (c.kind === 'asset' && c.tag) parentByTag.set(c.tag.toUpperCase(), n.name);
      });
    }
    n.children.forEach(visit);
  };
  visit(HIERARCHY_ROOT);
  return { byTag, parentByTag };
}
