import { ASSET_RECORDS, AssetRecord, SAMPLE_ASSETS, TODAY, assetCondition } from 'shared-ui';
import { addDays, fmt, rng } from '../../shared/asset-quick-panel/asset-360.data';
import type { Asset360Page, Tone } from './asset-360-page.data';

/*
 * Asset 360° Details - data for the tabs added in the owner review (Specifications, Hierarchy & Components,
 * Relationships, Health & Criticality) plus the parts added to existing tabs: the 8 separate state dimensions,
 * Internal Asset ID (UUID) vs Asset Tag, owner module + data source of every consolidated field,
 * assignment roles, tag associations, meters and images. Sample values, the same for the same asset.
 */

/** Data source codes shown as small tags: FE Frontend Input, LM Linked Master, BE Backend Processing, FD Field Device, EXT External Integration */
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string }[] = [
  { code: 'FE', label: 'Frontend Input (manual / configured)' },
  { code: 'LM', label: 'Linked Master (from another module)' },
  { code: 'BE', label: 'Backend Processing (calculated)' },
  { code: 'FD', label: 'Field Device (RFID / BLE / GPS / sensors)' },
  { code: 'EXT', label: 'External Integration (ERP / HRMS / BMS)' }
];

/* ===== Single source of truth: model master + classification ===== */

/** Model Master overrides, so every screen shows one model per asset (review §11) */
const MODEL_MASTER: Record<string, string> = {};

/** Tag of the n-th sample asset of a type (gen, chl, ups …); the first generator is the fully worked showcase asset. */
const tagAt = (typeKey: string, n = 0): string => SAMPLE_ASSETS.filter((a) => a.typeKey === typeKey)[n]?.tag ?? '';
const SHOWCASE = tagAt('gen');

/** Category (top level) above each subcategory held on the asset record */
const PARENT_CATEGORY: Record<string, string> = {
  'Power Generation': 'Machinery & Equipment',
  'Material Handling': 'Machinery & Equipment',
  'Renewable Energy': 'Machinery & Equipment',
  HVAC: 'Building Services',
  Electrical: 'Electrical Equipment',
  'IT Equipment': 'IT & Communication',
  Security: 'Safety & Security',
  'Safety & Security': 'Fire & Life Safety'
};

/** Applies the Model Master to the asset record so all tabs use the same model. */
export function normalizeAsset(asset: AssetRecord): AssetRecord {
  const model = MODEL_MASTER[asset.tag];
  return model ? { ...asset, model } : asset;
}

/** Category → Subcategory → Asset Type */
export function categoryPath(asset: AssetRecord): string[] {
  return [PARENT_CATEGORY[asset.category] ?? asset.category, asset.category, asset.type];
}

/** Permanent internal asset_id (UUID v4 format), separate from the visible Asset Tag */
export function assetUuid(tag: string): string {
  const r = rng(tag + ':uuid');
  const hex = (n: number) => Array.from({ length: n }, () => r(0, 15).toString(16)).join('');
  return `${hex(8)}-${hex(4)}-4${hex(3)}-${(8 + r(0, 3)).toString(16)}${hex(3)}-${hex(12)}`;
}

/* ===== Shared value maps ===== */

export function lifecycleStage(asset: AssetRecord): string {
  return asset.status === 'Disposed' ? 'Disposed' : asset.status === 'In Storage' ? 'Installed' : 'In Service';
}

export function operationalStatus(asset: AssetRecord): string {
  switch (asset.status) {
    case 'Under Maintenance':
    case 'In Repair':
      return asset.status;
    case 'Disposed':
      return 'Out of Service';
    case 'In Storage':
      return 'Standby';
    default:
      return 'Active';
  }
}

function toneOf(value: string): Tone {
  if (['Active', 'In Service', 'Excellent', 'Good', 'Online', 'Verified', 'Assigned', 'Low', 'Fresh', 'Approved', 'Matched'].includes(value)) return 'green';
  if (['Standby', 'Installed', 'Procured', 'Checked Out', 'In Transit', 'Available'].includes(value)) return 'blue';
  if (['Under Maintenance', 'Fair', 'Stale', 'Medium', 'Unverified', 'Pending Approval', 'Not Assessed', 'Incomplete', 'Mismatch'].includes(value)) return 'amber';
  if (['Not Tracked', 'Retired', 'Disposed'].includes(value)) return 'grey';
  return 'red';
}

/* ===== Overview: 8 state dimensions ===== */

export interface StateDim {
  label: string;
  value: string;
  tone: Tone;
  /** Authoritative owner module */
  owner: string;
  source: DataSource;
  /** Allowed values of this dimension */
  values: string[];
}

/** Field shown read-only on the Overview with the module that owns it */
export interface OwnedField {
  label: string;
  value: string;
  owner: string;
  source: DataSource;
  /** Editable on this asset (owned by Asset Master) */
  editable?: boolean;
  tone?: Tone;
  mono?: boolean;
}

/* ===== Specifications ===== */

export interface SpecRow {
  group: string;
  label: string;
  value: string;
  /** true = inherited from the model, false = set on this asset */
  inherited: boolean;
}

/* ===== Hierarchy & Components ===== */

export interface HierNode {
  tag: string;
  name: string;
  level: string;
  current?: boolean;
}

export interface ComponentRow {
  id: string;
  name: string;
  partNo: string;
  serial: string;
  installed: string;
  condition: string;
  tone: Tone;
}

export interface SpareRow {
  name: string;
  partNo: string;
  onHand: number;
  min: number;
  store: string;
  tone: Tone;
}

/* ===== Relationships ===== */

export interface RelationRow {
  source: string;
  sourceName: string;
  type: string;
  target: string;
  targetName: string;
  direction: 'Outgoing' | 'Incoming';
  impact: 'High' | 'Medium' | 'Low';
  note: string;
}

/* ===== Health & Criticality ===== */

export interface HealthInput {
  label: string;
  weight: number;
  score: number | null;
  owner: string;
  source: DataSource;
  updated: string;
  freshness: 'Fresh' | 'Stale' | 'Missing';
  color: string;
  /** Points added to the score (weight re-based on the available inputs); null when the input is missing */
  contribution: number | null;
}

export interface CriteriaRow {
  label: string;
  weight: number;
  /** 1 - 5 */
  rating: number;
  /** Weight × rating / 5, in % points */
  points: number;
}

/* ===== Assignment, tracking, meters, images ===== */

export interface RoleRow {
  role: string;
  value: string;
  detail: string;
  owner: string;
  source: DataSource;
}

export interface IdentifierRow {
  type: string;
  value: string;
  status: string;
  tone: Tone;
  linked: string;
  owner: string;
}

export interface TagEventRow {
  date: string;
  event: string;
  identifier: string;
  by: string;
}

export interface MeterRow {
  name: string;
  reading: string;
  last: string;
  source: DataSource;
  trigger: string;
}

export interface ImageRow {
  title: string;
  kind: string;
  date: string;
  by: string;
  primary: boolean;
}

export interface Asset360Extra {
  uuid: string;
  categoryPath: string[];
  states: StateDim[];
  owned: OwnedField[];
  model: { name: string; manufacturer: string; version: string; released: string; type: string; templates: string[]; usefulLife: string };
  specs: SpecRow[];
  overrides: number;
  path: HierNode[];
  children: HierNode[];
  components: ComponentRow[];
  spares: SpareRow[];
  relations: RelationRow[];
  health: {
    score: number | null;
    status: string;
    statusTone: Tone;
    grade: string;
    calculated: string;
    assessed: string;
    next: string;
    coverage: number;
    confidence: string;
    method: string;
    trend: number[];
    inputs: HealthInput[];
  };
  criticality: {
    score: number;
    level: string;
    tone: Tone;
    assessor: string;
    assessed: string;
    nextReview: string;
    approval: string;
    approvalTone: Tone;
    criteria: CriteriaRow[];
    influences: { label: string; value: string }[];
  };
  roles: RoleRow[];
  identifiers: IdentifierRow[];
  tagEvents: TagEventRow[];
  placement: { assigned: string; observed: string; match: string; matchTone: Tone; lastSeen: string; rule: string };
  meters: MeterRow[];
  images: ImageRow[];
}

/** The five health inputs and weights (Health Score Configuration). Weighted average equals the header health score. */
export function healthInputs(asset: AssetRecord, health: number, hasIot: boolean): HealthInput[] {
  const disposed = asset.status === 'Disposed';
  const sensors = hasIot && !disposed;
  // Offsets chosen so the weighted average of the inputs reconciles with the health score
  const off = sensors ? [2, -5, 3, 1, -2] : [2, -5, 4, 0, -2];
  const clamp = (v: number) => Math.max(0, Math.min(100, v));
  const today = fmt(TODAY);
  const list: Omit<HealthInput, 'contribution'>[] = [
    { label: 'Physical Condition', weight: 25, score: clamp(health + off[0]), owner: 'Condition Service / Inspection', source: 'FE', updated: fmt(addDays(TODAY, -21)), freshness: 'Fresh', color: '#22c55e' },
    { label: 'Maintenance Compliance', weight: 20, score: clamp(health + off[1]), owner: 'Maintenance', source: 'BE', updated: today, freshness: 'Fresh', color: '#f59e0b' },
    { label: 'Reliability & Failure History', weight: 20, score: clamp(health + off[2]), owner: 'Maintenance', source: 'BE', updated: today, freshness: 'Fresh', color: '#8b5cf6' },
    {
      label: 'Sensor Condition',
      weight: 20,
      score: sensors ? clamp(health + off[3]) : null,
      owner: 'Tracking & IoT',
      source: 'FD',
      updated: sensors ? today : '-',
      freshness: sensors ? 'Fresh' : 'Missing',
      color: '#2563eb'
    },
    { label: 'Age & Useful Life', weight: 15, score: clamp(health + off[4]), owner: 'Asset Lifecycle', source: 'BE', updated: today, freshness: 'Fresh', color: '#64748b' }
  ];
  const covered = list.reduce((s, i) => s + (i.score === null ? 0 : i.weight), 0) || 1;
  return list.map((i) => ({ ...i, contribution: i.score === null ? null : Math.round((i.score * i.weight * 10) / covered) / 10 }));
}

function kvaOf(asset: AssetRecord): number {
  const m = /(\d+)\s*kVA/i.exec(asset.name);
  return m ? Number(m[1]) : 250;
}

function specsFor(asset: AssetRecord): [string, string, string][] {
  switch (asset.type) {
    case 'Generator': {
      const kva = kvaOf(asset);
      const diesel = /diesel/i.test(asset.name);
      return [
        ['Rating', 'Prime Power', `${kva} kVA / ${Math.round(kva * 0.8)} kW`],
        ['Rating', 'Standby Power', `${Math.round(kva * 1.1)} kVA`],
        ['Rating', 'Power Factor', '0.8 lagging'],
        ['Electrical', 'Voltage', '400 / 230 V'],
        ['Electrical', 'Frequency / Phase', '50 Hz / 3-phase'],
        ['Engine', 'Engine Model', diesel ? `${asset.manufacturer} C9.3` : `${asset.manufacturer} QSK19G`],
        ['Engine', 'Fuel', diesel ? 'Diesel' : 'Natural Gas'],
        ['Engine', 'Speed', '1,500 rpm'],
        ['Engine', 'Fuel Consumption (100% load)', diesel ? `${Math.round(kva * 0.22)} L/h` : `${Math.round(kva * 0.3)} m³/h`],
        ['Physical', 'Fuel Tank Capacity', diesel ? `${Math.round(kva * 1.9)} L` : 'Mains gas supply'],
        ['Physical', 'Dimensions (L × W × H)', '3,650 × 1,450 × 2,100 mm'],
        ['Physical', 'Dry Weight', `${(kva * 11.4).toLocaleString('en-US')} kg`],
        ['Physical', 'Enclosure', 'Sound attenuated, IP23'],
        ['Compliance', 'Noise Level', '75 dB(A) @ 7 m'],
        ['Compliance', 'Emission Standard', 'EU Stage IIIA']
      ];
    }
    case 'Chiller':
    case 'AHU':
    case 'Air Conditioner':
      return [
        ['Rating', 'Cooling Capacity', asset.type === 'Chiller' ? '350 TR' : asset.type === 'AHU' ? '25,000 CFM' : /(\d+)\s*Ton/i.exec(asset.name)?.[0] ?? '5 Ton'],
        ['Rating', 'Refrigerant', 'R-410A'],
        ['Electrical', 'Power Supply', '400 V / 3-phase / 50 Hz'],
        ['Electrical', 'Rated Input Power', asset.type === 'Chiller' ? '245 kW' : '6.2 kW'],
        ['Performance', 'EER / COP', '3.4 / 3.8'],
        ['Physical', 'Operating Weight', asset.type === 'Chiller' ? '7,900 kg' : '210 kg'],
        ['Compliance', 'Noise Level', '68 dB(A)']
      ];
    case 'UPS':
    case 'Transformer':
      return [
        ['Rating', 'Rated Capacity', /(\d+\s*(kVA|MVA))/i.exec(asset.name)?.[1] ?? '100 kVA'],
        ['Electrical', 'Input Voltage', asset.type === 'Transformer' ? '11 kV' : '400 V'],
        ['Electrical', 'Output Voltage', '400 / 230 V'],
        ['Electrical', 'Frequency', '50 Hz'],
        ['Performance', 'Efficiency', asset.type === 'Transformer' ? '98.9%' : '96.0% (online mode)'],
        [asset.type === 'UPS' ? 'Battery' : 'Physical', asset.type === 'UPS' ? 'Autonomy at Full Load' : 'Cooling', asset.type === 'UPS' ? '15 min' : 'ONAN'],
        ['Physical', 'Weight', asset.type === 'Transformer' ? '3,200 kg' : '640 kg']
      ];
    default:
      return [
        ['Rating', 'Rated Capacity', asset.name.replace(/^.*-\s*/, '')],
        ['Electrical', 'Power Supply', asset.type === 'Laptop' ? '19.5 V DC adaptor' : '230 V / 50 Hz'],
        ['Physical', 'Weight', asset.type === 'Laptop' ? '1.4 kg' : asset.type === 'Forklift' ? '3,450 kg' : '25 kg'],
        ['Physical', 'Ingress Protection', asset.type === 'Laptop' ? '-' : 'IP54'],
        ['Compliance', 'Certification', 'CE / UL']
      ];
  }
}

function componentsFor(asset: AssetRecord): [string, string][] {
  if (asset.type === 'Generator') {
    return [
      ['Diesel Engine', `${asset.manufacturer} C9.3`],
      ['Alternator', 'Leroy-Somer LSA 46.3'],
      ['Control Panel', 'Cat EMCP 4.2B'],
      ['Radiator & Cooling Fan', 'RAD-250-01'],
      ['Starter Battery Set (2 × 12 V)', 'BAT-12V-200AH'],
      ['Battery Charger', 'CHG-24V-10A']
    ];
  }
  if (asset.type === 'Chiller' || asset.type === 'AHU' || asset.type === 'Air Conditioner') {
    return [['Compressor', 'CMP-SC-350'], ['Condenser Fan Motor', 'MTR-FAN-7K5'], ['Evaporator Coil', 'EVP-CU-01'], ['Controller', 'CTRL-MicroTech']];
  }
  return [['Main Unit', `${asset.model}-MU`], ['Control Board', 'PCB-CTRL-02'], ['Power Supply Module', 'PSU-230-01']];
}

function sparesFor(asset: AssetRecord): [string, string, number, number][] {
  if (asset.type === 'Generator') {
    return [
      ['Oil Filter', '1R-0749', 6, 4],
      ['Fuel Filter', '1R-0751', 3, 4],
      ['Air Filter Element', '6I-2501', 2, 2],
      ['Fan Belt', '9N-3765', 1, 2],
      ['Engine Coolant 20 L', 'ELC-20L', 8, 4],
      ['Starter Battery 12 V', 'BAT-12V-200AH', 2, 2]
    ];
  }
  return [
    ['Filter Set', 'FLT-STD-01', 5, 3],
    ['Fuse Kit', 'FUS-KIT-10', 2, 2],
    ['Control Relay', 'RLY-24V-01', 1, 2]
  ];
}

function relationsFor(asset: AssetRecord): RelationRow[] {
  const out = (type: string, target: string, targetName: string, impact: RelationRow['impact'], note: string): RelationRow => ({
    source: asset.tag, sourceName: asset.name, type, target, targetName, direction: 'Outgoing', impact, note
  });
  const inc = (source: string, sourceName: string, type: string, impact: RelationRow['impact'], note: string): RelationRow => ({
    source, sourceName, type, target: asset.tag, targetName: asset.name, direction: 'Incoming', impact, note
  });
  if (asset.tag === SHOWCASE) {
    return [
      out('Supplies power to', tagAt('fpm'), 'Fire Pump', 'High', 'Life-safety load: fire pump has no other backup supply'),
      out('Supplies power to', tagAt('ups'), 'UPS 100 kVA', 'Medium', 'UPS rides through on battery for 15 min, then needs the generator'),
      out('Supplies power to', tagAt('chl'), 'HVAC Chiller', 'Low', 'Non-essential load, shed first on overload'),
      inc(tagAt('trf'), 'Transformer 1 MVA', 'Backed up by', 'High', 'The plant loses essential power if both fail'),
      out('Depends on', 'TNK-00009', 'Bulk Diesel Tank 5,000 L', 'High', 'Fuel supply; low level stops the generator'),
      inc('ATS-00012', 'Auto Transfer Switch', 'Starts / transfers', 'High', 'Starts the generator on mains failure')
    ];
  }
  const peers = ASSET_RECORDS.filter((a) => a.site === asset.site && a.tag !== asset.tag).slice(0, 3);
  const types = ['Serves', 'Depends on', 'Shares space with'];
  const impacts: RelationRow['impact'][] = [asset.criticality === 'Critical' || asset.criticality === 'High' ? 'High' : 'Medium', 'Medium', 'Low'];
  return peers.map((p, i) =>
    i === 1
      ? inc(p.tag, p.name, 'Supplies / serves', impacts[i], `${asset.name} stops if ${p.name} fails`)
      : out(types[i], p.tag, p.name, impacts[i], i === 0 ? `Outage of ${asset.tag} affects ${p.name}` : 'No functional impact; same room')
  );
}

export function buildAsset360Extra(page: Asset360Page): Asset360Extra {
  const asset = page.asset;
  const r = rng(asset.tag + ':extra');
  const disposed = asset.status === 'Disposed';
  const hasIot = page.iot.length > 0 || !['Laptop', 'Solar Panel'].includes(asset.type);
  const condition = assetCondition(asset);
  const uuid = assetUuid(asset.tag);
  const path = categoryPath(asset);

  /* --- States (never combined) --- */
  const life = lifecycleStage(asset);
  const op = operationalStatus(asset);
  const custody = disposed ? 'Available' : asset.status === 'Checked Out' ? 'Checked Out' : asset.status === 'In Storage' ? 'Available' : 'Assigned';
  const tracking = page.online ? 'Online' : !hasIot ? 'Not Tracked' : disposed ? 'Offline' : 'Stale';
  const verification = disposed ? 'Verified' : asset.status === 'In Repair' ? 'Unverified' : asset.status === 'Checked Out' ? 'Discrepancy' : 'Verified';
  const inputs = healthInputs(asset, page.health, page.iot.length > 0);
  const coverage = inputs.filter((i) => i.score !== null).reduce((s, i) => s + i.weight, 0);
  const healthText = disposed ? 'Not Assessed' : `${page.health} / 100`;
  const states: StateDim[] = [
    { label: 'Lifecycle Stage', value: life, tone: toneOf(life), owner: 'Asset Lifecycle', source: 'BE', values: ['Procured', 'Installed', 'In Service', 'Retired', 'Disposed'] },
    { label: 'Operational Status', value: op, tone: toneOf(op), owner: 'Status & Condition', source: 'FE', values: ['Active', 'Standby', 'Under Maintenance', 'In Repair', 'Out of Service'] },
    { label: 'Physical Condition', value: condition, tone: toneOf(condition), owner: 'Condition Service', source: 'FE', values: ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'] },
    { label: 'Health Score', value: healthText, tone: disposed ? 'amber' : page.healthTone, owner: 'Health Calculation Engine', source: 'BE', values: ['0 - 100', 'Not Assessed'] },
    { label: 'Criticality', value: asset.criticality, tone: toneOf(asset.criticality), owner: 'Asset Criticality', source: 'BE', values: ['Critical', 'High', 'Medium', 'Low'] },
    { label: 'Custody Status', value: custody, tone: toneOf(custody), owner: 'Assignment / Movement & Custody', source: 'BE', values: ['Available', 'Assigned', 'Checked Out', 'In Transit'] },
    { label: 'Tracking Status', value: tracking, tone: toneOf(tracking), owner: 'Tracking & IoT', source: 'FD', values: ['Online', 'Offline', 'Stale', 'Not Tracked'] },
    { label: 'Verification Status', value: verification, tone: toneOf(verification), owner: 'Audit & Verification', source: 'BE', values: ['Verified', 'Unverified', 'Missing', 'Discrepancy'] }
  ];

  /* --- Inventory spare parts --- */
  const spares: SpareRow[] = sparesFor(asset).map(([name, partNo, onHand, min]) => ({
    name, partNo, onHand, min, store: `${asset.site} Store`, tone: onHand < min ? 'red' : onHand === min ? 'amber' : 'green'
  }));
  const spareQty = spares.reduce((s, x) => s + x.onHand, 0);

  /* --- Overview: consolidated fields with their owner --- */
  const nextInsp = page.inspections.length ? page.inspections[0].next : '-';
  const nextMaint = asset.nextMaintenance ? fmt(new Date(asset.nextMaintenance)) : 'Not scheduled';
  const observed = page.locationPath.join(' › ');
  const owned: OwnedField[] = [
    { label: 'Internal Asset ID (UUID)', value: uuid, owner: 'Asset Registration', source: 'BE', mono: true },
    { label: 'Asset Tag', value: asset.tag, owner: 'Asset Registration', source: 'FE', editable: true },
    { label: 'Asset Name', value: asset.name, owner: 'Asset Registration', source: 'FE', editable: true },
    { label: 'Category › Subcategory', value: `${path[0]} › ${path[1]}`, owner: 'Asset Categories', source: 'LM' },
    { label: 'Asset Type', value: asset.type, owner: 'Asset Types', source: 'LM' },
    { label: 'Manufacturer / Model', value: `${asset.manufacturer} ${asset.model}`, owner: 'Model / Manufacturer Master', source: 'LM' },
    { label: 'Assigned Location', value: `${asset.site} › ${asset.area.replace(/\s+-\s+/g, ' › ')}`, owner: 'Assignment', source: 'LM' },
    { label: 'Observed Location', value: disposed ? '-' : observed, owner: 'Location Engine', source: hasIot ? 'FD' : 'FE' },
    { label: 'Custodian', value: asset.custodian, owner: 'Assignment', source: 'LM' },
    { label: 'Next Maintenance', value: nextMaint, owner: 'Maintenance', source: 'BE' },
    { label: 'Next Inspection', value: nextInsp, owner: 'Inspection', source: 'BE' },
    { label: 'Warranty Expiry', value: fmt(page.contract.warrantyEnd), owner: 'Warranty & Contracts', source: 'LM' },
    { label: 'Net Book Value', value: `INR ${page.money.book.toLocaleString('en-IN')}`, owner: 'Financial / ERP', source: 'EXT' },
    { label: 'Spare Part Qty (on hand)', value: `${spareQty} units · ${spares.length} part numbers`, owner: 'Inventory', source: 'LM' },
    { label: 'Disposal Status', value: disposed ? 'Completed' : 'Not initiated', owner: 'Asset Disposal', source: 'BE' }
  ];

  /* --- Specifications (inherited from model) --- */
  const specRows = specsFor(asset);
  const overrideIdx = specRows.length > 6 ? [5] : [];
  const specs: SpecRow[] = specRows.map(([group, label, value], i) => ({ group, label, value, inherited: !overrideIdx.includes(i) }));
  const modelVersion = `v${r(2, 4)}.${r(0, 3)}`;

  /* --- Hierarchy --- */
  const parent: HierNode =
    asset.type === 'Generator'
      ? { tag: 'SYS-PWR-01', name: 'Standby Power System', level: 'System' }
      : { tag: `SYS-${asset.type.slice(0, 3).toUpperCase()}-01`, name: `${asset.category} System`, level: 'System' };
  const hierPath: HierNode[] = [
    { tag: 'FAC-HQ', name: `${asset.site} Facility`, level: 'Facility' },
    parent,
    { tag: asset.tag, name: asset.name, level: 'Asset', current: true }
  ];
  const installedOn = addDays(page.money.purchase, r(12, 20));
  const components: ComponentRow[] = componentsFor(asset).map(([name, partNo], i) => {
    const replaced = i === 4 && !disposed;
    const cond = disposed ? 'Poor' : i === 3 && condition !== 'Good' ? 'Fair' : 'Good';
    return {
      id: `${asset.tag}-C${String(i + 1).padStart(2, '0')}`,
      name,
      partNo,
      serial: `${partNo.replace(/[^A-Z0-9]/gi, '').slice(0, 6).toUpperCase()}-${r(10000, 99999)}`,
      installed: fmt(replaced ? addDays(TODAY, -r(60, 300)) : installedOn),
      condition: cond,
      tone: toneOf(cond)
    };
  });
  const children: HierNode[] = components.slice(0, 3).map((c) => ({ tag: c.id, name: c.name, level: 'Component' }));

  /* --- Health --- */
  const healthStatus = disposed ? 'Not Assessed' : coverage < 100 ? 'Incomplete' : page.healthLabel;
  const grade = disposed ? '-' : page.health >= 90 ? 'A' : page.health >= 80 ? 'B' : page.health >= 65 ? 'C' : page.health >= 50 ? 'D' : 'E';
  const trend = Array.from({ length: 6 }, (_, i) => Math.max(0, Math.min(100, page.health + (5 - i) * r(0, 2) - r(0, 3))));
  trend[5] = page.health;

  /* --- Criticality --- */
  const ratingsBy: Record<string, number[]> = {
    Critical: [5, 5, 4, 4, 3, 3],
    High: [4, 4, 3, 3, 2, 3],
    Medium: [3, 3, 2, 2, 2, 2],
    Low: [1, 2, 2, 1, 1, 2]
  };
  const criteriaNames: [string, number][] = [['Safety', 25], ['Operational', 25], ['Financial', 15], ['Regulatory', 15], ['Environmental', 10], ['Redundancy', 10]];
  const ratings = ratingsBy[asset.criticality] ?? ratingsBy['Medium'];
  const criteria: CriteriaRow[] = criteriaNames.map(([label, weight], i) => ({ label, weight, rating: ratings[i], points: (weight * ratings[i]) / 5 }));
  const critScore = Math.round(criteria.reduce((s, c) => s + c.points, 0));
  const critTone: Tone = asset.criticality === 'Critical' || asset.criticality === 'High' ? 'red' : asset.criticality === 'Medium' ? 'amber' : 'green';
  const reviewDue = addDays(TODAY, r(30, 160));
  const pendingApproval = asset.tag === SHOWCASE || r(0, 3) === 0;

  /* --- Assignment roles --- */
  const since = fmt(addDays(installedOn, r(1, 10)));
  const roles: RoleRow[] = [
    { role: 'Owner', value: `${asset.site} — ${asset.department}`, detail: `Cost centre CC-${r(1000, 9999)} · accountable for budget & disposal`, owner: 'Assignment', source: 'LM' },
    { role: 'Custodian', value: asset.custodian, detail: `Day-to-day responsibility since ${since}`, owner: 'Assignment', source: 'LM' },
    { role: 'User / Operator', value: asset.type === 'Laptop' ? asset.custodian : `${asset.department} Shift Team`, detail: 'Operates the asset', owner: 'Assignment', source: 'EXT' },
    { role: 'Department', value: asset.department, detail: 'From HRMS organisation structure', owner: 'Assignment', source: 'EXT' },
    { role: 'Assigned Location', value: `${asset.site} › ${asset.area.replace(/\s+-\s+/g, ' › ')}`, detail: 'Where the asset is supposed to be', owner: 'Assignment', source: 'LM' },
    {
      role: 'Temporary Custody',
      value: asset.status === 'Checked Out' ? `Checked out to ${['Rahul Menon', 'Aisha Khan'][r(0, 1)]}` : 'None',
      detail: asset.status === 'Checked Out' ? `Due back ${fmt(addDays(TODAY, r(1, 7)))}` : 'No open check-out or handover',
      owner: 'Movement & Custody',
      source: 'BE'
    }
  ];

  /* --- Tag / device associations --- */
  const linked = fmt(installedOn);
  const identifiers: IdentifierRow[] = [
    { type: 'Barcode', value: asset.tag, status: 'Active', tone: 'green', linked, owner: 'Tag Management' },
    { type: 'QR Code', value: `A360:${uuid.slice(0, 8)}`, status: 'Active', tone: 'green', linked, owner: 'Tag Management' },
    { type: 'RFID (UHF)', value: `RFID-A360-${String(asset.id).padStart(6, '0')}`, status: disposed ? 'Retired' : 'Active', tone: disposed ? 'grey' : 'green', linked: fmt(addDays(installedOn, 30)), owner: 'Tag Management' }
  ];
  if (hasIot) {
    identifiers.push({ type: 'BLE Tracker', value: `BLE-${r(1000, 9999)}-${asset.tag.split('-')[0]}`, status: page.online ? 'Active' : 'Offline', tone: page.online ? 'green' : 'amber', linked: fmt(addDays(TODAY, -r(90, 400))), owner: 'Tracking & IoT' });
  }
  const tagEvents: TagEventRow[] = [
    { date: linked, event: 'Barcode & QR labels printed and linked', identifier: asset.tag, by: 'Asset Registration' },
    { date: fmt(addDays(installedOn, 30)), event: 'RFID tag associated', identifier: identifiers[2].value, by: 'Rahul Menon' }
  ];
  if (hasIot) {
    tagEvents.push({ date: fmt(addDays(TODAY, -r(420, 600))), event: 'BLE tracker removed (battery failure)', identifier: `BLE-${r(1000, 9999)}-OLD`, by: 'Tracking & IoT' });
    tagEvents.push({ date: identifiers[3].linked, event: 'BLE tracker associated', identifier: identifiers[3].value, by: 'Tracking & IoT' });
  }
  tagEvents.reverse();

  const assignedZone = asset.area.split(/\s+-\s+/).pop() ?? asset.area;
  const matched = !disposed && page.locationZone.includes(assignedZone);

  /* --- Meters --- */
  const runHours = r(1200, 9800);
  const meters: MeterRow[] = hasIot
    ? [
        { name: 'Run Hours', reading: `${runHours.toLocaleString('en-US')} h`, last: page.iotUpdated, source: 'FD', trigger: `PM every 250 h · next at ${(Math.ceil(runHours / 250) * 250).toLocaleString('en-US')} h` },
        { name: asset.type === 'Generator' ? 'Energy Generated' : 'Energy Consumed', reading: `${(runHours * r(80, 160)).toLocaleString('en-US')} kWh`, last: page.iotUpdated, source: 'FD', trigger: '-' },
        ...(asset.type === 'Generator'
          ? [
              { name: 'Fuel Consumed', reading: `${(runHours * r(18, 30)).toLocaleString('en-US')} L`, last: page.iotUpdated, source: 'FD' as DataSource, trigger: 'Refuel alert below 30% tank' },
              { name: 'Start Count', reading: `${r(300, 1400).toLocaleString('en-US')}`, last: page.iotUpdated, source: 'FD' as DataSource, trigger: 'Starter inspection every 500 starts' }
            ]
          : [])
      ]
    : [{ name: 'Operating Hours (manual)', reading: `${r(800, 4000).toLocaleString('en-US')} h`, last: fmt(addDays(TODAY, -r(5, 40))), source: 'FE', trigger: 'Monthly manual reading' }];

  /* --- Images --- */
  const people = ['Rahul Menon', 'Aisha Khan', asset.custodian, 'Inspection App'];
  const images: ImageRow[] = [
    { title: 'Front view', kind: 'Asset Photo', date: fmt(installedOn), by: people[0], primary: true },
    { title: 'Nameplate', kind: 'Nameplate', date: fmt(installedOn), by: people[0], primary: false },
    { title: 'Installation', kind: 'Installation', date: fmt(installedOn), by: people[1], primary: false },
    { title: asset.type === 'Generator' ? 'Control panel' : 'Control unit', kind: 'Detail', date: fmt(addDays(TODAY, -r(100, 300))), by: people[2], primary: false },
    { title: 'Last inspection', kind: 'Inspection Photo', date: page.inspections.length ? page.inspections[0].date : fmt(TODAY), by: people[3], primary: false },
    { title: 'Label & RFID tag', kind: 'Tag Photo', date: fmt(addDays(installedOn, 30)), by: people[0], primary: false }
  ];

  return {
    uuid,
    categoryPath: path,
    states,
    owned,
    model: {
      name: asset.model,
      manufacturer: asset.manufacturer,
      version: modelVersion,
      released: fmt(addDays(page.money.purchase, -r(120, 500))),
      type: asset.type,
      templates: [`PM Template PM-${asset.type.slice(0, 3).toUpperCase()}-${kvaOf(asset)}`, `Inspection Template INSP-${asset.type.slice(0, 3).toUpperCase()}-01`, 'Meter Configuration: Run Hours'],
      usefulLife: `${page.money.usefulLife} years`
    },
    specs,
    overrides: specs.filter((s) => !s.inherited).length,
    path: hierPath,
    children,
    components,
    spares,
    relations: relationsFor(asset),
    health: {
      score: disposed ? null : page.health,
      status: healthStatus,
      statusTone: disposed || coverage < 100 ? 'amber' : page.healthTone,
      grade,
      calculated: `${fmt(TODAY)} 06:00`,
      assessed: page.inspections.length ? page.inspections[0].date : '-',
      next: fmt(addDays(TODAY, r(20, 80))),
      coverage,
      confidence: coverage === 100 ? 'High' : coverage >= 80 ? 'Medium' : 'Low',
      method: 'Weighted average of available inputs (Health Config v2.1)',
      trend,
      inputs
    },
    criticality: {
      score: critScore,
      level: asset.criticality,
      tone: critTone,
      assessor: asset.tag === SHOWCASE ? 'Demo Admin' : ['Demo Admin', 'Maintenance Team', 'Asset Manager'][r(0, 2)],
      assessed: fmt(addDays(TODAY, -r(150, 300))),
      nextReview: fmt(reviewDue),
      approval: pendingApproval ? 'Pending Approval' : 'Approved',
      approvalTone: pendingApproval ? 'amber' : 'green',
      criteria,
      influences: [
        { label: 'Maintenance Priority', value: asset.criticality === 'Critical' ? 'P1 - Immediate' : asset.criticality === 'High' ? 'P2 - Urgent' : 'P3 - Normal' },
        { label: 'Inspection Frequency', value: asset.criticality === 'Critical' ? 'Monthly' : asset.criticality === 'High' ? 'Quarterly' : 'Half-yearly' },
        { label: 'Alert Escalation', value: asset.criticality === 'Critical' ? 'Level 2 within 15 min' : 'Level 1 within 1 h' },
        { label: 'Spare Parts Planning', value: asset.criticality === 'Critical' || asset.criticality === 'High' ? 'Critical spares held on site' : 'Order on demand' },
        { label: 'Replacement Planning', value: asset.criticality === 'Critical' ? 'Plan 2 years before end of life' : 'Plan 1 year before end of life' }
      ]
    },
    roles,
    identifiers,
    tagEvents,
    placement: {
      assigned: `${asset.site} › ${asset.area.replace(/\s+-\s+/g, ' › ')}`,
      observed: disposed ? '-' : observed,
      match: disposed ? 'Not Tracked' : matched ? 'Matched' : 'Mismatch',
      matchTone: disposed ? 'grey' : matched ? 'green' : 'amber',
      lastSeen: page.locationUpdated,
      rule: hasIot
        ? 'Observed by BLE / RFID readers - verified automatically.'
        : 'Manual location update - stays Unverified until a scan or audit confirms it.'
    },
    meters,
    images
  };
}
