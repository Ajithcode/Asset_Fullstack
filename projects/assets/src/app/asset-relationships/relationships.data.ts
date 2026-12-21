import { ASSET_RECORDS, AssetRecord, SAMPLE_ASSETS, SAMPLE_PEOPLE, SAMPLE_SITES, TODAY, findAsset, mockOnly, sampleDay, toIsoDate } from 'shared-ui';

/**
 * Asset Relationships: operational, functional and dependency connections between registered assets
 * (Generator → Supplies Power To → UPS). Parent-child structure stays in Asset Hierarchy and parts in Asset
 * Components; relationships only reference registered assets.
 *
 * DEMO MODE: relationship types and records are kept in memory until the relationships API is available.
 */

// ===== Relationship Type Master (Administration › Master Data Management) =====

export interface RelationshipType {
  code: string;
  name: string;
  /** Label read from the target's side, e.g. "Receives Power From". Same as the name for bidirectional types. */
  inverse: string;
  directional: boolean;
  /** Allowed source / target asset types; empty = any registered asset. */
  sourceTypes: string[];
  targetTypes: string[];
  /** Source and target must be the same asset type (e.g. a backup generator for a generator). */
  sameType?: boolean;
  cyclesAllowed: boolean;
  /** Considered by impact analysis: a failure of the source affects the target (Depends On: the other way round). */
  impact: boolean;
  /** Dependency Type (hard / soft / redundant) is asked for this type. */
  dependency: boolean;
  example: string;
}

const POWER = ['Generator', 'UPS', 'Transformer', 'Solar Panel'];
const COOLING = ['Chiller', 'AHU', 'Air Conditioner'];

/** The relationship types of the owner review (4.9), in that order. */
export const RELATIONSHIP_TYPES: RelationshipType[] = [
  { code: 'SUPPLIES_POWER', name: 'Supplies Power To', inverse: 'Receives Power From', directional: true, sourceTypes: POWER, targetTypes: [], cyclesAllowed: false, impact: true, dependency: true, example: 'Generator → UPS' },
  { code: 'BACKUP_FOR', name: 'Backup For', inverse: 'Backed Up By', directional: true, sourceTypes: [], targetTypes: [], sameType: true, cyclesAllowed: false, impact: false, dependency: true, example: 'Generator B → Generator A' },
  { code: 'DEPENDS_ON', name: 'Depends On', inverse: 'Required By', directional: true, sourceTypes: [], targetTypes: [], cyclesAllowed: false, impact: true, dependency: true, example: 'Server → UPS' },
  { code: 'CONNECTED_TO', name: 'Connected To', inverse: 'Connected To', directional: false, sourceTypes: [], targetTypes: [], cyclesAllowed: true, impact: false, dependency: false, example: 'Network Switch ↔ Server' },
  { code: 'CONTROLS', name: 'Controls', inverse: 'Controlled By', directional: true, sourceTypes: [], targetTypes: [], cyclesAllowed: false, impact: true, dependency: true, example: 'Controller → Motor' },
  { code: 'MONITORS', name: 'Monitors', inverse: 'Monitored By', directional: true, sourceTypes: [], targetTypes: [], cyclesAllowed: true, impact: false, dependency: false, example: 'Sensor → Equipment' },
  { code: 'SUPPLIES_MATERIAL', name: 'Supplies Material To', inverse: 'Receives Material From', directional: true, sourceTypes: [], targetTypes: [], cyclesAllowed: false, impact: true, dependency: true, example: 'Chiller → AHU (chilled water)' },
  { code: 'COMMUNICATES_WITH', name: 'Communicates With', inverse: 'Communicates With', directional: false, sourceTypes: [], targetTypes: [], cyclesAllowed: true, impact: false, dependency: false, example: 'PLC ↔ SCADA Server' },
  { code: 'COOLS', name: 'Cools', inverse: 'Cooled By', directional: true, sourceTypes: COOLING, targetTypes: [], cyclesAllowed: false, impact: true, dependency: true, example: 'Chiller → Server Room Equipment' },
];

export function relType(code: string): RelationshipType {
  return RELATIONSHIP_TYPES.find((t) => t.code === code) ?? RELATIONSHIP_TYPES[0];
}

// ===== Records =====

export type RelStatus = 'Active' | 'Inactive' | 'Pending';
export type Criticality = 'Critical' | 'High' | 'Medium' | 'Low';
export type DependencyType = 'Hard Dependency' | 'Soft Dependency' | 'Redundant / Backup Dependency' | '';

export const STATUSES: RelStatus[] = ['Active', 'Inactive', 'Pending'];
export const CRITICALITIES: Criticality[] = ['Critical', 'High', 'Medium', 'Low'];
export const DEPENDENCY_TYPES: Exclude<DependencyType, ''>[] = ['Hard Dependency', 'Soft Dependency', 'Redundant / Backup Dependency'];
export const DEPARTMENTS = ['Facilities', 'Engineering', 'IT', 'Operations', 'Safety', 'Security', 'Logistics', 'Maintenance'];
export const OWNERS: string[] = mockOnly(() => SAMPLE_PEOPLE.map((p) => p.name), [] as string[]);
export const CURRENT_USER = 'Demo Admin';

export interface AuditEntry {
  /** yyyy-mm-ddTHH:mm */
  at: string;
  by: string;
  action: 'Created' | 'Modified' | 'Activated' | 'Deactivated' | 'Imported';
  details: string;
}

export interface Relationship {
  id: number;
  /** REL-000001 */
  code: string;
  source: string;
  type: string;
  target: string;
  description: string;
  status: RelStatus;
  criticality: Criticality | '';
  dependency: DependencyType;
  impactNote: string;
  /** yyyy-mm-dd */
  effectiveFrom: string;
  effectiveTo: string;
  department: string;
  owner: string;
  documents: string[];
  drawing: string;
  remarks: string;
  createdBy: string;
  createdAt: string;
  modifiedBy: string;
  modifiedAt: string;
  history: AuditEntry[];
}

type Seed = [string, string, string, RelStatus, Criticality, DependencyType, string, string, string, string];

/** Tag of the n-th asset of a sample type at a sample site (0 = Riverside Plant, 1 = Central Warehouse, 2 = Tech Park Office). */
const at = (key: string, site: number, n = 0): string =>
  SAMPLE_ASSETS.filter((a) => a.typeKey === key && a.siteId === SAMPLE_SITES[site].id)[n]?.tag ?? '';
const disposed = (n: number): string => SAMPLE_ASSETS.filter((a) => a.status === 'Disposed')[n]?.tag ?? '';
const D = sampleDay;

// source, type, target, status, criticality, dependency, effective from, effective to, department, description
const SEED: Seed[] = mockOnly<Seed[]>(
  () =>
    (
      [
        [at('gen', 0, 0), 'SUPPLIES_POWER', at('ups', 0), 'Active', 'Critical', 'Hard Dependency', D(-1800), '', 'Facilities', 'Standby power to the plant UPS during mains failure.'],
        [at('gen', 0, 1), 'BACKUP_FOR', at('gen', 0, 0), 'Active', 'Critical', 'Redundant / Backup Dependency', D(-60), '', 'Engineering', 'Takes over the plant load if the first generator is unavailable.'],
        [at('trf', 0, 0), 'SUPPLIES_POWER', at('ups', 0), 'Active', 'Critical', 'Hard Dependency', D(-2000), '', 'Engineering', 'Mains supply to the plant UPS.'],
        [at('trf', 0, 1), 'SUPPLIES_POWER', at('chl', 0, 0), 'Active', 'High', 'Hard Dependency', D(-1500), '', 'Engineering', 'Feeds the chiller compressors.'],
        [at('ups', 0), 'SUPPLIES_POWER', at('cdm', 0, 0), 'Active', 'High', 'Hard Dependency', D(-900), '', 'Security', 'Uninterrupted power to the dome cameras.'],
        [at('ups', 0), 'SUPPLIES_POWER', at('fap', 0), 'Active', 'Critical', 'Hard Dependency', D(-1200), '', 'Safety', 'Fire alarm panel battery-backed supply.'],
        [at('ups', 2, 0), 'BACKUP_FOR', at('ups', 2, 1), 'Active', 'High', 'Redundant / Backup Dependency', D(-700), '', 'IT', 'N+1 redundancy for the office server load.'],
        [at('chl', 0, 0), 'COOLS', at('ups', 0), 'Active', 'High', 'Soft Dependency', D(-1100), '', 'Facilities', 'Keeps the UPS room below 25 °C.'],
        [at('chl', 0, 0), 'SUPPLIES_MATERIAL', at('ahu', 0, 0), 'Active', 'Medium', 'Soft Dependency', D(-1600), '', 'Facilities', 'Chilled water supply to the AHU cooling coil.'],
        [at('chl', 0, 1), 'DEPENDS_ON', at('trf', 0, 0), 'Active', 'High', 'Hard Dependency', D(-1600), '', 'Engineering', 'Chiller compressors run on the main transformer feed.'],
        [at('fap', 0), 'CONTROLS', at('fpm', 0, 0), 'Active', 'Critical', 'Hard Dependency', D(-1300), '', 'Safety', 'Alarm panel starts the fire pump on detection.'],
        [at('fap', 0), 'MONITORS', at('ahu', 0, 0), 'Active', 'Medium', '', D(-1300), '', 'Safety', 'Smoke detection in the AHU plant room; shuts the AHU down on alarm.'],
        [at('sol', 0), 'SUPPLIES_POWER', at('trf', 0, 1), 'Active', 'Low', 'Soft Dependency', D(-800), '', 'Engineering', 'Rooftop PV export to the plant transformer.'],
        [at('flt', 0, 0), 'CONNECTED_TO', at('pjk', 0, 0), 'Active', 'Low', '', D(-500), '', 'Logistics', 'Shared charging bay and attachment set.'],
        [at('flt', 1, 0), 'CONNECTED_TO', at('pjk', 1, 0), 'Active', 'Low', '', D(-450), '', 'Logistics', 'Shared charging bay in the warehouse hall.'],
        [at('cdm', 2), 'COMMUNICATES_WITH', at('lap', 2, 0), 'Active', 'Low', '', D(-300), '', 'IT', 'Viewing station for the office cameras.'],
        [at('lap', 2, 1), 'DEPENDS_ON', at('ups', 2, 0), 'Active', 'Medium', 'Soft Dependency', D(-300), '', 'IT', 'Docking station on the protected circuit.'],
        [at('trf', 0, 0), 'CONNECTED_TO', at('trf', 0, 1), 'Active', 'Medium', '', D(-1900), '', 'Engineering', 'Shared 11 kV ring main unit.'],
        [disposed(0), 'CONNECTED_TO', at('flt', 0, 1), 'Inactive', 'Low', '', D(-900), D(-40), 'Logistics', 'Asset disposed; relationship kept for history.'],
        [at('gen', 0, 1), 'SUPPLIES_POWER', at('fpm', 0, 1), 'Pending', 'Critical', 'Hard Dependency', D(14), '', 'Safety', 'Dedicated supply to the second fire pump after commissioning.'],
        [at('ac', 2, 1), 'BACKUP_FOR', at('ac', 2, 0), 'Inactive', 'Low', 'Redundant / Backup Dependency', D(-2000), D(-160), 'Facilities', 'Spare unit moved to storage.'],
      ] as Seed[]
    ).filter((x) => x[0] && x[2]),
  [] as Seed[],
);

const stampOf = (date: string, time = '09:00') => `${date}T${time}`;
const nowStamp = () => {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
};

export const RELATIONSHIPS: Relationship[] = SEED.map(([source, type, target, status, criticality, dependency, from, to, department, description], i) => {
  const owner = OWNERS[i % OWNERS.length] ?? CURRENT_USER;
  const created = stampOf(from);
  const history: AuditEntry[] = [{ at: created, by: owner, action: 'Created', details: `${source} ${relType(type).name} ${target}` }];
  if (status === 'Inactive') history.push({ at: stampOf(to, '16:30'), by: CURRENT_USER, action: 'Deactivated', details: description });
  const last = history[history.length - 1];
  return {
    id: i + 1, code: `REL-${String(i + 1).padStart(6, '0')}`, source, type, target, description, status, criticality, dependency,
    impactNote: relType(type).impact ? `Loss of ${source} affects ${target}.` : '', effectiveFrom: from, effectiveTo: to, department, owner,
    documents: i % 3 === 0 ? ['Single Line Diagram.pdf'] : [], drawing: i % 4 === 0 ? 'SLD-HO-01 rev C' : '', remarks: '',
    createdBy: owner, createdAt: created, modifiedBy: last.by, modifiedAt: last.at, history,
  };
});

export function nextCode(): string {
  return `REL-${String(Math.max(0, ...RELATIONSHIPS.map((r) => r.id)) + 1).padStart(6, '0')}`;
}

// ===== Reading =====

/** "AST-0001 Supplies Power To AST-0011" and, from the target's side, "AST-0011 Receives Power From AST-0001". */
export function sentence(r: Relationship, from: 'source' | 'target' = 'source'): string {
  const t = relType(r.type);
  return from === 'source' ? `${r.source} ${t.name} ${r.target}` : `${r.target} ${t.inverse} ${r.source}`;
}

/** Site of the relationship: the assets' site, or both when they differ. */
export function siteOf(r: { source: string; target: string }): string {
  const a = findAsset(r.source)?.site ?? '';
  const b = findAsset(r.target)?.site ?? '';
  return !a || !b || a === b ? a || b : `${a} / ${b}`;
}

/** Relationships effective today (active and within their dates). */
export function isEffective(r: Relationship): boolean {
  const today = toIsoDate(TODAY);
  return r.status === 'Active' && (!r.effectiveFrom || r.effectiveFrom <= today) && (!r.effectiveTo || r.effectiveTo >= today);
}

// ===== Validation (business rules) =====

export type RelationshipInput = Omit<Relationship, 'id' | 'code' | 'createdBy' | 'createdAt' | 'modifiedBy' | 'modifiedAt' | 'history'>;

function overlaps(a: { effectiveFrom: string; effectiveTo: string }, b: { effectiveFrom: string; effectiveTo: string }): boolean {
  const aFrom = a.effectiveFrom || '0000-01-01';
  const aTo = a.effectiveTo || '9999-12-31';
  const bFrom = b.effectiveFrom || '0000-01-01';
  const bTo = b.effectiveTo || '9999-12-31';
  return aFrom <= bTo && bFrom <= aTo;
}

/** Same source, target and type (either way round for bidirectional types). */
function sameLink(a: { source: string; target: string; type: string }, b: { source: string; target: string; type: string }): boolean {
  if (a.type !== b.type) return false;
  if (a.source === b.source && a.target === b.target) return true;
  return !relType(a.type).directional && a.source === b.target && a.target === b.source;
}

/** True when target already reaches source through active relationships of the same type (a new link would close a loop). */
function closesCycle(input: { source: string; target: string; type: string }, ignoreId: number | null): boolean {
  const seen = new Set<string>();
  const stack = [input.target];
  while (stack.length) {
    const tag = stack.pop()!;
    if (tag === input.source) return true;
    if (seen.has(tag)) continue;
    seen.add(tag);
    for (const r of RELATIONSHIPS) {
      if (r.id !== ignoreId && r.type === input.type && r.status !== 'Inactive' && r.source === tag) stack.push(r.target);
    }
  }
  return false;
}

/** Why the relationship can't be saved, or '' when it is valid. `id` is the record being edited (null: new). */
export function validate(input: RelationshipInput, id: number | null): string {
  const src = findAsset(input.source);
  const tgt = findAsset(input.target);
  const t = relType(input.type);
  if (!src) return 'Choose a registered source asset.';
  if (!input.type) return 'Choose the relationship type.';
  if (!tgt) return 'Choose a registered target asset.';
  if (src.tag === tgt.tag) return 'An asset can\'t have a relationship with itself.';
  if (!input.status) return 'Choose the status.';
  if (t.sourceTypes.length && !t.sourceTypes.includes(src.type)) return `${t.name} can only start from: ${t.sourceTypes.join(', ')} (${src.tag} is a ${src.type}).`;
  if (t.targetTypes.length && !t.targetTypes.includes(tgt.type)) return `${t.name} can only point to: ${t.targetTypes.join(', ')}.`;
  if (t.sameType && src.type !== tgt.type) return `${t.name} needs two assets of the same type (${src.type} / ${tgt.type}).`;
  if (t.impact && !input.criticality) return 'Choose the relationship criticality (needed for dependency types).';
  if (t.dependency && !input.dependency) return 'Choose the dependency type.';
  if (input.effectiveFrom && input.effectiveTo && input.effectiveTo < input.effectiveFrom) return 'Effective To can\'t be before Effective From.';
  for (const r of RELATIONSHIPS) {
    if (r.id === id || !sameLink(r, input)) continue;
    if (r.status !== 'Inactive' && input.status !== 'Inactive') return `${r.code} already links these assets with ${t.name} (${r.status.toLowerCase()}).`;
    if (overlaps(r, input)) return `${r.code} links these assets with ${t.name} for an overlapping period (${r.effectiveFrom || '…'} – ${r.effectiveTo || 'open'}).`;
  }
  if (!t.cyclesAllowed && input.status !== 'Inactive' && closesCycle(input, id)) return `This would create a circular ${t.name} chain (${tgt.tag} already leads back to ${src.tag}).`;
  return '';
}

/** Saves a new or edited relationship with its audit entry; returns the error when it isn't valid. */
export function saveRelationship(input: RelationshipInput, id: number | null, by = CURRENT_USER): { error: string; record?: Relationship } {
  const error = validate(input, id);
  if (error) return { error };
  const at = nowStamp();
  if (id === null) {
    const record: Relationship = {
      ...input, id: Math.max(0, ...RELATIONSHIPS.map((r) => r.id)) + 1, code: nextCode(), createdBy: by, createdAt: at, modifiedBy: by, modifiedAt: at,
      history: [{ at, by, action: 'Created', details: sentence({ ...input } as Relationship) }],
    };
    RELATIONSHIPS.unshift(record);
    return { error: '', record };
  }
  const r = RELATIONSHIPS.find((x) => x.id === id)!;
  const changed = (Object.keys(input) as (keyof RelationshipInput)[]).filter((k) => JSON.stringify(r[k]) !== JSON.stringify(input[k]));
  const statusChange = r.status !== input.status;
  Object.assign(r, input, { modifiedBy: by, modifiedAt: at });
  r.history.push({
    at, by, action: statusChange ? (input.status === 'Active' ? 'Activated' : input.status === 'Inactive' ? 'Deactivated' : 'Modified') : 'Modified',
    details: changed.length ? `Changed: ${changed.join(', ')}` : 'Saved without changes',
  });
  return { error: '', record: r };
}

/** Deactivate (kept for history, never deleted) or activate again after the same checks as a save. */
export function setActive(r: Relationship, active: boolean, by = CURRENT_USER): string {
  const input: RelationshipInput = { ...r, status: active ? 'Active' : 'Inactive', effectiveTo: active ? (r.effectiveTo && r.effectiveTo < toIsoDate(TODAY) ? '' : r.effectiveTo) : r.effectiveTo || toIsoDate(TODAY) };
  return saveRelationship(input, r.id, by).error;
}

// ===== Impact analysis =====

export interface ImpactRow {
  tag: string;
  depth: number;
  /** How it is affected, e.g. "Receives Power From AST-0001". */
  via: string;
  through: Relationship;
  /** Active backups that can take over its supply. */
  backups: string[];
}

/** Assets that may be affected when `tag` is shut down: followed through impact-relevant, effective relationships. */
export function impactOf(tag: string): ImpactRow[] {
  const out: ImpactRow[] = [];
  const seen = new Set<string>([tag]);
  let frontier = [tag];
  for (let depth = 1; frontier.length && depth <= 6; depth++) {
    const next: string[] = [];
    for (const from of frontier) {
      for (const r of RELATIONSHIPS) {
        const t = relType(r.type);
        if (!t.impact || !isEffective(r)) continue;
        // Depends On: the source needs the target, so a target failure affects the source
        const affected = t.code === 'DEPENDS_ON' ? (r.target === from ? r.source : '') : r.source === from ? r.target : '';
        if (!affected || seen.has(affected)) continue;
        seen.add(affected);
        next.push(affected);
        out.push({
          tag: affected, depth, through: r, via: t.code === 'DEPENDS_ON' ? `${t.name} ${from}` : `${t.inverse} ${from}`,
          backups: RELATIONSHIPS.filter((b) => b.type === 'BACKUP_FOR' && isEffective(b) && (b.target === from || b.target === affected) && b.source !== tag).map((b) => b.source),
        });
      }
    }
    frontier = next;
  }
  // A backup that is itself affected can't take over
  for (const row of out) row.backups = row.backups.filter((b) => !seen.has(b));
  return out;
}

// ===== Data sources (review common rules) =====

export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string; hint: string }[] = [
  { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured manually on this screen' },
  { code: 'LM', label: 'Linked Master', hint: 'Selected from another module’s master (read-only here)' },
  { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated by the system' },
  { code: 'FD', label: 'Field Device', hint: 'RFID / BLE / GPS / sensors / PLC' },
  { code: 'EXT', label: 'External Integration', hint: 'ERP / HRMS / MES / BMS' },
];

// ===== Redundancy groups (derived from Backup For) =====

export interface RedundancyMember {
  tag: string;
  role: 'Primary' | 'Backup';
  /** Relationship that makes it a backup (none for the primary). */
  via: Relationship | null;
}

export interface RedundancyGroup {
  name: string;
  primary: string;
  members: RedundancyMember[];
  /** "N+1", "N+2" … from the number of backups */
  configuration: string;
  /** Protected: at least one available backup; Degraded: a member is unavailable; Not protected: no available backup. */
  state: 'Protected' | 'Degraded' | 'Not protected';
  note: string;
}

const GROUP_NAMES: Record<string, string> = {
  [at('gen', 0, 0)]: 'Plant Standby Power',
  [at('ups', 2, 1)]: 'Office Server UPS',
  [at('ac', 2, 0)]: 'Office Cooling',
};

/** Asset statuses that make a member unavailable to take over. */
const UNAVAILABLE = ['In Repair', 'Under Maintenance', 'Disposed', 'In Storage'];

/** One group per protected asset: the asset plus every non-inactive Backup For pointing at it. */
export function redundancyGroups(): RedundancyGroup[] {
  const byPrimary = new Map<string, Relationship[]>();
  for (const r of RELATIONSHIPS) {
    if (r.type !== 'BACKUP_FOR' || r.status === 'Inactive') continue;
    byPrimary.set(r.target, [...(byPrimary.get(r.target) ?? []), r]);
  }
  return [...byPrimary.entries()].map(([primary, links]) => {
    const members: RedundancyMember[] = [{ tag: primary, role: 'Primary', via: null }, ...links.map((r) => ({ tag: r.source, role: 'Backup' as const, via: r }))];
    const available = links.filter((r) => isEffective(r) && !UNAVAILABLE.includes(findAsset(r.source)?.status ?? ''));
    const anyDown = members.some((m) => UNAVAILABLE.includes(findAsset(m.tag)?.status ?? '')) || links.some((r) => !isEffective(r));
    const state: RedundancyGroup['state'] = !available.length ? 'Not protected' : anyDown ? 'Degraded' : 'Protected';
    const note = !available.length
      ? 'No backup can take over right now (pending, out of dates or unavailable).'
      : `${available.length} of ${links.length} backup${links.length === 1 ? '' : 's'} available to take over ${primary}.`;
    return { name: GROUP_NAMES[primary] ?? `${primary} Redundancy`, primary, members, configuration: `N+${links.length}`, state, note };
  });
}

/** Redundancy group an asset belongs to, if any. */
export function groupOf(tag: string): RedundancyGroup | null {
  return redundancyGroups().find((g) => g.members.some((m) => m.tag === tag)) ?? null;
}

// ===== Confirmed failures (owned by Maintenance / Tracking & IoT; read-only here) =====

export interface FailureEvent {
  id: string;
  tag: string;
  /** yyyy-mm-ddTHH:mm */
  reportedAt: string;
  ownerModule: 'Maintenance' | 'Tracking & IoT';
  source: DataSource;
  reference: string;
  description: string;
}

export const CONFIRMED_FAILURES: FailureEvent[] = [
  {
    id: 'FL-2026-0112', tag: 'AST-0010', reportedAt: '2026-12-08T06:40', ownerModule: 'Maintenance', source: 'LM', reference: 'WO-2026-0471',
    description: 'On-load tap changer failure confirmed by inspection; transformer is In Repair.',
  },
  {
    id: 'FL-2026-0109', tag: 'AST-0007', reportedAt: '2026-12-02T11:15', ownerModule: 'Tracking & IoT', source: 'FD', reference: 'ALM-AHU118-2231',
    description: 'Supply fan motor over-current trip (BMS alarm), confirmed by technician; AHU Under Maintenance.',
  },
];

export function failureOf(tag: string): FailureEvent | null {
  return CONFIRMED_FAILURES.find((f) => f.tag === tag) ?? null;
}

export function assetLabel(tag: string): string {
  const a = findAsset(tag);
  return a ? `${a.tag} · ${a.name}` : tag;
}

export const REGISTER: AssetRecord[] = ASSET_RECORDS;
