/**
 * Finance ledger of the sample dataset (pass 2): acquisition, installation, capitalisation, maintenance, spare parts, labour,
 * energy, downtime, replacement and TCO figures for any subset of the 60 sample assets. The Financial pages and the Reports
 * analytics both read this, so their totals agree with each other and with the Asset / Work Order / Disposal data.
 *
 * Amounts are INR. Every row is derived from SAMPLE_ASSETS (cost, purchase date, site, type) and SAMPLE_WORK_ORDERS; maintenance cost equals the Maintenance module's work-order total (no extra orders).
 * Reads must go through mockOnly() (finLedger already returns an empty ledger in api mode).
 */
import { SAMPLE_DOWNTIME } from './sample-extra-maintenance';
import { SAMPLE_ASSETS, SAMPLE_NOW, SAMPLE_WORK_ORDERS, SampleAsset, SampleCriticality, isMockMode, sampleDay, sampleNoise } from './sample-data';

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const r100 = (n: number) => Math.round(n / 100) * 100;

/** '10 Nov 2026' */
export function finDate(iso: string): string {
  if (!iso) return '';
  const d = new Date(iso.length === 10 ? iso + 'T00:00:00' : iso);
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}`;
}

/** '10 Nov 2026 08:30' */
export function finDateTime(d: Date): string {
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

const isoOf = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const addDays = (iso: string, n: number) => isoOf(new Date(new Date(iso + 'T00:00:00').getTime() + n * 86_400_000));
const YEAR = SAMPLE_NOW.getFullYear();
const MONTH = SAMPLE_NOW.getMonth();
const YEAR_MS = 365.25 * 86_400_000;

/** Jan .. current month of this year */
export const FIN_MONTHS: string[] = MON.slice(0, MONTH + 1);
export const FIN_YEAR = YEAR;
/** "Jan – Dec 2026" */
export const FIN_YTD_LABEL = `Jan – ${MON[MONTH]} ${YEAR}`;
/** Financial year label `offset` years after the current calendar year: finFy(1) = "FY 2027" */
export const finFy = (offset: number) => `FY ${YEAR + offset}`;

// ---------------------------------------------------------------- row types

export type FinMaintKind = 'Preventive' | 'Corrective' | 'Condition-based';
export type FinMaintStatus = 'Completed' | 'In Progress' | 'Pending';

export interface FinAcquisition { iso: string; tag: string; name: string; category: string; poNo: string; date: string; cost: number; status: string; vendor: string; invoice: string; site: string }
export interface FinInstallation { startIso: string; id: string; tag: string; name: string; category: string; site: string; type: string; vendor: string; cost: number; start: string; end: string; status: string; workOrder: string }
export interface FinCapitalization { iso: string; tag: string; name: string; category: string; acquisition: number; installation: number; other: number; date: string; location: string; poNo: string; insNo: string; status: string; usefulLife: number }
export interface FinMaintenance { code: string; tag: string; name: string; category: string; kind: FinMaintKind; cost: number; vendor: string; iso: string; date: string; status: FinMaintStatus; archived: boolean; site: string }
export interface FinPart { partNo: string; name: string; category: string; unitCost: number; assetCategory: string; qtyConsumed: number; onHand: number; reorderLevel: number; status: string; vendor: string; leadTime: string }
export interface FinPartUse { iso: string; date: string; workOrder: string; tag: string; asset: string; partNo: string; part: string; qty: number; cost: number }
export interface FinLabor { workOrder: string; tag: string; asset: string; type: 'Internal' | 'External'; technician: string; hours: number; rate: number; status: string; iso: string; kind: FinMaintKind }
export interface FinEnergy { tag: string; name: string; category: string; source: 'Electricity' | 'Diesel'; unit: 'kWh' | 'L'; consumption: number; unitCost: number; vsLastYear: number; status: string; location: string; meterId: string; monthly: number[] }
export interface FinDowntime { tag: string; name: string; category: string; cause: string; start: string; end: string; startIso: string; costPerHour: number; location: string; hours: number }
export interface FinReplacement { tag: string; name: string; category: string; age: number; condition: string; year: string; estCost: number; priority: 'High' | 'Medium' | 'Low' }
export interface FinTco { tag: string; name: string; category: string; capex: number; maintenance: number; parts: number; labor: number; energy: number; downtime: number; total: number }

export interface FinLedger {
  assets: SampleAsset[];
  acquisition: FinAcquisition[];
  installation: FinInstallation[];
  capitalization: FinCapitalization[];
  maintenance: FinMaintenance[];
  parts: FinPart[];
  partUse: FinPartUse[];
  labor: FinLabor[];
  energy: FinEnergy[];
  downtime: FinDowntime[];
  replacement: FinReplacement[];
  tco: FinTco[];
  /** Monthly series Jan .. current month (this year). */
  monthly: { maintenance: number[]; parts: number[]; labor: number[]; laborHours: number[]; energy: number[]; energyUnits: number[]; downtime: number[]; downtimeHours: number[]; partsCount: number[]; capex: number[] };
  totals: {
    assets: number; acquisition: number; installation: number; capitalized: number;
    maintenance: number; preventive: number; corrective: number; conditionBased: number;
    parts: number; partsInStock: number; partsTransactions: number;
    labor: number; laborInternal: number; laborExternal: number; laborHours: number;
    energy: number; energyUnits: number; downtime: number; downtimeHours: number; downtimeEvents: number;
    opex: number; capex: number; capex24: number; tco: number; assetValue: number; replacement: number;
  };
}

// ---------------------------------------------------------------- spare-part catalogue (generic, INR)

const CATALOG: [partNo: string, name: string, category: string, unitCost: number, vendor: string, lead: string][] = [
  ['SP-EL-001', 'Contactor 40A', 'Electrical', 1050, 'Orion Electricals', '5 Days'],
  ['SP-EL-019', 'Fuse 32A', 'Electrical', 140, 'Orion Electricals', '2 Days'],
  ['SP-EL-033', 'Motor Capacitor', 'Electrical', 650, 'Orion Electricals', '4 Days'],
  ['SP-BT-002', 'Battery 12V 100Ah', 'Electrical', 8900, 'Apex Industrial Supplies', '7 Days'],
  ['SP-ME-014', 'Bearing 6205', 'Mechanical', 380, 'Apex Industrial Supplies', '3 Days'],
  ['SP-ME-026', 'Coupling Set', 'Mechanical', 2400, 'Northwind Equipment Co.', '10 Days'],
  ['SP-HY-004', 'Hydraulic Hose', 'Mechanical', 2100, 'Northwind Equipment Co.', '6 Days'],
  ['SP-PL-003', 'Pump Seal Kit', 'Plumbing', 1900, 'Northwind Equipment Co.', '8 Days'],
  ['SP-PL-021', 'Valve Kit', 'Plumbing', 1650, 'Northwind Equipment Co.', '8 Days'],
  ['SP-FL-007', 'Filter Element', 'HVAC', 720, 'Summit Service Partners', '4 Days'],
  ['SP-HV-011', 'Fan Belt', 'HVAC', 560, 'Summit Service Partners', '4 Days'],
  ['SP-IN-005', 'Temperature Sensor', 'Instrumentation', 3400, 'Summit Service Partners', '9 Days'],
];

const PARTS_FOR: Record<string, string[]> = {
  gen: ['SP-FL-007', 'SP-ME-014', 'SP-IN-005', 'SP-BT-002'], chl: ['SP-FL-007', 'SP-HV-011', 'SP-IN-005'], ahu: ['SP-HV-011', 'SP-FL-007'],
  ac: ['SP-FL-007', 'SP-EL-033'], ups: ['SP-BT-002', 'SP-EL-019'], trf: ['SP-EL-001', 'SP-IN-005'], sol: ['SP-EL-019'],
  flt: ['SP-HY-004', 'SP-ME-014', 'SP-BT-002'], pjk: ['SP-HY-004', 'SP-BT-002'], trl: ['SP-ME-014', 'SP-HY-004'],
  fpm: ['SP-PL-003', 'SP-PL-021', 'SP-ME-026'], fap: ['SP-BT-002', 'SP-EL-019'], cdm: ['SP-EL-019', 'SP-IN-005'], cbl: ['SP-EL-019', 'SP-IN-005'], lap: ['SP-BT-002'],
};

const ASSET_CAT_OF: Record<string, string> = {
  HVAC: 'HVAC', Electrical: 'Electrical', 'Power Generation': 'Electrical', 'Material Handling': 'Mechanical', 'Safety & Security': 'Fire & Safety',
  Security: 'Security', 'IT Equipment': 'IT', 'Renewable Energy': 'Electrical',
};

// ---------------------------------------------------------------- energy model per asset type

/** [annual kWh (litres for diesel), source] */
const ENERGY: Record<string, [number, 'Electricity' | 'Diesel']> = {
  gen: [4200, 'Diesel'], chl: [150_000, 'Electricity'], ahu: [34_000, 'Electricity'], ac: [3200, 'Electricity'], ups: [11_000, 'Electricity'],
  trf: [26_000, 'Electricity'], flt: [6_000, 'Electricity'], pjk: [2400, 'Electricity'], fpm: [1800, 'Electricity'], fap: [1200, 'Electricity'],
  cdm: [160, 'Electricity'], cbl: [190, 'Electricity'], lap: [260, 'Electricity'],
};
const TARIFF: Record<string, number> = { 'site-01': 8.6, 'site-02': 8.2, 'site-03': 9.1 };
const DIESEL_RATE = 92;
const COST_PER_HOUR: Record<SampleCriticality, number> = { Critical: 38_000, High: 16_000, Medium: 7000, Low: 2500 };
const CAUSES = ['Component Failure', 'Controller Fault', 'Overheating', 'Planned Maintenance', 'Network Outage', 'Sensor Failure', 'Battery Fault', 'Cooling Issue'];
const TECHS = ['Rohan Desai', 'Isha Verma', 'Kabir Shah'];

// ---------------------------------------------------------------- builders

const loc = (a: SampleAsset) => `${a.siteName} – ${a.zone}`;
const ageYears = (a: SampleAsset) => Math.max(0, (SAMPLE_NOW.getTime() - new Date(a.purchaseDate).getTime()) / YEAR_MS);
/** Month index (0-11) when the date is in the current year, else -1 */
const monthOf = (iso: string): number => {
  const d = new Date(iso.length === 10 ? iso + 'T00:00:00' : iso);
  return d.getFullYear() === YEAR ? d.getMonth() : -1;
};
const kindOfWo = (k: string): FinMaintKind => (k === 'Predictive' ? 'Condition-based' : (k as FinMaintKind));

function buildMaintenance(assets: SampleAsset[]): FinMaintenance[] {
  const out: FinMaintenance[] = [];
  const byTag = new Map(assets.map((a) => [a.tag, a]));
  for (const w of SAMPLE_WORK_ORDERS) {
    const a = byTag.get(w.assetTag);
    if (!a) continue;
    const iso = w.completed ?? w.due;
    out.push({
      code: w.code, tag: a.tag, name: a.name, category: a.category, kind: kindOfWo(w.kind), cost: w.cost, vendor: w.assignee, iso, date: finDate(iso),
      status: w.status === 'Completed' ? 'Completed' : w.status === 'In Progress' ? 'In Progress' : 'Pending', archived: false, site: a.siteName,
    });
  }
  return out.sort((x, y) => y.iso.localeCompare(x.iso) || x.code.localeCompare(y.code));
}

function buildEnergy(assets: SampleAsset[]): FinEnergy[] {
  const out: FinEnergy[] = [];
  for (const a of assets) {
    const e = ENERGY[a.typeKey];
    if (!e || a.status === 'Disposed' || a.status === 'In Storage') continue;
    const [base, source] = e;
    const heavy = a.typeKey === 'gen' || a.typeKey === 'chl' || a.typeKey === 'ahu' || a.typeKey === 'trf';
    const annual = Math.round(base * (heavy ? 0.75 + sampleNoise(a.id, 70) * 0.6 : 0.85 + sampleNoise(a.id, 70) * 0.3));
    const idle = a.status === 'Under Maintenance' || a.status === 'In Repair' ? 0.7 : 1;
    const monthly: number[] = [];
    for (let m = 0; m <= MONTH; m++) {
      const season = 1 + 0.18 * Math.sin(((m + 1) / 12) * Math.PI * 2 - 1.2) + (sampleNoise(a.id, 80 + m) - 0.5) * 0.08;
      monthly.push(Math.round((annual / 12) * season * idle));
    }
    out.push({
      tag: a.tag, name: a.name, category: a.category, source, unit: source === 'Diesel' ? 'L' : 'kWh', consumption: monthly.reduce((t, v) => t + v, 0),
      unitCost: source === 'Diesel' ? DIESEL_RATE : TARIFF[a.siteId] ?? 8.5, vsLastYear: Math.round((sampleNoise(a.id, 90) * 13 - 9) * 10) / 10,
      status: idle === 1 ? 'In Use' : 'Under Maint.', location: loc(a), meterId: `MTR-${String(a.id).padStart(4, '0')}`, monthly,
    });
  }
  return out;
}

function buildPartsAndLabor(maint: FinMaintenance[], assets: SampleAsset[]): { partUse: FinPartUse[]; labor: FinLabor[] } {
  const partUse: FinPartUse[] = [];
  const labor: FinLabor[] = [];
  const byTag = new Map(assets.map((a) => [a.tag, a]));
  maint.forEach((m, i) => {
    const a = byTag.get(m.tag)!;
    if (m.status === 'Pending') return;
    const options = PARTS_FOR[a.typeKey] ?? ['SP-EL-019'];
    const count = m.kind === 'Corrective' ? 2 : 1;
    for (let j = 0; j < count; j++) {
      const partNo = options[(a.id + i + j) % options.length];
      const part = CATALOG.find((c) => c[0] === partNo)!;
      const qty = 1 + Math.floor(sampleNoise(a.id + i, 100 + j) * (a.cost > 500_000 ? 6 : 3));
      partUse.push({ iso: m.iso, date: m.date, workOrder: m.code, tag: a.tag, asset: a.name, partNo, part: part[1], qty, cost: qty * part[3] });
    }
    const external = !TECHS.includes(m.vendor);
    labor.push({
      workOrder: m.code, tag: a.tag, asset: a.name, type: external ? 'External' : 'Internal', technician: m.vendor,
      hours: Math.round((3 + sampleNoise(a.id + i, 110) * 13) * 2) / 2,
      rate: external ? Math.round(1200 + sampleNoise(a.id + i, 111) * 350) : Math.round(650 + sampleNoise(a.id + i, 111) * 220),
      status: m.status, iso: m.iso, kind: m.kind,
    });
  });
  return { partUse, labor };
}

/** Downtime events = the Maintenance module's downtime log (open events run until now), costed per hour by asset criticality. */
function buildDowntime(_maint: FinMaintenance[], assets: SampleAsset[]): FinDowntime[] {
  const byTag = new Map(assets.map((a) => [a.tag, a]));
  const out: FinDowntime[] = [];
  SAMPLE_DOWNTIME.forEach((e, i) => {
    const a = byTag.get(e.assetTag);
    if (!a) return;
    const start = new Date(e.start);
    const end = e.end ? new Date(e.end) : new Date(SAMPLE_NOW.getTime());
    const hours = Math.max(0.25, Math.round(((end.getTime() - start.getTime()) / 3_600_000) * 4) / 4);
    out.push({
      tag: a.tag, name: a.name, category: a.category, cause: e.cause, start: finDateTime(start), end: finDateTime(end), startIso: e.start.slice(0, 10),
      costPerHour: Math.round((COST_PER_HOUR[a.criticality] * (0.9 + sampleNoise(a.id + i, 121) * 0.2)) / 100) * 100, location: loc(a), hours,
    });
  });
  return out;
}

function buildReplacement(assets: SampleAsset[]): FinReplacement[] {
  const out: FinReplacement[] = [];
  for (const a of assets) {
    if (a.status === 'Disposed') continue;
    const age = Math.floor(ageYears(a));
    if (!(a.condition === 'Poor' || (a.condition === 'Fair' && age >= 4) || age >= 8)) continue;
    const poor = a.condition === 'Poor';
    const fair = a.condition === 'Fair';
    const year = poor ? finFy(1) : fair || age >= 7 ? finFy(2) : finFy(3);
    const priority = poor || a.criticality === 'Critical' ? 'High' : a.criticality === 'High' || fair ? 'Medium' : 'Low';
    out.push({ tag: a.tag, name: a.name, category: a.category, age, condition: a.condition, year, estCost: Math.round((a.cost * 1.12) / 1000) * 1000, priority });
  }
  return out;
}

function sumBy<T>(list: T[], f: (x: T) => number): number {
  return list.reduce((t, x) => t + f(x), 0);
}

const EMPTY: FinLedger = {
  assets: [], acquisition: [], installation: [], capitalization: [], maintenance: [], parts: [], partUse: [], labor: [], energy: [], downtime: [], replacement: [], tco: [],
  monthly: { maintenance: [], parts: [], labor: [], laborHours: [], energy: [], energyUnits: [], downtime: [], downtimeHours: [], partsCount: [], capex: [] },
  totals: {
    assets: 0, acquisition: 0, installation: 0, capitalized: 0, maintenance: 0, preventive: 0, corrective: 0, conditionBased: 0, parts: 0, partsInStock: 0, partsTransactions: 0,
    labor: 0, laborInternal: 0, laborExternal: 0, laborHours: 0, energy: 0, energyUnits: 0, downtime: 0, downtimeHours: 0, downtimeEvents: 0, opex: 0, capex: 0, capex24: 0, tco: 0, assetValue: 0, replacement: 0,
  },
};

function buildLedger(unsorted: SampleAsset[]): FinLedger {
  const assets = [...unsorted].sort((a, b) => b.purchaseDate.localeCompare(a.purchaseDate) || a.id - b.id);
  const acquisition: FinAcquisition[] = assets.map((a) => ({
    iso: a.purchaseDate, tag: a.tag, name: a.name, category: a.category, poNo: `PO-${a.purchaseDate.slice(0, 4)}-${String(100 + a.id).padStart(4, '0')}`, date: finDate(a.purchaseDate), cost: a.cost,
    status: a.status === 'In Storage' ? 'In Review' : 'Capitalized', vendor: a.vendor, invoice: `INV-${a.purchaseDate.slice(0, 4)}-${String(700 + a.id).padStart(4, '0')}`, site: loc(a),
  }));
  const installation: FinInstallation[] = assets.map((a) => {
    const start = addDays(a.purchaseDate, 3);
    const days = 1 + Math.floor(sampleNoise(a.id, 130) * 5);
    return {
      startIso: start, id: `INS-${a.purchaseDate.slice(0, 4)}-${String(100 + a.id).padStart(4, '0')}`, tag: a.tag, name: a.name, category: a.category, site: loc(a), vendor: a.vendor,
      type: ['Installation', 'Installation & Commissioning', 'Installation & Testing'][a.id % 3], cost: r100(a.cost * (0.035 + sampleNoise(a.id, 131) * 0.04)),
      start: finDate(start), end: finDate(addDays(start, days)), status: 'Completed', workOrder: `WO-I-${String(a.id).padStart(4, '0')}`,
    };
  });
  const insOf = new Map(installation.map((i) => [i.tag, i]));
  const capitalization: FinCapitalization[] = assets.map((a, i) => {
    const ins = insOf.get(a.tag)!;
    return {
      iso: addDays(a.purchaseDate, 3), tag: a.tag, name: a.name, category: a.category, acquisition: a.cost, installation: ins.cost, other: r100(a.cost * 0.008), date: ins.end, location: loc(a),
      poNo: acquisition[i].poNo, insNo: ins.id, status: a.status === 'In Storage' ? 'Pending' : 'Capitalized', usefulLife: 8,
    };
  });
  const capOf = new Map(capitalization.map((c) => [c.tag, c.acquisition + c.installation + c.other]));
  const maintenance = buildMaintenance(assets);
  const { partUse, labor } = buildPartsAndLabor(maintenance, assets);
  const energy = buildEnergy(assets);
  const downtime = buildDowntime(maintenance, assets);
  const replacement = buildReplacement(assets);

  // spare-part register: consumption aggregated per part
  const parts: FinPart[] = CATALOG.map(([partNo, name, category, unitCost, vendor, lead], i) => {
    const qty = sumBy(partUse.filter((u) => u.partNo === partNo), (u) => u.qty);
    const reorder = Math.max(3, Math.round(qty * 0.35 + 2));
    const onHand = Math.round(reorder * (0.4 + sampleNoise(i, 140) * 2.2));
    const assetCat = assets.filter((a) => (PARTS_FOR[a.typeKey] ?? []).includes(partNo)).map((a) => ASSET_CAT_OF[a.category] ?? 'Others')[0] ?? 'Others';
    return { partNo, name, category, unitCost, assetCategory: assetCat, qtyConsumed: qty, onHand, reorderLevel: reorder, status: onHand <= reorder ? 'Low Stock' : 'In Stock', vendor, leadTime: lead };
  }).filter((p) => p.qtyConsumed > 0);

  // monthly series Jan..current
  const n = MONTH + 1;
  const zeros = () => new Array<number>(n).fill(0);
  const monthly = { maintenance: zeros(), parts: zeros(), labor: zeros(), laborHours: zeros(), energy: zeros(), energyUnits: zeros(), downtime: zeros(), downtimeHours: zeros(), partsCount: zeros(), capex: zeros() };
  for (const m of maintenance) { const i = monthOf(m.iso); if (i >= 0) monthly.maintenance[i] += m.cost; }
  for (const u of partUse) { const i = monthOf(u.iso); if (i >= 0) { monthly.parts[i] += u.cost; monthly.partsCount[i] += u.qty; } }
  for (const l of labor) { const i = monthOf(l.iso); if (i >= 0) { monthly.labor[i] += Math.round(l.hours * l.rate); monthly.laborHours[i] += l.hours; } }
  for (const e of energy) e.monthly.forEach((v, i) => { monthly.energy[i] += Math.round(v * e.unitCost); monthly.energyUnits[i] += e.unit === 'kWh' ? v : 0; });
  for (const d of downtime) { const i = monthOf(d.startIso); if (i >= 0) { monthly.downtime[i] += Math.round(d.hours * d.costPerHour); monthly.downtimeHours[i] += d.hours; } }
  for (const a of assets) { const i = monthOf(a.purchaseDate); if (i >= 0) monthly.capex[i] += a.cost; }

  const laborCost = (l: FinLabor) => Math.round(l.hours * l.rate);
  const tco: FinTco[] = assets.map((a) => {
    const row: FinTco = {
      tag: a.tag, name: a.name, category: a.category, capex: capOf.get(a.tag) ?? a.cost,
      maintenance: sumBy(maintenance.filter((m) => m.tag === a.tag), (m) => m.cost),
      parts: sumBy(partUse.filter((u) => u.tag === a.tag && monthOf(u.iso) >= 0), (u) => u.cost),
      labor: sumBy(labor.filter((l) => l.tag === a.tag && monthOf(l.iso) >= 0), laborCost),
      energy: Math.round(sumBy(energy.filter((e) => e.tag === a.tag), (e) => e.consumption * e.unitCost)),
      downtime: Math.round(sumBy(downtime.filter((d) => d.tag === a.tag && monthOf(d.startIso) >= 0), (d) => d.hours * d.costPerHour)),
      total: 0,
    };
    row.total = row.capex + row.maintenance + row.parts + row.labor + row.energy + row.downtime;
    return row;
  });

  const ytdLabor = labor.filter((l) => monthOf(l.iso) >= 0);
  const ytdDown = downtime.filter((d) => monthOf(d.startIso) >= 0);
  const ytdParts = partUse.filter((u) => monthOf(u.iso) >= 0);
  const totals = {
    assets: assets.length,
    acquisition: sumBy(acquisition, (r) => r.cost),
    installation: sumBy(installation, (r) => r.cost),
    capitalized: sumBy(capitalization, (c) => c.acquisition + c.installation + c.other),
    maintenance: sumBy(maintenance, (m) => m.cost),
    preventive: sumBy(maintenance.filter((m) => m.kind === 'Preventive'), (m) => m.cost),
    corrective: sumBy(maintenance.filter((m) => m.kind === 'Corrective'), (m) => m.cost),
    conditionBased: sumBy(maintenance.filter((m) => m.kind === 'Condition-based'), (m) => m.cost),
    parts: sumBy(ytdParts, (u) => u.cost),
    partsInStock: sumBy(parts, (p) => p.onHand * p.unitCost),
    partsTransactions: ytdParts.length,
    labor: sumBy(ytdLabor, laborCost),
    laborInternal: sumBy(ytdLabor.filter((l) => l.type === 'Internal'), laborCost),
    laborExternal: sumBy(ytdLabor.filter((l) => l.type === 'External'), laborCost),
    laborHours: sumBy(ytdLabor, (l) => l.hours),
    energy: Math.round(sumBy(energy, (e) => e.consumption * e.unitCost)),
    energyUnits: sumBy(energy, (e) => (e.unit === 'kWh' ? e.consumption : 0)),
    downtime: Math.round(sumBy(ytdDown, (d) => d.hours * d.costPerHour)),
    downtimeHours: sumBy(ytdDown, (d) => d.hours),
    downtimeEvents: ytdDown.length,
    opex: 0, capex: 0, capex24: sumBy(assets.filter((a) => a.purchaseDate >= sampleDay(-730)), (a) => a.cost), tco: 0, assetValue: sumBy(assets, (a) => a.cost), replacement: sumBy(replacement, (r) => r.estCost),
  };
  totals.opex = totals.maintenance + totals.parts + totals.labor + totals.energy + totals.downtime;
  totals.capex = totals.capitalized;
  totals.tco = totals.capex + totals.opex;
  return { assets, acquisition, installation, capitalization, maintenance, parts, partUse, labor, energy, downtime, replacement, tco, monthly, totals };
}

const cache = new Map<string, FinLedger>();

/** The finance ledger for a site id ('all' or one of the SAMPLE_SITES ids). Empty in api mode. */
export function finLedger(siteId: string = 'all'): FinLedger {
  if (!isMockMode()) return EMPTY;
  let l = cache.get(siteId);
  if (!l) {
    l = buildLedger(siteId === 'all' ? SAMPLE_ASSETS : SAMPLE_ASSETS.filter((a) => a.siteId === siteId));
    cache.set(siteId, l);
  }
  return l;
}

/** Straight-line depreciation (8 years, 10% residual floor) of one asset today, used by the Depreciation pages. */
export function finDepreciation(a: { cost: number; purchaseDate: string }): number {
  const age = Math.max(0, (SAMPLE_NOW.getTime() - new Date(a.purchaseDate).getTime()) / YEAR_MS);
  return Math.round(a.cost * Math.min(0.9, (age / 8) * 0.9));
}
