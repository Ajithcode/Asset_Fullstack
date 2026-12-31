/** Sample data of the Expiry & Renewal page. The first six items are the ones in the design; the rest are generated. */
import { Tone } from '../../../kit';
import { Cm2Doc, Cm2Event, REF_TODAY, addDays, pick, seeded } from '../cm2-common';
import { rdIso, mockOnly } from 'shared-ui';

export type ExpiryType = 'Safety Certificate' | 'AMC Contract' | 'Inspection' | 'Statutory Permit' | 'Certification' | 'Calibration' | 'Insurance' | 'Warranty';
export type ItemKind = 'extinguisher' | 'hvac' | 'forklift' | 'compressor' | 'harness' | 'firstaid' | 'generator' | 'vehicle' | 'lift' | 'meter' | 'building';
/** Where an item sits: expired, ≤30 days, 31–90 days, valid (>90 days) or in renewal */
export type Bucket = 'expired' | 'soon' | 'd90' | 'valid' | 'renewal';
/** Renewal workflow: -1 not started, 0 requested, 1 in progress, 2 approved (3 completed resets the item) */
export type RenewalStage = -1 | 0 | 1 | 2;

export interface ExpItem {
  id: string;
  /** Live data only: the record's own id, and whether the parts the list leaves out are there (documents, history) */
  key?: string;
  loaded?: boolean;
  name: string;
  kind: ItemKind;
  expiryType: ExpiryType;
  category: string;
  location: string;
  issueDate: string;
  expiry: string;
  authority: string;
  certNo: string;
  inRenewal: boolean;
  stage: RenewalStage;
  /** Dates the renewal stages were reached (request, in progress, approved) */
  stageDates: string[];
  docs: Cm2Doc[];
  history: Cm2Event[];
}

export const EXPIRY_TYPES: ExpiryType[] = ['Safety Certificate', 'AMC Contract', 'Inspection', 'Statutory Permit', 'Certification', 'Calibration', 'Insurance', 'Warranty'];
export const CATEGORIES = ['Fire & Safety', 'HVAC', 'Material Handling', 'Mechanical', 'PPE', 'Medical', 'Electrical', 'Fleet', 'Facilities'];
export const LOCATIONS = mockOnly(() => ['Riverside Plant – Production Hall', 'Central Warehouse – Dock Area', 'Riverside Plant – Utility Block', 'Central Warehouse – Bay 1', 'Riverside Plant – Utility Block', 'Tech Park Office – Floor 1', 'Yard'], []);
export const AUTHORITIES = ['Fire & Emergency Services', 'Municipality', 'Third-party Inspector', 'OEM Service Partner', 'Accredited Lab', 'Insurance Provider'];
export const TEAMS = ['Facilities & Compliance', 'HSE Team', 'Maintenance Planning', 'Procurement'];

export const TYPE_TONES: Record<ExpiryType, Tone> = {
  'Safety Certificate': 'purple', 'AMC Contract': 'blue', Inspection: 'green', 'Statutory Permit': 'red', Certification: 'purple', Calibration: 'blue',
  Insurance: 'amber', Warranty: 'grey'
};

export const RENEWAL_STEPS = ['Request', 'In Progress', 'Approved', 'Completed'];

const KINDS: { kind: ItemKind; name: string; category: string; types: ExpiryType[]; authority: string }[] = [
  { kind: 'extinguisher', name: 'Fire Extinguisher', category: 'Fire & Safety', types: ['Safety Certificate', 'Inspection'], authority: 'Fire & Emergency Services' },
  { kind: 'hvac', name: 'HVAC – Unit', category: 'HVAC', types: ['AMC Contract', 'Inspection'], authority: 'OEM Service Partner' },
  { kind: 'forklift', name: 'Forklift', category: 'Material Handling', types: ['Inspection', 'Certification', 'Insurance'], authority: 'Third-party Inspector' },
  { kind: 'compressor', name: 'Air Compressor', category: 'Mechanical', types: ['Statutory Permit', 'Inspection'], authority: 'Municipality' },
  { kind: 'harness', name: 'Safety Harness', category: 'PPE', types: ['Certification', 'Inspection'], authority: 'Third-party Inspector' },
  { kind: 'firstaid', name: 'First Aid Kit', category: 'Medical', types: ['Calibration', 'Inspection'], authority: 'Accredited Lab' },
  { kind: 'generator', name: 'Generator', category: 'Electrical', types: ['AMC Contract', 'Statutory Permit', 'Warranty'], authority: 'OEM Service Partner' },
  { kind: 'vehicle', name: 'Service Vehicle', category: 'Fleet', types: ['Insurance', 'Statutory Permit'], authority: 'Insurance Provider' },
  { kind: 'lift', name: 'Passenger Lift', category: 'Facilities', types: ['Certification', 'AMC Contract'], authority: 'Municipality' },
  { kind: 'meter', name: 'Pressure Gauge', category: 'Mechanical', types: ['Calibration'], authority: 'Accredited Lab' }
];

const CERT_PREFIX: Record<ExpiryType, string> = {
  'Safety Certificate': 'CD-FT', 'AMC Contract': 'AMC', Inspection: 'INS', 'Statutory Permit': 'SP', Certification: 'CRT', Calibration: 'CAL', Insurance: 'POL', Warranty: 'WRN'
};

export function makeItem(p: Omit<ExpItem, 'docs' | 'history' | 'stage' | 'stageDates' | 'inRenewal'> & Partial<Pick<ExpItem, 'stage' | 'stageDates' | 'inRenewal'>>): ExpItem {
  return {
    inRenewal: false,
    stage: -1,
    stageDates: [],
    ...p,
    docs: [
      { name: `${p.certNo}.pdf`, size: '380 KB', date: p.issueDate },
      { name: `${p.id}_Inspection_Report.pdf`, size: '1.1 MB', date: p.issueDate },
      { name: `${p.id}_Photo.jpg`, size: '2.4 MB', date: p.issueDate }
    ],
    history: [
      { date: p.issueDate, text: `${p.expiryType} issued by ${p.authority} (${p.certNo})`, by: 'Compliance Team' },
      { date: addDays(p.issueDate, -2), text: 'Item registered for expiry tracking', by: 'Demo Admin' }
    ]
  };
}

const SEED: ExpItem[] = [
  makeItem({ id: 'AST-0033', name: 'Fire Extinguisher', kind: 'extinguisher', expiryType: 'Safety Certificate', category: 'Fire & Safety', location: 'Riverside Plant – Production Hall', issueDate: rdIso('2025-11-30'), expiry: rdIso('2026-11-30'), authority: 'Fire & Emergency Services', certNo: 'CD-FT-882346', stage: 1, stageDates: [rdIso('2026-11-20'), rdIso('2026-11-24')] }),
  makeItem({ id: 'AST-0022', name: 'HVAC – Unit 3', kind: 'hvac', expiryType: 'AMC Contract', category: 'HVAC', location: 'Tech Park Office – Floor 1', issueDate: rdIso('2025-12-05'), expiry: rdIso('2026-12-05'), authority: 'OEM Service Partner', certNo: 'AMC-20451' }),
  makeItem({ id: 'AST-0046', name: 'Forklift (FL-07)', kind: 'forklift', expiryType: 'Inspection', category: 'Material Handling', location: 'Central Warehouse – Bay 1', issueDate: rdIso('2026-06-12'), expiry: rdIso('2026-12-12'), authority: 'Third-party Inspector', certNo: 'INS-77812' }),
  makeItem({ id: 'AST-0043', name: 'Air Compressor', kind: 'compressor', expiryType: 'Statutory Permit', category: 'Mechanical', location: 'Riverside Plant – Utility Block', issueDate: rdIso('2025-12-19'), expiry: rdIso('2026-12-19'), authority: 'Municipality', certNo: 'SP-11930' }),
  makeItem({ id: 'AST-0057', name: 'Safety Harness', kind: 'harness', expiryType: 'Certification', category: 'PPE', location: 'Riverside Plant – Utility Block', issueDate: rdIso('2025-12-24'), expiry: rdIso('2026-12-24'), authority: 'Third-party Inspector', certNo: 'CRT-40217' }),
  makeItem({ id: 'AST-0041', name: 'First Aid Kit', kind: 'firstaid', expiryType: 'Calibration', category: 'Medical', location: 'Central Warehouse – Dock Area', issueDate: rdIso('2025-12-28'), expiry: rdIso('2026-12-28'), authority: 'Accredited Lab', certNo: 'CAL-56602' })
];

/**
 * Bucket mix of the 1,836 generated items. With the six design rows (five ≤30 days, one 31–90 days) this gives the design KPIs:
 * 1,842 total, 1,306 valid, 214 expiring ≤30 days, 182 expiring 31–90 days, 120 expired, 20 in renewal.
 */
const GEN_MIX: [Bucket, number][] = [['valid', 1306], ['soon', 209], ['d90', 181], ['expired', 120], ['renewal', 20]];

function generate(): ExpItem[] {
  const rand = seeded(572);
  const buckets = GEN_MIX.flatMap(([b, n]) => Array.from({ length: n }, () => b));
  for (let i = buckets.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [buckets[i], buckets[j]] = [buckets[j]!, buckets[i]!];
  }
  return buckets.map((bucket, i) => {
    const k = pick(rand, KINDS);
    const type = pick(rand, k.types);
    let days: number;
    switch (bucket) {
      case 'soon': days = Math.floor(rand() * 31); break;
      case 'd90': days = 31 + Math.floor(rand() * 60); break;
      case 'expired': days = -1 - Math.floor(rand() * 180); break;
      case 'renewal': days = -10 + Math.floor(rand() * 40); break;
      default: days = 91 + Math.floor(rand() * 640);
    }
    const expiry = addDays(REF_TODAY, days);
    const id = `A-${String(2000 + i * 3).padStart(6, '0')}`;
    const stage: RenewalStage = bucket === 'renewal' ? (Math.floor(rand() * 3) as RenewalStage) : -1;
    const stageDates = bucket === 'renewal' ? [addDays(REF_TODAY, -12), addDays(REF_TODAY, -6), addDays(REF_TODAY, -2)].slice(0, stage + 1) : [];
    return makeItem({
      id,
      name: k.kind === 'hvac' ? `HVAC – Unit ${1 + Math.floor(rand() * 20)}` : k.kind === 'forklift' ? `Forklift (FL-${String(1 + Math.floor(rand() * 30)).padStart(2, '0')})` : k.name,
      kind: k.kind,
      expiryType: type,
      category: k.category,
      location: pick(rand, LOCATIONS),
      issueDate: addDays(expiry, -365),
      expiry,
      authority: k.authority,
      certNo: `${CERT_PREFIX[type]}-${10000 + Math.floor(rand() * 89999)}`,
      inRenewal: bucket === 'renewal',
      stage,
      stageDates
    });
  });
}

export const SEED_ITEMS: ExpItem[] = mockOnly(() => [...SEED, ...generate()], []);

/** A few finished renewals for the Renewal History tab */
export interface RenewalRecord {
  /** Live data only: tells the renewals of one item apart */
  key?: string;
  id: string;
  name: string;
  expiryType: ExpiryType;
  oldExpiry: string;
  newExpiry: string;
  completed: string;
  by: string;
  cost: number;
}

export const SEED_HISTORY: RenewalRecord[] = mockOnly(() => [
  { id: 'AST-0059', name: 'Fire Extinguisher', expiryType: 'Safety Certificate', oldExpiry: rdIso('2026-11-15'), newExpiry: rdIso('2027-11-15'), completed: rdIso('2026-11-12'), by: 'Facilities & Compliance', cost: 450 },
  { id: 'AST-0033', name: 'HVAC – Unit 7', expiryType: 'AMC Contract', oldExpiry: rdIso('2026-11-10'), newExpiry: rdIso('2027-11-10'), completed: rdIso('2026-11-06'), by: 'Procurement', cost: 18500 },
  { id: 'AST-0039', name: 'Passenger Lift', expiryType: 'Certification', oldExpiry: rdIso('2026-11-01'), newExpiry: rdIso('2027-11-01'), completed: rdIso('2026-10-29'), by: 'Facilities & Compliance', cost: 2200 },
  { id: 'AST-0028', name: 'Service Vehicle', expiryType: 'Insurance', oldExpiry: rdIso('2026-10-25'), newExpiry: rdIso('2027-10-25'), completed: rdIso('2026-10-20'), by: 'Procurement', cost: 3900 },
  { id: 'AST-0004', name: 'Pressure Gauge', expiryType: 'Calibration', oldExpiry: rdIso('2026-10-18'), newExpiry: rdIso('2027-04-18'), completed: rdIso('2026-10-16'), by: 'Maintenance Planning', cost: 300 }
], []);

export type ExpTab = 'all' | 'soon' | 'd90' | 'expired' | 'renewal' | 'history';
export type ExpDetailTab = 'details' | 'renewal' | 'documents' | 'history';

export interface ItemForm {
  id: string;
  name: string;
  kind: ItemKind;
  expiryType: ExpiryType | '';
  category: string;
  location: string;
  authority: string;
  certNo: string;
  issueDate: string;
  expiry: string;
}

export const EMPTY_ITEM_FORM: ItemForm = {
  id: '', name: '', kind: 'building', expiryType: '', category: '', location: '', authority: '', certNo: '', issueDate: '', expiry: ''
};

export const KIND_OPTIONS: { kind: ItemKind; label: string }[] = [
  { kind: 'extinguisher', label: 'Fire Extinguisher' }, { kind: 'hvac', label: 'HVAC' }, { kind: 'forklift', label: 'Forklift' },
  { kind: 'compressor', label: 'Compressor' }, { kind: 'harness', label: 'PPE / Harness' }, { kind: 'firstaid', label: 'First Aid / Medical' },
  { kind: 'generator', label: 'Generator' }, { kind: 'vehicle', label: 'Vehicle' }, { kind: 'lift', label: 'Lift' }, { kind: 'meter', label: 'Gauge / Meter' },
  { kind: 'building', label: 'Building / Other' }
];
