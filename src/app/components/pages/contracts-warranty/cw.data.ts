import { SAMPLE_PEOPLE, SAMPLE_SITES, SAMPLE_VENDORS, mockOnly, sampleDay, shellAssets, shellVendorContact } from 'shared-ui';

/**
 * Contracts & Warranty sample data, derived from the shared sample dataset (assets, vendors, people).
 * Every list goes through mockOnly(), so api mode shows empty states. Amounts are INR.
 */

/** Draft / Terminated come from the Contracts service (api mode); the sample data only uses the first three. */
export type WStatus = 'Active' | 'Expiring' | 'Expired' | 'Draft' | 'Terminated';

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAYMS = 86_400_000;
const today = (): Date => { const t = new Date(); return new Date(t.getFullYear(), t.getMonth(), t.getDate()); };
const fmtD = (d: Date) => `${String(d.getDate()).padStart(2, '0')} ${MON[d.getMonth()]} ${d.getFullYear()}`;
/** '12 Dec 2026' for an ISO day. */
const fmtIso = (iso: string) => (iso ? fmtD(new Date(iso + 'T00:00:00')) : '—');
const off = (days: number) => fmtD(new Date(today().getTime() + days * DAYMS));
const addMonths = (d: Date, m: number) => new Date(d.getFullYear(), d.getMonth() + m, d.getDate());
const daysTo = (iso: string) => Math.round((new Date(iso + 'T00:00:00').getTime() - today().getTime()) / DAYMS);
const daysToText = (text: string) => Math.round((new Date(text).getTime() - today().getTime()) / DAYMS);
const statusOf = (days: number): WStatus => (days < 0 ? 'Expired' : days <= 90 ? 'Expiring' : 'Active');
const round5k = (n: number) => Math.round(n / 5000) * 5000;
const firstOf = (keys: string[], n = 0) => shellAssets(keys, ['Active', 'Under Maintenance', 'In Repair', 'Checked Out'])[n];

export interface Warranty {
  id: string; assetId: string; asset: string; icon: string; category: string; manufacturer: string; location: string;
  warrantyNo: string; start: string; end: string; months: number; status: WStatus; type: string; coverage: string;
  remaining: string; provider: string; sla: string; contractNo: string; contractType: string; claims: number;
  renewalDue: string; action: string;
}

const ICON: Record<string, string> = { gen: '🔋', chl: '❄️', ahu: '❄️', ac: '❄️', ups: '🔌', trf: '⚡', sol: '☀️', flt: '🚜', pjk: '🚜', trl: '🛒', fpm: '🧯', fap: '🧯', cdm: '📹', cbl: '📹', lap: '💻' };
const COVER: Record<string, string> = { gen: 'Parts, Labour & Engine', chl: 'Parts, Labour & Compressor', ups: 'Parts, Labour & Batteries', trf: 'Parts & Labour', flt: 'Parts, Labour & Battery', lap: 'Parts & Onsite Labour', cdm: 'Parts & Replacement' };
const WARR_TYPES = ['gen', 'chl', 'ahu', 'ups', 'trf', 'fpm', 'flt', 'cdm', 'lap', 'ac'];

export const WARRANTIES: Warranty[] = mockOnly(() => WARR_TYPES.map((k, i) => {
  const a = firstOf([k], k === 'gen' || k === 'ups' ? 1 : 0) ?? firstOf([k])!;
  const end = daysTo(a.warrantyEnd);
  const months = Math.round((new Date(a.warrantyEnd).getTime() - new Date(a.purchaseDate).getTime()) / (30.4 * DAYMS));
  return {
    id: 'w' + (i + 1), assetId: a.tag, asset: a.name, icon: ICON[k] ?? '📦', category: a.category, manufacturer: a.manufacturer, location: `${a.siteName} – ${a.zone}`,
    warrantyNo: `WAR-${a.purchaseDate.slice(0, 4)}-${String(600 + a.id).padStart(4, '0')}`, start: fmtIso(a.purchaseDate), end: fmtIso(a.warrantyEnd), months, status: statusOf(end),
    type: i % 3 === 1 ? 'Extended Warranty' : 'Standard Warranty', coverage: COVER[k] ?? 'Parts & Labour',
    remaining: end < 0 ? 'Expired' : `${Math.floor(end / 30)} Months (${end} Days)`, provider: `${a.manufacturer} Authorized Service`,
    sla: '4 Hours / Onsite within 24 Hours', contractNo: `AMC-${today().getFullYear()}-${String(140 + (i % 4)).padStart(4, '0')}`, contractType: 'AMC (Warranty Period)',
    claims: i % 4, renewalDue: fmtIso(a.warrantyEnd), action: end < 0 ? 'Renew Now' : 'Review & Renew',
  };
}), []);

export interface Amc {
  id: string; no: string; name: string; icon: string; vendor: string; scope: string; type: string; start: string; end: string;
  months: number; value: number; status: WStatus; nextService: string; assetType: string; location: string; sla: string;
  compliance: number; onTimeResponse: number; onTimeResolution: number; visits: number; breaches: number; serviceType: string;
}

/** name, icon, vendor index, asset type keys, contract type, asset-type label, start (days from today), months, service type */
const AMC_SPECS: [string, string, number, string[], 'AMC' | 'Service Contract', string, number, number, string][] = [
  ['HVAC AMC', '❄️', 2, ['chl', 'ahu', 'ac'], 'AMC', 'HVAC', -330, 12, 'Preventive Maintenance (PM)'],
  ['Generator AMC', '🔋', 1, ['gen'], 'AMC', 'Power', -300, 12, 'Preventive Maintenance (PM)'],
  ['Material Handling Service', '🚜', 1, ['flt', 'pjk', 'trl'], 'Service Contract', 'Material Handling', -270, 12, 'Preventive Maintenance (PM)'],
  ['CCTV Maintenance', '📹', 0, ['cdm', 'cbl'], 'AMC', 'Security', -345, 12, 'Corrective Maintenance (CM)'],
  ['Fire System AMC', '🧯', 2, ['fpm', 'fap'], 'AMC', 'Fire', -335, 12, 'Preventive Maintenance (PM)'],
  ['Electrical Systems AMC', '⚡', 3, ['trf', 'ups'], 'AMC', 'Electrical', -120, 24, 'Preventive Maintenance (PM)'],
  ['Laptop Fleet Support', '💻', 0, ['lap'], 'Service Contract', 'IT', -420, 12, 'Onsite Support'],
  ['Solar Plant Service', '☀️', 3, ['sol'], 'Service Contract', 'Renewable', -60, 12, 'Preventive Maintenance (PM)'],
];

export const AMCS: Amc[] = mockOnly(() => {
  const out: Amc[] = [];
  AMC_SPECS.forEach(([name, icon, vi, keys, type, assetType, startOff, months, serviceType], si) => {
    const all = shellAssets(keys);
    // one contract per site that has covered assets, so the header site selector filters contracts naturally
    for (const siteName of [...new Set(all.map((x) => x.siteName))]) {
      const assets = all.filter((x) => x.siteName === siteName);
      const i = out.length;
      const start = new Date(today().getTime() + (startOff - (i % 3) * 7) * DAYMS);
      const end = new Date(addMonths(start, months).getTime() - DAYMS);
      const endIso = `${end.getFullYear()}-${String(end.getMonth() + 1).padStart(2, '0')}-${String(end.getDate()).padStart(2, '0')}`;
      const next = assets.map((x) => x.nextService).filter((d) => d && d >= sampleDay(0)).sort()[0];
      const total = assets.reduce((sum, x) => sum + x.cost, 0);
      out.push({
        id: 'a' + (i + 1), no: `AMC-${start.getFullYear()}-${String(150 - i).padStart(4, '0')}`, name: `${name} – ${siteName}`, icon, vendor: SAMPLE_VENDORS[vi],
        scope: `${assetType} (${assets.length} Units)`, type, start: fmtD(start), end: fmtD(end), months, value: Math.max(25000, round5k(total * (type === 'AMC' ? 0.045 : 0.03) * (months / 12))),
        status: statusOf(daysTo(endIso)), nextService: next ? fmtIso(next) : '—', assetType, location: siteName,
        sla: '4 Hours Response / 24 Hours Resolution', compliance: Math.round((99.2 - si * 0.7) * 10) / 10, onTimeResponse: Math.round((99.6 - si * 0.6) * 10) / 10,
        onTimeResolution: Math.round((99 - si * 0.8) * 10) / 10, visits: Math.max(4, assets.length * 2), breaches: i % 4, serviceType,
      });
    }
  });
  return out;
}, []);

export const LINKED_ASSETS = mockOnly(() => shellAssets(['chl', 'ahu', 'ac']).slice(0, 5).map((a) => ({ id: a.tag, name: a.name, location: `${a.siteName} – ${a.zone}`, status: a.status })), []);

export const statusClass = (s: string) => (s === 'Active' ? 'ok' : s === 'Expiring' || s === 'Draft' ? 'warn' : 'bad');
export const inr = (n: number) => 'INR ' + n.toLocaleString('en-IN');

export interface Vendor {
  id: string; code: string; name: string; category: string; contracts: number; perf: number; status: 'Active' | 'Under Evaluation' | 'Non-Compliant';
  businessType: string; regNo: string; vat: string; address: string; website: string;
  contact: string; designation: string; phone: string; email: string;
  quality: number; onTimeResp: number; onTimeRes: number; sla: number; capabilities: string[]; assets: number; documents: number; contacts: number;
  /** Sites where the vendor holds a contract (comma separated). */
  location: string;
}

const VENDOR_INFO: { category: string; cap: string[]; perf: number }[] = [
  { category: 'Spare Parts & Security', cap: ['CCTV', 'Spare Parts', 'Consumables', 'Logistics'], perf: 93 },
  { category: 'Generators & Material Handling', cap: ['Generators', 'Forklifts', 'Load Testing', 'Preventive Maintenance'], perf: 96 },
  { category: 'HVAC & Fire Safety', cap: ['Chillers', 'AHU', 'HVAC Maintenance', 'Fire Pumps', 'Compliance Inspection'], perf: 95 },
  { category: 'Electrical & Renewable', cap: ['UPS', 'Transformers', 'Solar', 'Calibration'], perf: 91 },
];

export const VENDORS: Vendor[] = mockOnly(() => SAMPLE_VENDORS.map((name, i) => {
  const c = shellVendorContact(name, i);
  const info = VENDOR_INFO[i % VENDOR_INFO.length];
  const mine = AMCS.filter((a) => a.vendor === name);
  const assets = mine.reduce((s, a) => s + (Number(/\((\d+) Units\)/.exec(a.scope)?.[1]) || 0), 0);
  return {
    id: 'v' + (i + 1), code: 'VND-' + String(i + 1).padStart(3, '0'), name, category: info.category, contracts: mine.length, perf: info.perf, status: 'Active' as const,
    businessType: 'Service & Maintenance', regNo: String(784000 + i * 37), vat: '27AAACD' + String(1000 + i * 111) + 'K1Z' + (i + 3), address: c.address,
    website: 'www.' + name.split(' ')[0].toLowerCase() + '.example', contact: c.contact, designation: 'Service Manager', phone: c.phone, email: c.email,
    quality: info.perf + 2, onTimeResp: info.perf - 1, onTimeRes: info.perf, sla: info.perf - 1, capabilities: info.cap, assets, documents: 4 + i * 2, contacts: 2 + (i % 3), location: [...new Set(mine.flatMap((a) => a.location.split(', ')))].join(', ') || SAMPLE_SITES[0].name,
  };
}), []);

export interface Sla {
  id: string; name: string; icon: string; scope: string; response: string; resolution: string; compliance: number; status: 'Compliant' | 'At Risk' | 'Breached';
  contractNo: string; period: string; within: number; atRisk: number; breached: number; assetType: string; location: string; hours: string; coverage: string; contract: string;
}

const SLA_SPECS: [string, string, string, string, number, Sla['status'], number, number, number][] = [
  ['Onsite Response SLA', 'Preventive & Corrective Maintenance', '≤ 30 min', '≤ 4 hours', 98.5, 'Compliant', 142, 18, 12],
  ['Incident Resolution SLA', 'Breakdown / Fault', '≤ 15 min', '≤ 2 hours', 96.8, 'Compliant', 86, 20, 14],
  ['Helpdesk Response SLA', 'Support / Service Request', '≤ 10 min', '≤ 1 hour', 99.2, 'Compliant', 221, 11, 7],
  ['Preventive Maintenance SLA', 'Scheduled Maintenance', '≤ 2 hours', 'As per Schedule', 100, 'Compliant', 312, 0, 0],
  ['Spare Parts Fulfilment SLA', 'Spare Parts Supply', '≤ 4 hours', '≤ 24 hours', 92.5, 'At Risk', 42, 22, 12],
  ['Service Restoration SLA', 'Major Breakdown', '≤ 30 min', '≤ 8 hours', 88.9, 'Breached', 16, 8, 12],
  ['System Availability SLA', 'Asset Availability', '≥ 99.5%', 'N/A', 99.7, 'Compliant', 300, 4, 3],
  ['Reporting SLA', 'SLA & Service Reports', '≤ 1 day', '≤ 3 days', 97.6, 'At Risk', 24, 6, 2],
];

export const SLAS: Sla[] = mockOnly(() => SLA_SPECS.map(([name, scope, response, resolution, compliance, status, within, atRisk, breached], i) => {
  const amc = AMCS[i % AMCS.length];
  return {
    id: 's' + (i + 1), name, icon: '', scope, response, resolution, compliance, status, contractNo: amc.no, period: `${amc.start} – ${amc.end}`, within, atRisk, breached,
    assetType: amc.assetType, location: amc.location, hours: '24 × 7', coverage: 'Onsite Support (India)', contract: amc.no,
  };
}), []);
export const ESCALATION = mockOnly(() => [['L1', '30 min', 'Service Engineer'], ['L2', '60 min', 'Service Manager'], ['L3', '2 hours', 'Operations Head']], []);
export const perfClass = (p: number) => (p >= 90 ? 'ok' : 'warn');
export const slaClass = (s: string) => (s === 'Compliant' ? 'ok' : s === 'At Risk' ? 'warn' : 'bad');

/* ---------- Alerts & Notifications ---------- */
export interface AlertItem { id: string; type: string; ref: string; message: string; due: string; severity: 'Critical' | 'High' | 'Medium' | 'Low'; status: 'Open' | 'In Progress' | 'Resolved' | 'Overdue'; location: string; }

export const ALERTS: AlertItem[] = mockOnly(() => {
  const soonAmc = [...AMCS].sort((a, b) => daysToText(a.end) - daysToText(b.end)).find((a) => a.status === 'Expiring') ?? AMCS[0];
  const expW = WARRANTIES.find((w) => w.status === 'Expiring') ?? WARRANTIES[0];
  const expired = AMCS.find((a) => a.status === 'Expired');
  const items: Omit<AlertItem, 'location'>[] = [];
  if (soonAmc) items.push({ id: 'a1', type: 'Contract Expiry', ref: soonAmc.no, message: `AMC contract will expire in ${Math.max(0, daysToText(soonAmc.end))} days.`, due: soonAmc.end, severity: 'High', status: 'Open' });
  if (expW) items.push({ id: 'a2', type: 'Warranty Expiry', ref: expW.assetId, message: 'Warranty is about to expire.', due: expW.end, severity: 'High', status: 'Open' });
  items.push(
    { id: 'a3', type: 'SLA Breach', ref: SLAS[5]?.contractNo ?? 'SLA', message: 'Response time exceeded (2h 35m > 30m).', due: off(-3), severity: 'Critical', status: 'Open' },
    { id: 'a4', type: 'Renewal Due', ref: AMCS[2]?.no ?? 'AMC', message: 'Renewal due in 7 days.', due: off(7), severity: 'Medium', status: 'In Progress' },
    { id: 'a5', type: 'Claim Update', ref: 'Warranty claim', message: 'Warranty claim approved by vendor.', due: off(-4), severity: 'Low', status: 'Resolved' },
  );
  if (expired) items.push({ id: 'a6', type: 'Contract Overdue', ref: expired.no, message: 'Contract expired (renewal pending).', due: expired.end, severity: 'High', status: 'Overdue' });
  items.push(
    { id: 'a7', type: 'Service Due', ref: WARRANTIES[1]?.assetId ?? '', message: 'Preventive service due in 10 days.', due: off(10), severity: 'Medium', status: 'Open' },
    { id: 'a8', type: 'Document Expiry', ref: 'CERT-FP-03', message: 'Compliance certificate expiring in 30 days.', due: off(30), severity: 'Medium', status: 'Open' },
    { id: 'a9', type: 'SLA at Risk', ref: SLAS[4]?.contractNo ?? '', message: 'Resolution time at 80% of SLA limit.', due: off(2), severity: 'Medium', status: 'In Progress' },
    { id: 'a10', type: 'Renewal Reminder', ref: AMCS[1]?.no ?? '', message: 'Renewal reminder (30 days).', due: off(30), severity: 'Low', status: 'Open' },
  );
  const siteOf = (ref: string): string => AMCS.find((a) => a.no === ref)?.location.split(', ')[0] ?? WARRANTIES.find((w) => w.assetId === ref)?.location.split(' – ')[0] ?? '';
  return items.map((x) => ({ ...x, location: siteOf(x.ref) }));
}, []);
export const sevClass = (s: string) => s.toLowerCase();
export const alertStClass = (s: string) => (s === 'Resolved' ? 'ok' : s === 'Overdue' ? 'bad' : s === 'In Progress' ? 'info' : 'warn');

export interface NotifRule { id: string; name: string; trigger: string; email: boolean; sms: boolean; teams: boolean; active: boolean; }
export const NOTIF_RULES: NotifRule[] = mockOnly(() => [
  { id: 'r1', name: 'Contract Expiry Alert', trigger: 'Before 30/7/1 days', email: true, sms: true, teams: true, active: true },
  { id: 'r2', name: 'Warranty Expiry Alert', trigger: 'Before 30/ 7 days', email: true, sms: true, teams: false, active: true },
  { id: 'r3', name: 'SLA Breach Alert', trigger: 'SLA violation (real-time)', email: true, sms: true, teams: true, active: true },
  { id: 'r4', name: 'Renewal Reminder', trigger: 'Renewal due (30 days)', email: true, sms: false, teams: false, active: true }
], []);
export const NOTIF_CHANNELS = [
  { key: 'Email', on: true }, { key: 'SMS', on: true }, { key: 'Microsoft Teams', on: true }, { key: 'Mobile App (Push)', on: true }
];
export const NOTIF_TEMPLATES = ['Contract Expiry Template', 'Warranty Expiry Template', 'SLA Breach Template', 'Renewal Reminder Template'];
export const NOTIF_LOGS = mockOnly(() => [
  { on: `${off(0)} 11:20`, msg: `AMC Expiry – ${AMCS[0]?.no ?? ''}`, channel: 'Email', to: 'contracts@demo-manufacturing.example', status: 'Delivered' },
  { on: `${off(0)} 10:05`, msg: `SLA Breach – ${SLAS[5]?.contractNo ?? ''}`, channel: 'Teams', to: 'maintenance@demo-manufacturing.example', status: 'Delivered' },
  { on: `${off(-1)} 09:48`, msg: `Warranty Expiry – ${WARRANTIES[0]?.assetId ?? ''}`, channel: 'SMS', to: '+91 98200 12345', status: 'Delivered' }
], []);

/* ---------- Claim Management ---------- */
export interface Claim {
  id: string; no: string; asset: string; contractNo: string; type: 'Warranty' | 'Service Contract' | 'AMC'; vendor: string;
  raised: string; slaDue: string; status: 'In Progress' | 'Approved' | 'Closed' | 'Rejected'; amount: number; daysLeft: string;
  step: number; stepDates: string[]; location: string;
}

/** warranty index, type, status, raised (days ago), amount (INR), step */
const CLAIM_SPECS: [number, Claim['type'], Claim['status'], number, number, number][] = [
  [0, 'Warranty', 'In Progress', 4, 285000, 2], [1, 'Service Contract', 'Approved', 6, 96000, 3], [2, 'Warranty', 'In Progress', 8, 640000, 2],
  [3, 'AMC', 'Closed', 10, 155000, 4], [4, 'Warranty', 'Rejected', 12, 27000, 1], [5, 'Service Contract', 'Approved', 14, 91000, 3],
  [6, 'Warranty', 'In Progress', 16, 218000, 2], [7, 'AMC', 'Closed', 17, 120000, 4], [8, 'Warranty', 'Approved', 19, 68000, 3], [9, 'Service Contract', 'In Progress', 21, 176000, 2],
];

export const CLAIMS: Claim[] = mockOnly(() => CLAIM_SPECS.map(([wi, type, status, ago, amount, step], i) => {
  const w = WARRANTIES[wi % WARRANTIES.length];
  const amc = AMCS[wi % AMCS.length];
  const left = 5 - ago;
  const stepDates = [0, 1, 2, 3, 4].map((k) => (k <= step ? off(-ago + k) : ''));
  return {
    id: 'c' + (i + 1), no: `CLM-${today().getFullYear()}-${String(348 - i).padStart(4, '0')}`, asset: `${w.assetId} – ${w.asset}`, contractNo: amc.no, type, vendor: amc.vendor,
    raised: off(-ago), slaDue: off(left), status, amount, daysLeft: status === 'In Progress' ? (left < 0 ? 'Overdue' : `${left} Days Left`) : 'Completed', step, stepDates, location: w.location.split(' – ')[0],
  };
}), []);
export const CLAIM_STEPS = ['Raised', 'Under Review', 'Vendor Action', 'Verification', 'Closed'];
export const CLAIM_DOCS = mockOnly(() => [
  { name: 'Claim_Request_Form.pdf', size: '285 KB', img: false }, { name: 'Vendor_Inspection_Report.pdf', size: '1.2 MB', img: false }, { name: 'Failure_Photo.jpg', size: '620 KB', img: true }
], []);
export const claimStClass = (s: string) => (s === 'Approved' ? 'ok' : s === 'Rejected' ? 'bad' : s === 'Closed' ? 'neutral' : 'warn');

/* ---------- Contract Consumption ---------- */
export interface ConsRow { id: string; no: string; name: string; vendor: string; service: string; serviceType: string; assetType: string; scope: string; entitlement: number; consumed: number; status: 'On Track' | 'At Risk'; location: string; }
const CONS_SERVICE = ['Preventive Maintenance', 'Corrective Maintenance', 'Onsite Support', 'Spare Parts', 'Other Services'];
export const CONS: ConsRow[] = mockOnly(() => AMCS.slice(0, 5).map((a, i) => {
  const units = Number(/\((\d+) Units\)/.exec(a.scope)?.[1]) || 10;
  const entitlement = Math.max(40, units * 24);
  const consumed = Math.round(entitlement * [0.7, 0.69, 0.78, 0.7, 0.45][i]);
  return {
    id: 'k' + (i + 1), no: a.no, name: a.name, vendor: a.vendor, service: CONS_SERVICE[i], serviceType: CONS_SERVICE[i].split(' ')[0], assetType: a.assetType, scope: 'PM, CM, Spare Parts, Onsite Support',
    entitlement, consumed, status: consumed / entitlement > 0.75 ? 'At Risk' : 'On Track', location: a.location,
  } as ConsRow;
}), []);
export const utilPct = (r: { entitlement: number; consumed: number }) => Math.round((r.consumed / r.entitlement) * 1000) / 10;
export const CONS_SERVICES = mockOnly(() => [
  { label: 'Preventive Maint.', pct: 41.0, color: '#5b21b6' }, { label: 'Corrective Maint.', pct: 28.4, color: '#1d7ee8' }, { label: 'Onsite Support', pct: 12.3, color: '#1e9a55' },
  { label: 'Spare Parts', pct: 10.6, color: '#f5a623' }, { label: 'Others', pct: 7.7, color: '#d4d0de' }
], []);
export const CONS_MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
export const CONS_CUM = mockOnly(() => [135, 270, 405, 540, 675, 810, 945, 1080, 1215, 1350, 1485, 1620], []);
export const CONS_ALERTS = mockOnly(() => {
  const risk = CONS.find((c) => c.status === 'At Risk') ?? CONS[0];
  const ok = CONS.find((c) => c.status === 'On Track') ?? CONS[0];
  if (!risk || !ok) return [];
  return [
    { text: `${risk.no} – ${Math.round(utilPct(risk))}% consumed (At Risk)`, tone: 'bad' },
    { text: `${CONS[3]?.no ?? risk.no} – Consumption trend above plan`, tone: 'warn' },
    { text: `${ok.no} – On track (${Math.round(utilPct(ok))}% consumed)`, tone: 'info' },
  ];
}, []);

/* ---------- Contract Performance ---------- */
export const PERF_KPIS = [
  { label: 'SLA Compliance', value: '96.2%', delta: '↑ +2.8%', good: true, tone: 'green' }, { label: 'Service Resolution', value: '95.4%', delta: '↑ +3.1%', good: true, tone: 'purple' },
  { label: 'MTTR', value: '4.6 hrs', delta: '↓ -18%', good: true, tone: 'amber' }, { label: 'On-time PM', value: '98.7%', delta: '↑ +1.9%', good: true, tone: 'purple' },
  { label: 'Contract Breaches', value: '3', delta: '↓ -62%', good: true, tone: 'red' }, { label: 'Cost Utilization', value: '87.3%', delta: '', good: true, tone: 'purple' }
];
export const PERF_MONTHS = CONS_MONTHS;
export const PERF_SLA = mockOnly(() => [92.2, 92.8, 93.4, 94.0, 94.6, 95.0, 95.5, 95.9, 96.2, 96.6, 96.9, 97.2], []);
export const PERF_RES = mockOnly(() => [91.5, 92.4, 93.2, 93.6, 94.4, 95.0, 95.2, 95.8, 96.0, 96.4, 96.6, 96.9], []);
export const PERF_BY_SERVICE = mockOnly(() => [
  { label: 'Preventive Maintenance', pct: 98.9 }, { label: 'Corrective Maintenance', pct: 95.8 }, { label: 'Onsite Support', pct: 94.7 }, { label: 'Spare Parts', pct: 92.1 }, { label: 'Remote Support', pct: 97.6 }
], []);
export const PERF_VENDORS = mockOnly(() => VENDORS.map((v, i) => ({ n: i + 1, name: v.name, sla: Math.round((v.perf + 2.7 - i * 0.9) * 10) / 10, mttr: Math.round((3.2 + i * 0.9) * 10) / 10, wo: String(1240 - i * 260), rating: Math.round((4.9 - i * 0.2) * 10) / 10 })), []);
/** Quarterly maintenance-contract cost in INR lakh, and utilisation %. */
export const PERF_COST = mockOnly(() => [{ q: 'Q1', cost: 42, util: 76 }, { q: 'Q2', cost: 46, util: 82 }, { q: 'Q3', cost: 48, util: 86 }, { q: 'Q4', cost: 51, util: 92 }], []);

// ---- Expiry & Renewal ----
export type RenewalStatus = 'In Renewal' | 'Pending' | 'Planned' | 'Not Initiated';
export interface ExpiryRow {
  id: string; no: string; type: 'AMC' | 'Warranty' | 'Service Contract' | 'Lease' | 'Rental' | 'Loan' | 'Insurance'; asset: string; vendor: string; start: string; end: string;
  days: number; renewal: RenewalStatus; autoRenew: boolean; value: number; location: string;
}
const EXP_RENEWALS: RenewalStatus[] = ['In Renewal', 'Pending', 'Planned', 'Not Initiated'];

/** Contracts and warranties still running, nearest expiry first. */
export const EXPIRY: ExpiryRow[] = mockOnly(() => {
  const rows: Omit<ExpiryRow, 'id'>[] = [];
  AMCS.forEach((a, i) => {
    const days = daysToText(a.end);
    if (days < 0) return;
    rows.push({ no: a.no, type: a.type as ExpiryRow['type'], asset: a.name, vendor: a.vendor, start: a.start, end: a.end, days, renewal: EXP_RENEWALS[i % 4], autoRenew: i % 3 === 0, value: a.value, location: a.location });
  });
  WARRANTIES.forEach((w, i) => {
    const days = daysToText(w.end);
    if (days < 0) return;
    rows.push({ no: w.warrantyNo, type: 'Warranty', asset: `${w.assetId} – ${w.asset}`, vendor: w.provider, start: w.start, end: w.end, days, renewal: EXP_RENEWALS[(i + 1) % 4], autoRenew: false, value: 0, location: w.location.split(' – ')[0] });
  });
  return rows.sort((x, y) => x.days - y.days).map((r, i) => ({ ...r, id: 'e' + (i + 1) }));
}, []);
export const daysClass = (d: number) => (d <= 30 ? 'bad' : d <= 90 ? 'warn' : 'ok');
export const renewalClass = (r: string) => (r === 'In Renewal' ? 'info' : r === 'Planned' ? 'plan' : r === 'Pending' ? 'warn' : 'neutral');

export const RENEWAL_HISTORY = mockOnly(() => AMCS.slice(0, 5).map((a, i) => ({
  no: a.no.replace(/-(\d{4})-/, (_m, y) => `-${Number(y) - 1}-`), asset: a.name, vendor: a.vendor,
  oldEnd: off(-365 + i * 20 - 5), newEnd: a.end, value: round5k(a.value * 0.95), by: SAMPLE_PEOPLE[i % 2 ? 2 : 0].name, date: off(-380 + i * 20),
})), []);
export interface AutoRule { id: string; name: string; scope: string; notice: string; term: string; cap: string; active: boolean; }
export const AUTO_RULES: AutoRule[] = mockOnly(() => [
  { id: 'r1', name: 'AMC – Standard Auto-Renew', scope: 'All AMC contracts', notice: '60 days before expiry', term: '12 months', cap: 'Up to 5% uplift', active: true },
  { id: 'r2', name: 'Service Contract – Auto-Renew', scope: 'Service contracts < INR 2,00,000', notice: '45 days before expiry', term: '12 months', cap: 'Up to 3% uplift', active: true },
  { id: 'r3', name: 'Critical Assets – Manual Review', scope: 'Criticality: High', notice: '90 days before expiry', term: 'Manual', cap: 'No auto-approval', active: false },
  { id: 'r4', name: 'Warranty – Extension Alert', scope: 'All warranties', notice: '30 days before expiry', term: 'Alert only', cap: '—', active: true }
], []);
