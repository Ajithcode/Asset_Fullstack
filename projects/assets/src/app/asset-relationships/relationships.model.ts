import { AssetRelationshipDto, SubAssetDto, subAssetKey } from '../asset-relationship-list/asset-relationship.service';

/**
 * Asset Relationships page model. The API stores one record per main asset with its linked sub assets
 * (GET /api/asset-relationships); the page shows each link as one "source → type → target" row.
 * Only labels, colours and reading rules live here: every row comes from the API.
 */

/** Link statuses the API accepts (AssetRelationshipLinkStatuses). */
export const STATUSES = ['Active', 'Inactive'] as const;
/** Link directions the API accepts (AssetRelationshipDirections); "Child" when empty. */
export const DIRECTIONS = ['Child', 'Parent', 'Sibling'] as const;

/** How an API relationship type reads in both directions, and whether it carries an operational dependency. */
export interface TypeReading {
  /** The API's type name, e.g. "Supporting Asset". */
  code: string;
  /** Forward reading from the main asset: "<main> Has Component <sub>". */
  name: string;
  /** Reverse reading from the sub asset: "<sub> Component Of <main>". */
  inverse: string;
  directional: boolean;
  /**
   * Impact flow for the Impact Analysis tab: 'main' = the sub asset is affected when the main asset stops,
   * 'sub' = the main asset is affected when the sub asset stops, '' = no dependency (not followed).
   */
  dependsOn: 'main' | 'sub' | '';
  color: string;
}

/** Readings for the types GET /api/asset-relationships/types returns today; an unknown type falls back to its own name. */
const READINGS: Record<string, Omit<TypeReading, 'code'>> = {
  'Connected Asset': { name: 'Connected To', inverse: 'Connected To', directional: false, dependsOn: '', color: '#2563eb' },
  'Supporting Asset': { name: 'Supported By', inverse: 'Supports', directional: true, dependsOn: 'sub', color: '#d97706' },
  Component: { name: 'Has Component', inverse: 'Component Of', directional: true, dependsOn: 'main', color: '#dc2626' },
  'Sub Asset': { name: 'Has Sub Asset', inverse: 'Sub Asset Of', directional: true, dependsOn: 'main', color: '#7c3aed' },
  Accessory: { name: 'Has Accessory', inverse: 'Accessory Of', directional: true, dependsOn: 'main', color: '#0891b2' },
  'Parent Asset': { name: 'Has Parent Asset', inverse: 'Parent Asset Of', directional: true, dependsOn: 'sub', color: '#059669' },
};

export function relType(code: string): TypeReading {
  const r = READINGS[code];
  return r ? { code, ...r } : { code, name: code || '—', inverse: code ? `${code} (reverse)` : '—', directional: true, dependsOn: '', color: '#6b7280' };
}

/** One link between a main asset (source) and one of its sub assets (target). */
export interface RelationshipRow {
  /** `<record id>|<sub asset key>`: unique per link. */
  id: string;
  recordId: string;
  subKey: string;
  /** Display code: the main asset tag and the link's position in its record, e.g. "GEN-00045 · 2". */
  code: string;
  /** Main asset: tag (or Asset ID when it has no tag), name, Asset ID, location, category. */
  source: string;
  sourceName: string;
  sourceId: string;
  sourceLocation: string;
  sourceCategory: string;
  /** Sub asset or component: tag (or name / ID), name, Asset ID (null for a component), component ID. */
  target: string;
  targetName: string;
  targetId: string | null;
  componentId: string | null;
  targetLocation: string;
  targetCategory: string;
  type: string;
  direction: string;
  status: string;
  effectiveFrom: string;
  effectiveTo: string;
  description: string;
  reference: string;
  remarks: string;
  createdBy: string;
  createdAt: string;
  modifiedBy: string;
  modifiedAt: string;
  /** The saved link as the API returned it (for read-before-PUT). */
  sub: SubAssetDto;
}

export interface AuditEntry {
  at: string;
  action: 'Created' | 'Modified' | 'Deactivated';
  by: string;
  details: string;
}

/** The API's records as one row per link, newest change first. */
export function toRows(records: AssetRelationshipDto[]): RelationshipRow[] {
  return records.flatMap((rec) => {
    const source = rec.mainAssetTag || rec.mainAssetRegistrationId;
    return (rec.subAssets ?? []).map((s, i): RelationshipRow => {
      const subKey = subAssetKey(s);
      return {
        id: `${rec.id}|${subKey}`,
        recordId: rec.id,
        subKey,
        code: `${source} · ${i + 1}`,
        source,
        sourceName: rec.mainAssetName || source,
        sourceId: rec.mainAssetRegistrationId,
        sourceLocation: rec.mainLocation ?? '',
        sourceCategory: rec.mainCategory ?? '',
        target: s.tag || s.assetRegistrationId || s.name || s.componentId || '',
        targetName: s.name || s.tag || '',
        targetId: s.componentId ? null : s.assetRegistrationId,
        componentId: s.componentId,
        targetLocation: s.location ?? '',
        targetCategory: s.category ?? '',
        type: s.relationshipType,
        direction: s.direction || 'Child',
        status: s.status || 'Active',
        effectiveFrom: (s.since ?? '').slice(0, 10),
        effectiveTo: (s.to ?? '').slice(0, 10),
        description: s.description ?? '',
        reference: s.reference ?? '',
        remarks: s.remarks ?? '',
        createdBy: rec.createdBy ?? '',
        createdAt: rec.createdAt ?? '',
        modifiedBy: rec.updatedBy || rec.createdBy || '',
        modifiedAt: rec.lastUpdated || rec.updatedAt || rec.createdAt || '',
        sub: s,
      };
    });
  });
}

/** What the API records about a link's history: when its main asset's record was created and last changed. */
export function historyOf(r: RelationshipRow): AuditEntry[] {
  const out: AuditEntry[] = [];
  if (r.createdAt) out.push({ at: r.createdAt, action: 'Created', by: r.createdBy || '—', details: `Relationship record for ${r.source} created.` });
  if (r.modifiedAt && r.modifiedAt !== r.createdAt) out.push({ at: r.modifiedAt, action: 'Modified', by: r.modifiedBy || '—', details: `Links of ${r.source} last changed.` });
  return out;
}

/** "<source> <reading> <target>". */
export function sentence(r: RelationshipRow): string {
  return `${r.source} ${relType(r.type).name} ${r.target}`;
}

/** Site / location of a link: its two assets' locations (one when equal). */
export function siteOf(r: RelationshipRow): string {
  return [...new Set([r.sourceLocation, r.targetLocation].filter(Boolean))].join(' / ');
}

export interface ImpactRow {
  tag: string;
  name: string;
  depth: number;
  via: string;
  through: RelationshipRow;
}

/**
 * Assets affected when `tag` stops, following active links whose type carries a dependency (see TypeReading.dependsOn).
 * Breadth first, each asset once at its shortest depth.
 */
export function impactOf(tag: string, rows: RelationshipRow[]): ImpactRow[] {
  const active = rows.filter((r) => r.status === 'Active' && relType(r.type).dependsOn);
  const out: ImpactRow[] = [];
  const seen = new Set([tag]);
  let frontier = [tag];
  for (let depth = 1; frontier.length; depth++) {
    const next: string[] = [];
    for (const from of frontier) {
      for (const r of active) {
        const t = relType(r.type);
        const [up, down, downName] = t.dependsOn === 'main' ? [r.source, r.target, r.targetName] : [r.target, r.source, r.sourceName];
        if (up !== from || seen.has(down)) continue;
        seen.add(down);
        next.push(down);
        out.push({ tag: down, name: downName, depth, via: `${up} ${t.dependsOn === 'main' ? t.name : t.inverse} ${down}`, through: r });
      }
    }
    frontier = next;
  }
  return out;
}
