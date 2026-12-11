/**
 * Extra sample data for the Maintenance pages (pass 2): technicians, vendors / AMC contracts, cost aggregates, downtime log and the
 * "story" assets the single-record pages (breakdown, corrective, emergency, condition-based, predictive, preventive) are built around.
 * Everything is derived from the core dataset in sample-data.ts, so counts and totals agree with the Asset List and the work orders.
 * Reads must go through mockOnly() / isMockMode().
 */
import {
  SAMPLE_ASSETS, SAMPLE_SITES, SAMPLE_WORK_ORDERS, SAMPLE_NOW, sampleDay, sampleNoise,
  type SampleAsset, type SampleWorkOrder,
} from './sample-data';

const DAY = 86_400_000;

export const sampleAsset = (tag: string): SampleAsset | undefined => SAMPLE_ASSETS.find((a) => a.tag === tag);
export const sampleAssetTitle = (a: SampleAsset): string => `${a.tag} – ${a.name}`;
export const sampleAssetLocation = (a: SampleAsset): string => `${a.siteName} › ${a.building} › ${a.zone}`;
export const sampleWorkOrdersOf = (tag: string): SampleWorkOrder[] => SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === tag);

// ---------------------------------------------------------------- technicians and teams

export type SampleTeamKey = 'HVAC' | 'Electrical' | 'Mechanical' | 'Building' | 'Emergency' | 'Utilities';

export interface SampleMntTech {
  name: string;
  team: SampleTeamKey;
  skillCodes: string;
  siteName: string;
}

const SITE_NAMES = SAMPLE_SITES.map((s) => s.name);

// name, team, skill codes. The first three are the work-order assignees of the dataset (Rohan Desai, Isha Verma, Kabir Shah).
const ROSTER: [string, SampleTeamKey, string][] = [
  ['Rohan Desai', 'HVAC', 'HVAC, CH'], ['Isha Verma', 'Electrical', 'EL, PLC'], ['Kabir Shah', 'Mechanical', 'ME, PMP'],
  ['Aditya Nair', 'Building', 'MEP, FM'], ['Kavya Menon', 'Emergency', 'HVAC, EL'], ['Harsh Vyas', 'Utilities', 'WTR, PMP'],
  ['Pooja Bhatt', 'HVAC', 'HVAC, AHU'], ['Tanmay Gokhale', 'HVAC', 'HVAC, BMS'], ['Rhea Kapoor', 'HVAC', 'HVAC, CH'],
  ['Yash Malhotra', 'Electrical', 'EL, LV'], ['Sneha Pillai', 'Electrical', 'EL, UPS'], ['Arjun Bose', 'Electrical', 'EL, GEN'],
  ['Divya Chauhan', 'Mechanical', 'ME, MTR'], ['Manav Sethi', 'Mechanical', 'ME, VAL'], ['Ira Banerjee', 'Building', 'CIV, PLB'],
  ['Nikhil Sawant', 'Building', 'MEP, CIV'], ['Tara Iyengar', 'Emergency', 'FA, FF'], ['Varun Khanna', 'Emergency', 'ME, PLB'],
  ['Shreya Naik', 'Utilities', 'WTR, GAS'], ['Dev Rathore', 'Utilities', 'PMP, VAL'], ['Mihir Parekh', 'HVAC', 'HVAC, FCU'],
  ['Anaya Joshi', 'Electrical', 'EL, MV'], ['Reyansh Gill', 'Mechanical', 'ME, PMP'], ['Naina Sethi', 'Utilities', 'WTR, BMS'],
];

export const SAMPLE_MNT_TECHS: SampleMntTech[] = ROSTER.map(([name, team, skillCodes], i) => ({
  name, team, skillCodes, siteName: SITE_NAMES[i % 5 < 3 ? 0 : i % 5 === 3 ? 1 : 2],
}));

export const SAMPLE_MNT_TEAM_LEADS: Record<SampleTeamKey, string> = {
  HVAC: 'Rohan Desai', Electrical: 'Isha Verma', Mechanical: 'Kabir Shah', Building: 'Aditya Nair', Emergency: 'Kavya Menon', Utilities: 'Harsh Vyas',
};

// ---------------------------------------------------------------- vendors and AMC contracts

export interface SampleMntVendor {
  id: string;
  name: string;
  category: string;
  type: 'Service Provider' | 'OEM' | 'Supplier' | 'Subcontractor';
  contact: string;
  phone: string;
  email: string;
  /** City of the vendor = one of the three sample sites. */
  city: string;
  siteName: string;
  status: 'Active' | 'Expiring' | 'Inactive';
  sla: number;
  avgResponse: number;
}

const mk = (n: number, name: string, category: string, type: SampleMntVendor['type'], contact: string, site: number, sla: number, resp: number, status: SampleMntVendor['status'] = 'Active'): SampleMntVendor => ({
  id: `VEN-${String(n).padStart(3, '0')}`, name, category, type, contact,
  phone: `+91 98${String(100 + n * 37).slice(-3)} ${String(10000 + n * 913).slice(-5)}`,
  email: `${contact.split(' ').slice(-1)[0].toLowerCase()}@${name.toLowerCase().replace(/[^a-z]+/g, '').slice(0, 12)}.example.com`,
  city: SAMPLE_SITES[site].city, siteName: SAMPLE_SITES[site].name, status, sla, avgResponse: resp,
});

export const SAMPLE_MNT_VENDORS: SampleMntVendor[] = [
  mk(1, 'Summit Service Partners', 'HVAC', 'Service Provider', 'Mr. Rakesh Bhatia', 0, 96, 2.4),
  mk(2, 'Meridian Power Service', 'Generators', 'OEM', 'Ms. Anjali Deshpande', 0, 98, 1.8),
  mk(3, 'Orion Electricals', 'Electrical', 'Subcontractor', 'Mr. Sunil Warrier', 0, 94, 3.1),
  mk(4, 'Flameguard Safety Services', 'Fire & Safety', 'Service Provider', 'Mr. Kunal Trivedi', 0, 97, 2.0),
  mk(5, 'Northwind Equipment Co.', 'Material Handling', 'OEM', 'Mr. Pranav Kulkarni', 1, 95, 2.7),
  mk(6, 'Apex Industrial Supplies', 'Material Handling', 'Supplier', 'Ms. Leela Menon', 1, 91, 4.2, 'Expiring'),
  mk(7, 'Sentinel Security Systems', 'Security', 'Service Provider', 'Mr. Ishaan Rao', 1, 96, 2.2),
  mk(8, 'Quanta IT Services', 'IT & Low Current', 'Service Provider', 'Ms. Radhika Hegde', 2, 95, 2.9),
  mk(9, 'Coolwave Climate Care', 'HVAC', 'Service Provider', 'Mr. Gautam Shetty', 2, 93, 3.4),
  mk(10, 'BrightClean Facilities', 'Cleaning', 'Service Provider', 'Ms. Nandini Rao', 2, 95, 5.0),
  mk(11, 'GreenScape Landscaping', 'Landscaping', 'Service Provider', 'Mr. Vivek Prabhu', 0, 90, 6.0),
  mk(12, 'Prime Pest Control', 'Pest Control', 'Service Provider', 'Mr. Sameer Kadam', 1, 92, 5.5, 'Inactive'),
];

/** Vendor category that services each asset type. */
const CATEGORY_OF_TYPE: Record<string, string> = {
  gen: 'Generators', chl: 'HVAC', ahu: 'HVAC', ac: 'HVAC', ups: 'Electrical', trf: 'Electrical', sol: 'Electrical',
  flt: 'Material Handling', pjk: 'Material Handling', trl: 'Material Handling', fpm: 'Fire & Safety', fap: 'Fire & Safety',
  cdm: 'Security', cbl: 'Security', lap: 'IT & Low Current',
};
export const sampleVendorCategoryOf = (typeKey: string): string => CATEGORY_OF_TYPE[typeKey] ?? 'Electrical';

export interface SampleAmc {
  id: string;
  vendorId: string;
  /** "HVAC Equipment – Riverside Plant (5 Units)" */
  assetGroup: string;
  system: string;
  siteName: string;
  start: string;
  end: string;
  /** Annual value in INR: about 2.2 % of the covered assets' purchase cost. */
  value: number;
  unitCount: number;
  assetTags: string[];
}

const GROUP_LABEL: Record<string, string> = {
  HVAC: 'HVAC Equipment', Generators: 'Generators', Electrical: 'Electrical Equipment', 'Fire & Safety': 'Fire Systems',
  'Material Handling': 'Material Handling Fleet', Security: 'CCTV Systems', 'IT & Low Current': 'IT Equipment',
};

function buildAmcs(): SampleAmc[] {
  const out: SampleAmc[] = [];
  let n = 126;
  for (const site of SAMPLE_SITES) {
    for (const category of Object.keys(GROUP_LABEL)) {
      const assets = SAMPLE_ASSETS.filter((a) => a.siteId === site.id && a.status !== 'Disposed' && sampleVendorCategoryOf(a.typeKey) === category);
      if (!assets.length) continue;
      const vendor = SAMPLE_MNT_VENDORS.find((v) => v.category === category && v.siteName === site.name)
        ?? SAMPLE_MNT_VENDORS.find((v) => v.category === category) ?? SAMPLE_MNT_VENDORS[0];
      // contract ends are staggered so a few expire soon / have expired (drives the renewal alerts)
      const endOffset = -20 + Math.round(sampleNoise(n, 21) * 330);
      const value = Math.max(24_000, Math.round((assets.reduce((s, a) => s + a.cost, 0) * 0.022) / 1000) * 1000);
      out.push({
        id: `AMC-${String(n++).padStart(5, '0')}`, vendorId: vendor.id,
        assetGroup: `${GROUP_LABEL[category]} – ${site.name} (${assets.length} Unit${assets.length > 1 ? 's' : ''})`,
        system: GROUP_LABEL[category], siteName: site.name, start: sampleDay(endOffset - 364), end: sampleDay(endOffset), value,
        unitCount: assets.length, assetTags: assets.map((a) => a.tag),
      });
    }
  }
  return out;
}

export const SAMPLE_AMCS: SampleAmc[] = buildAmcs();

// ---------------------------------------------------------------- cost aggregates (from the work orders)

export interface SampleCostRow { key: string; cost: number }

const sum = (xs: number[]) => xs.reduce((s, v) => s + v, 0);

/** Σ work-order cost by kind: the cost page's preventive / corrective / other (predictive) buckets. */
export const SAMPLE_WO_COST = {
  total: sum(SAMPLE_WORK_ORDERS.map((w) => w.cost)),
  preventive: sum(SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Preventive').map((w) => w.cost)),
  corrective: sum(SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Corrective').map((w) => w.cost)),
  predictive: sum(SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Predictive').map((w) => w.cost)),
};

function groupCost(pick: (a: SampleAsset) => string): SampleCostRow[] {
  const m = new Map<string, number>();
  for (const w of SAMPLE_WORK_ORDERS) {
    const a = sampleAsset(w.assetTag);
    if (a) m.set(pick(a), (m.get(pick(a)) ?? 0) + w.cost);
  }
  return [...m.entries()].map(([key, cost]) => ({ key, cost })).sort((x, y) => y.cost - x.cost);
}

export const SAMPLE_WO_COST_BY_SITE: SampleCostRow[] = groupCost((a) => a.siteName);
export const SAMPLE_WO_COST_BY_TYPE: SampleCostRow[] = groupCost((a) => a.category);

/** Annual AMC spend (Σ contract values). */
export const SAMPLE_AMC_ANNUAL = sum(SAMPLE_AMCS.map((c) => c.value));

// ---------------------------------------------------------------- downtime log

export interface SampleDowntime {
  id: string;
  assetTag: string;
  /** Local "YYYY-MM-DDTHH:mm" */
  start: string;
  end: string;
  cause: string;
  open: boolean;
}

const CAUSES = ['Equipment Failure', 'Preventive Maintenance', 'Spare Parts Delay', 'Power / Utility Issue', 'Operator / Human Error', 'Other'];
const pad = (v: number) => String(v).padStart(2, '0');
const at = (dayOffset: number, h: number, m: number) => `${sampleDay(dayOffset)}T${pad(h)}:${pad(m)}`;

function buildDowntime(): SampleDowntime[] {
  const pool = SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed' && a.status !== 'In Storage' && ['gen', 'chl', 'ahu', 'ups', 'trf', 'fpm', 'flt'].includes(a.typeKey));
  const out: Omit<SampleDowntime, 'id'>[] = [];
  for (let d = 0; d < 28; d++) {
    const a = pool[Math.floor(sampleNoise(d, 41) * pool.length)];
    const startH = 7 + Math.floor(sampleNoise(d, 42) * 9);
    const startM = Math.floor(sampleNoise(d, 43) * 4) * 15;
    const mins = 30 + Math.floor(sampleNoise(d, 44) * 100);
    const endTotal = startH * 60 + startM + mins;
    out.push({
      assetTag: a.tag, start: at(-(27 - d), startH, startM), end: at(-(27 - d), Math.floor(endTotal / 60), endTotal % 60),
      cause: CAUSES[Math.floor(sampleNoise(d, 45) * CAUSES.length)], open: false,
    });
  }
  // assets that are out of service now have an open event
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'In Repair')) {
    out.push({ assetTag: a.tag, start: at(-2, 9, 30), end: '', cause: 'Equipment Failure', open: true });
  }
  return out.sort((x, y) => x.start.localeCompare(y.start)).map((e, i) => ({ ...e, id: `DT-${String(1001 + i)}` }));
}

export const SAMPLE_DOWNTIME: SampleDowntime[] = buildDowntime();

// ---------------------------------------------------------------- "story" assets for the single-record pages

const firstOf = (pred: (a: SampleAsset) => boolean): SampleAsset => SAMPLE_ASSETS.find(pred) ?? SAMPLE_ASSETS[0];

export const SAMPLE_STORY = {
  /** Breakdown page: an asset in repair. */
  breakdown: firstOf((a) => a.status === 'In Repair'),
  /** Corrective page: an asset under maintenance. */
  corrective: firstOf((a) => a.status === 'Under Maintenance' && a.typeKey !== 'pjk'),
  /** Emergency page: a critical active generator. */
  emergency: firstOf((a) => a.status === 'Active' && a.typeKey === 'gen' && a.criticality === 'Critical'),
  /** Condition-based and predictive rules: the active chillers. */
  chillers: SAMPLE_ASSETS.filter((a) => a.typeKey === 'chl' && a.status === 'Active'),
  /** Preventive page: HVAC plant (chillers, then AHUs). */
  pmAssets: SAMPLE_ASSETS.filter((a) => (a.typeKey === 'chl' || a.typeKey === 'ahu') && a.status !== 'Disposed'),
};

/** The asset's open work order, if any. */
export const sampleOpenWo = (a: SampleAsset): SampleWorkOrder | undefined => SAMPLE_WORK_ORDERS.find((w) => w.assetTag === a.tag && w.status !== 'Completed');

/** Whole hours between a past ISO day and now. */
export const sampleHoursSince = (iso: string): number => Math.max(0, Math.round((SAMPLE_NOW.getTime() - new Date(iso + 'T00:00:00').getTime()) / DAY) * 24);

// ---------------------------------------------------------------- date helpers for the single-record pages

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "05 Dec 2026" (+ ", 16:30") for the day `offset` days from today. */
export function sampleStamp(offset: number, time?: string): string {
  const [y, m, d] = sampleDay(offset).split('-').map(Number);
  return `${String(d).padStart(2, '0')} ${MON[m - 1]} ${y}${time ? ', ' + time : ''}`;
}

/** "2026-12-05T16:30" local date-time for the day `offset` days from today. */
export const sampleIso = (offset: number, time: string): string => `${sampleDay(offset)}T${time}`;

/** Local Date at hh:mm, `offset` days from today. */
export function sampleDate(offset: number, h: number, m = 0): Date {
  const [y, mo, d] = sampleDay(offset).split('-').map(Number);
  return new Date(y, mo - 1, d, h, m);
}

/** "05 Dec, 16:30" (no year) for the day `offset` days from today. */
export function sampleShort(offset: number, time?: string): string {
  return sampleStamp(offset, time).replace(/ \d{4}/, '');
}

/** Period labels of the Performance / Compliance pages: this month, last month, last two months, year to date. */
export function samplePeriodLabels(): { key: string; label: string }[] {
  const now = SAMPLE_NOW;
  const fmt = (d: Date) => `${String(d.getDate()).padStart(2, '0')} ${MON[d.getMonth()]} ${d.getFullYear()}`;
  const first = (back: number) => new Date(now.getFullYear(), now.getMonth() - back, 1);
  const last = (back: number) => new Date(now.getFullYear(), now.getMonth() - back + 1, 0);
  return [
    { key: 'nov', label: `${fmt(first(0))} – ${fmt(last(0))}` },
    { key: 'oct', label: `${fmt(first(1))} – ${fmt(last(1))}` },
    { key: 'q4', label: `${fmt(first(1))} – ${fmt(last(0))}` },
    { key: 'ytd', label: `${fmt(new Date(now.getFullYear(), 0, 1))} – ${fmt(last(0))}` },
  ];
}
