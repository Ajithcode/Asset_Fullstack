/**
 * Static demo master data shared by every Tracking & IoT page: sites, buildings, floors and the registered assets
 * that devices, tags, sensors, alerts and location events refer to. Ids cross-reference across all demo data files.
 */

import { SAMPLE_ASSETS, SAMPLE_SITES, mockOnly, sampleSite } from 'shared-ui';

export interface DemoSite { id: string; name: string; code: string; country: string; city: string; lat: number; lng: number }
export interface DemoBuilding { id: string; name: string; siteId: string; lat: number; lng: number }
export interface DemoFloor { id: string; name: string; buildingId: string; area: number }
export interface DemoAsset {
  /** Asset service record id. */
  id: string;
  /** Asset registration id, e.g. REG-000101. */
  regId: string;
  /** Asset tag / code printed on the asset, e.g. AST-0012. */
  tag: string;
  name: string;
  category: string;
  type: string;
  status: string;
  siteId: string;
  buildingId: string;
  floorId: string;
  zone: string;
}

/** Old demo keys that other data files may still use, mapped to the shared sample dataset (lookups below accept both). */
const LEGACY_SITE: Record<string, string> = {
  'SITE-CHN-01': 'site-01', 'SITE-PUN-01': 'site-01', 'SITE-BLR-01': 'site-02', 'SITE-HYD-01': 'site-02', 'SITE-DXB-01': 'site-02',
};
/** Legacy registration number (REG-000nnn) -> AST tag in the sample register. */
export const LEGACY_REG_TO_TAG: Record<string, string> = {
  'REG-000101': 'AST-0012', 'REG-000102': 'AST-0013', 'REG-000103': 'AST-0004', 'REG-000104': 'AST-0025', 'REG-000105': 'AST-0001', 'REG-000106': 'AST-0006',
  'REG-000107': 'AST-0007', 'REG-000108': 'AST-0005', 'REG-000201': 'AST-0031', 'REG-000202': 'AST-0034', 'REG-000203': 'AST-0032', 'REG-000204': 'AST-0033',
  'REG-000205': 'AST-0046', 'REG-000206': 'AST-0048', 'REG-000301': 'AST-0002', 'REG-000302': 'AST-0003', 'REG-000303': 'AST-0011', 'REG-000304': 'AST-0017',
  'REG-000305': 'AST-0018', 'REG-000401': 'AST-0009', 'REG-000402': 'AST-0010', 'REG-000403': 'AST-0039', 'REG-000404': 'AST-0048', 'REG-000405': 'AST-0035',
  'REG-000501': 'AST-0040', 'REG-000502': 'AST-0008', 'REG-000503': 'AST-0044',
};

export const DEMO_SITES: DemoSite[] = mockOnly(
  () => SAMPLE_SITES.map((s) => ({ id: s.id, name: s.name, code: s.code, country: s.country, city: s.city, lat: s.lat, lng: s.lng })),
  [],
);

export const DEMO_BUILDINGS: DemoBuilding[] = mockOnly(
  () => SAMPLE_SITES.map((s) => ({ id: `bld-${s.code.toLowerCase()}`, name: s.building, siteId: s.id, lat: s.lat + 0.0004, lng: s.lng - 0.0004 })),
  [],
);

export const DEMO_FLOORS: DemoFloor[] = mockOnly(
  () => SAMPLE_SITES.map((s) => ({ id: `flr-${s.code.toLowerCase()}`, name: 'Ground Floor', buildingId: `bld-${s.code.toLowerCase()}`, area: 6000 })),
  [],
);

const STATUS_OF: Record<string, string> = { 'Under Maintenance': 'Under Maintenance', 'In Repair': 'Under Maintenance', 'Disposed': 'Retired' };

/** Registered assets that carry an IoT tag (25) plus the equipment that has IoT sensors on it. */
export const DEMO_ASSETS: DemoAsset[] = mockOnly(() => {
  const sensored = new Set(Object.values(LEGACY_REG_TO_TAG));
  return SAMPLE_ASSETS.filter((a) => a.device || sensored.has(a.tag)).map((a) => ({
    id: `66f1a0c4e2b9d1${String(a.id).padStart(10, '0')}`,
    regId: a.registrationId,
    tag: a.tag,
    name: a.name,
    category: a.category,
    type: a.type,
    status: STATUS_OF[a.status] ?? 'In Use',
    siteId: a.siteId,
    buildingId: `bld-${sampleSite(a.siteId).code.toLowerCase()}`,
    floorId: `flr-${sampleSite(a.siteId).code.toLowerCase()}`,
    zone: a.zone,
  }));
}, []);

export function siteById(id: string | null | undefined): DemoSite | undefined {
  const key = (id && LEGACY_SITE[id]) || id;
  return DEMO_SITES.find((s) => s.id === key);
}

export function siteByName(name: string | null | undefined): DemoSite | undefined {
  const n = (name ?? '').trim().toLowerCase();
  return DEMO_SITES.find((s) => s.name.toLowerCase() === n);
}

export function buildingById(id: string | null | undefined): DemoBuilding | undefined {
  return DEMO_BUILDINGS.find((b) => b.id === id);
}

export function floorById(id: string | null | undefined): DemoFloor | undefined {
  return DEMO_FLOORS.find((f) => f.id === id);
}

/** An asset by registration id, asset tag or record id. */
export function assetByRef(ref: string | null | undefined): DemoAsset | undefined {
  let r = (ref ?? '').trim().toLowerCase();
  if (!r) return undefined;
  const legacy = LEGACY_REG_TO_TAG[(ref ?? '').trim().toUpperCase()];
  if (legacy) r = legacy.toLowerCase();
  return DEMO_ASSETS.find((a) => a.regId.toLowerCase() === r || a.tag.toLowerCase() === r || a.id === r);
}

/** "Site › Building › Floor › Zone" of an asset. */
export function assetLocation(a: DemoAsset): string {
  const b = buildingById(a.buildingId);
  return [siteById(a.siteId)?.name, b?.name, floorById(a.floorId)?.name, a.zone].filter(Boolean).join(' › ');
}
