import { CP_TODAY, ThumbKind, addDays, isoLabel, seeded, shuffle, spread } from '../capa-management/cp-common';
import { SAMPLE_ASSETS, SAMPLE_INSPECTION_COUNTS, mockOnly, rdIso } from 'shared-ui';

export type InsType = 'Safety' | 'Statutory' | 'Preventive' | 'Regulatory' | 'Operational';
export type Compliance = 'Compliant' | 'Non-Compliant' | 'Partial' | 'Pending';
export type InsStatus = 'Scheduled' | 'In Progress' | 'Action Open' | 'Closed';
export type CheckResult = 'Pass' | 'Fail' | 'N/A' | 'Pending';

export const INS_TYPES: InsType[] = ['Safety', 'Statutory', 'Preventive', 'Regulatory', 'Operational'];
export const INS_STATUSES: InsStatus[] = ['Scheduled', 'In Progress', 'Action Open', 'Closed'];
export const CHECK_RESULTS: CheckResult[] = ['Pass', 'Fail', 'N/A'];
export const INS_LOCATIONS = ['Riverside Plant – Plant Room', 'Riverside Plant – Production Hall', 'Central Warehouse – Dock Area', 'Tech Park Office – Level 1', 'Central Warehouse – Bay 1', 'Tech Park Office – Basement', 'Riverside Plant – Pump Room'];
export const INSPECTORS = ['Rohan D.', 'Isha V.', 'Aarav M.', 'Neha K.', 'Vikram J.'];

/** Planned inspections from the inspection plans (design figures) */
export const DUE_NEXT_30 = SAMPLE_INSPECTION_COUNTS.scheduled;
export const OVERDUE_PLANNED = SAMPLE_INSPECTION_COUNTS.overdue;

export interface InsAsset { code: string; name: string; kind: ThumbKind; }

/** Inspected assets: sample assets of inspectable types, by their real asset tag (api mode: none). */
const INS_KIND: Record<string, ThumbKind> = { gen: 'generator', ahu: 'ahu', flt: 'forklift', fpm: 'pump', chl: 'gear', ups: 'electrical', trf: 'electrical', fap: 'shield' };
const ia = (i: number): InsAsset => INS_ASSETS[i % INS_ASSETS.length]!;
export const INS_ASSETS: InsAsset[] = mockOnly(() => {
  const out: InsAsset[] = [];
  const seen: Record<string, number> = {};
  for (const x of SAMPLE_ASSETS) {
    const kind = INS_KIND[x.typeKey];
    if (!kind || (seen[x.typeKey] = (seen[x.typeKey] ?? 0) + 1) > 2) continue;
    out.push({ code: x.tag, name: x.name, kind });
  }
  return out;
}, []);

const COMMON_ITEMS = [
  'Visual condition of the asset', 'Nameplate and asset tag legible', 'Guards and covers in place', 'Warning signage visible',
  'No leaks, smoke or unusual noise', 'Housekeeping around the asset', 'Access route clear', 'Service record up to date'
];
const TYPE_ITEMS: Record<InsType, string[]> = {
  Safety: ['Emergency stop functional', 'Earthing / bonding intact', 'Fire protection available', 'Safety interlocks tested'],
  Statutory: ['Statutory certificate valid', 'Pressure test within date', 'Inspection tag attached', 'Authority approval displayed'],
  Preventive: ['Filters / belts condition', 'Lubrication done', 'Vibration within limit', 'Temperature within limit'],
  Regulatory: ['Load test certificate valid', 'Rescue procedure displayed', 'Alarm / intercom working', 'Logbook signed'],
  Operational: ['Daily pre-use check done', 'Brakes and steering tested', 'Horn and lights working', 'Operator licence verified']
};

export interface CheckItem { item: string; result: CheckResult; }
export interface InsHistory { at: string; text: string; by: string; }

export interface Inspection {
  id: string;
  asset: InsAsset;
  type: InsType;
  location: string;
  inspector: string;
  planned: string;
  /** Actual date (null until performed) */
  actual: string | null;
  compliance: Compliance;
  status: InsStatus;
  checklist: CheckItem[];
  /** CAPA numbers raised from this inspection */
  capas: string[];
  history: InsHistory[];
}

export type InsView = 'main' | 'plans' | 'checklists' | 'findings' | 'status' | 'reports';
export type InsDetailTab = 'details' | 'checklist' | 'findings' | 'capa' | 'history';

export function checklistItems(type: InsType): string[] {
  return [...COMMON_ITEMS, ...TYPE_ITEMS[type]];
}

/** Checklist results for a compliance outcome; `seed` picks which items fail */
function checklistFor(type: InsType, compliance: Compliance, seed: number): CheckItem[] {
  const items = checklistItems(type);
  const failA = seed % items.length;
  const failB = (seed * 7 + 3) % items.length;
  return items.map((item, i) => {
    let result: CheckResult = 'Pass';
    if (compliance === 'Pending') result = 'Pending';
    else if (compliance === 'Non-Compliant' && (i === failA || i === failB)) result = 'Fail';
    else if (compliance === 'Partial' && i >= items.length - 3) result = 'Pending';
    else if (compliance === 'Partial' && i === failA && failA < items.length - 3) result = 'Fail';
    return { item, result };
  });
}

/** Compliance and status that follow from a checklist */
export function outcomeOf(list: CheckItem[]): { compliance: Compliance; status: InsStatus } {
  if (list.every((c) => c.result === 'Pending')) return { compliance: 'Pending', status: 'Scheduled' };
  if (list.some((c) => c.result === 'Pending')) return { compliance: 'Partial', status: 'In Progress' };
  if (list.some((c) => c.result === 'Fail')) return { compliance: 'Non-Compliant', status: 'Action Open' };
  return { compliance: 'Compliant', status: 'Closed' };
}

function historyOf(r: Omit<Inspection, 'history'>): InsHistory[] {
  const h: InsHistory[] = [{ at: isoLabel(addDays(r.planned, -14)), text: `${r.id} scheduled (${r.type})`, by: 'Demo Admin' }];
  if (r.actual) h.push({ at: isoLabel(r.actual), text: `Inspection performed – ${r.compliance}`, by: r.inspector });
  r.capas.forEach((c) => h.push({ at: isoLabel(r.actual ?? r.planned), text: `${c} raised for findings`, by: r.inspector }));
  if (r.status === 'Closed') h.push({ at: isoLabel(r.actual ?? r.planned), text: 'Inspection record closed', by: r.inspector });
  return h;
}

function make(r: Omit<Inspection, 'history' | 'checklist' | 'status'> & { seed: number; status?: InsStatus }): Inspection {
  const checklist = checklistFor(r.type, r.compliance, r.seed);
  const status = r.status ?? outcomeOf(checklist).status;
  const { seed: _seed, ...rest } = r;
  const base = { ...rest, checklist, status };
  return { ...base, history: historyOf(base) };
}

const DESIGN_ROWS: Inspection[] = mockOnly(() => [
  make({ id: 'INS-2026-0458', asset: ia(0), type: 'Safety', location: 'Riverside Plant – Plant Room', inspector: 'Rohan D.', planned: rdIso('2026-11-18'), actual: rdIso('2026-11-18'), compliance: 'Compliant', capas: [], seed: 1 }),
  make({ id: 'INS-2026-0457', asset: ia(1), type: 'Statutory', location: 'Riverside Plant – Production Hall', inspector: 'Isha V.', planned: rdIso('2026-11-17'), actual: rdIso('2026-11-17'), compliance: 'Non-Compliant', capas: ['CAPA-2026-0142'], seed: 4 }),
  make({ id: 'INS-2026-0456', asset: ia(2), type: 'Preventive', location: 'Tech Park Office – Level 1', inspector: 'Aarav M.', planned: rdIso('2026-11-16'), actual: rdIso('2026-11-16'), compliance: 'Compliant', capas: [], seed: 2 }),
  make({ id: 'INS-2026-0455', asset: ia(3), type: 'Regulatory', location: 'Central Warehouse – Dock Area', inspector: 'Neha K.', planned: rdIso('2026-11-15'), actual: rdIso('2026-11-15'), compliance: 'Compliant', capas: [], seed: 3 }),
  make({ id: 'INS-2026-0454', asset: ia(4), type: 'Operational', location: 'Central Warehouse – Bay 1', inspector: 'Vikram J.', planned: rdIso('2026-11-14'), actual: rdIso('2026-11-14'), compliance: 'Partial', capas: [], seed: 5 }),
  make({ id: 'INS-2026-0453', asset: ia(5), type: 'Safety', location: 'Riverside Plant – Pump Room', inspector: 'Rohan D.', planned: rdIso('2026-11-12'), actual: rdIso('2026-11-12'), compliance: 'Non-Compliant', capas: ['CAPA-2026-0139'], seed: 6 })
], []);

function generate(): Inspection[] {
  const rnd = seeded(458);
  // Design totals: 426 = 352 Compliant, 28 Non-Compliant, 38 Partial (In Progress), 8 Pending (design rows included)
  const outcomes = shuffle(spread<Compliance>({ Compliant: Math.max(0, SAMPLE_INSPECTION_COUNTS.total - 6 - 8), 'Non-Compliant': 3, Partial: 4, Pending: 1 }), rnd);
  return outcomes.map((compliance, i) => {
    const n = 452 - i;  // ids count down from INS-2026-0452
    const asset = INS_ASSETS[Math.floor(rnd() * INS_ASSETS.length)]!;
    const type = INS_TYPES[Math.floor(rnd() * INS_TYPES.length)]!;
    const planned = compliance === 'Pending' ? addDays(CP_TODAY, 2 + Math.floor(rnd() * 25)) : addDays(rdIso('2026-11-11'), -Math.floor(i / 2));
    return make({
      id: `INS-2026-${String(n).padStart(4, '0')}`, asset, type, location: INS_LOCATIONS[Math.floor(rnd() * INS_LOCATIONS.length)]!,
      inspector: INSPECTORS[Math.floor(rnd() * INSPECTORS.length)]!, planned, actual: compliance === 'Pending' ? null : planned, compliance,
      capas: compliance === 'Non-Compliant' ? [`CAPA-2026-${String(20 + ((n * 3) % 120)).padStart(4, '0')}`] : [], seed: n
    });
  });
}

export const INS_SEED: Inspection[] = mockOnly(() => [...DESIGN_ROWS, ...generate()], []);

/* ---------- inspection plans (sample of the planned inspections behind the KPI figures) ---------- */

export interface InsPlan {
  id: string;
  asset: InsAsset;
  type: InsType;
  frequency: string;
  nextDue: string;
  location: string;
  inspector: string;
}

export const INS_PLANS: InsPlan[] = mockOnly(() => [
  { id: 'PLN-0101', asset: ia(0), type: 'Safety', frequency: 'Monthly', nextDue: rdIso('2026-12-18'), location: 'Riverside Plant – Plant Room', inspector: 'Rohan D.' },
  { id: 'PLN-0102', asset: ia(1), type: 'Statutory', frequency: 'Quarterly', nextDue: rdIso('2026-11-20'), location: 'Riverside Plant – Production Hall', inspector: 'Isha V.' },
  { id: 'PLN-0103', asset: ia(2), type: 'Preventive', frequency: 'Monthly', nextDue: rdIso('2026-12-16'), location: 'Tech Park Office – Level 1', inspector: 'Aarav M.' },
  { id: 'PLN-0104', asset: ia(3), type: 'Regulatory', frequency: 'Half-yearly', nextDue: rdIso('2027-05-15'), location: 'Central Warehouse – Dock Area', inspector: 'Neha K.' },
  { id: 'PLN-0105', asset: ia(4), type: 'Operational', frequency: 'Weekly', nextDue: rdIso('2026-11-28'), location: 'Central Warehouse – Bay 1', inspector: 'Vikram J.' },
  { id: 'PLN-0106', asset: ia(5), type: 'Safety', frequency: 'Monthly', nextDue: rdIso('2026-11-22'), location: 'Riverside Plant – Pump Room', inspector: 'Rohan D.' },
  { id: 'PLN-0107', asset: ia(6), type: 'Safety', frequency: 'Yearly', nextDue: rdIso('2026-12-05'), location: 'Central Warehouse – Dock Area', inspector: 'Aarav M.' },
  { id: 'PLN-0108', asset: ia(7), type: 'Preventive', frequency: 'Quarterly', nextDue: rdIso('2027-01-10'), location: 'Riverside Plant – Plant Room', inspector: 'Vikram J.' },
  { id: 'PLN-0109', asset: ia(8), type: 'Statutory', frequency: 'Yearly', nextDue: rdIso('2026-11-19'), location: 'Riverside Plant – Plant Room', inspector: 'Isha V.' },
  { id: 'PLN-0110', asset: ia(11), type: 'Regulatory', frequency: 'Half-yearly', nextDue: rdIso('2026-12-09'), location: 'Tech Park Office – Level 1', inspector: 'Neha K.' }
], []);

export interface InsForm {
  assetCode: string;
  type: InsType;
  planned: string;
  location: string;
  inspector: string;
}

export const EMPTY_INS_FORM: InsForm = { assetCode: INS_ASSETS[0]?.code ?? '', type: 'Safety', planned: addDays(CP_TODAY, 7), location: INS_LOCATIONS[0]!, inspector: INSPECTORS[0]! };
