import { CP_TODAY, ThumbKind, addDays, isoLabel, seeded, shuffle, spread } from '../cp-common';
import { rdIso, mockOnly } from 'shared-ui';

export type CaStatus = 'Open' | 'In Progress' | 'Overdue' | 'Closed';
export type CaPriority = 'High' | 'Medium' | 'Low';
export type Effectiveness = 'Effective' | 'Not Effective' | 'Pending';

export const CA_STATUSES: CaStatus[] = ['Open', 'In Progress', 'Overdue', 'Closed'];
export const CA_PRIORITIES: CaPriority[] = ['High', 'Medium', 'Low'];
export const CA_SOURCES = ['Non-Conformance', 'Audit Finding', 'Inspection', 'Incident'];
export const CA_CATEGORIES = ['Safety', 'Calibration', 'HSE', 'Environment', 'Maintenance', 'Regulatory'];
export const CA_OWNERS = ['Facilities Team', 'HSE Team', 'Maintenance Team', 'Quality Team', 'Operations Team'];
export const CA_LOCATIONS = ['Riverside Plant – Production Hall', 'Riverside Plant – Plant Room', 'Central Warehouse – Dock Area', 'Block C, Level 1', 'Central Warehouse – Bay 1', 'Workshop'];
export const CA_STEPS = ['Identify', 'Implement', 'Verify', 'Close'];

export interface CaCheck {
  label: string;
  done: boolean;
}

export interface CaHistory {
  at: string;
  text: string;
  by: string;
}

export interface CorrectiveAction {
  id: string;
  title: string;
  description: string;
  source: string;
  category: string;
  priority: CaPriority;
  status: CaStatus;
  raised: string;
  due: string;
  closedOn: string | null;
  relatedNc: string;
  asset: string;
  location: string;
  owner: string;
  kind: ThumbKind;
  /** Dates of Identify / Implement / Verify / Close; null = not reached */
  steps: (string | null)[];
  rootCause: string;
  actions: CaCheck[];
  evidence: string[];
  effectiveness: Effectiveness;
  history: CaHistory[];
}

export type CaDetailTab = 'details' | 'plan' | 'evidence' | 'effectiveness' | 'history';
export type CaView = 'main' | 'register' | 'effectiveness' | 'reports';

export interface CaForm {
  title: string;
  description: string;
  source: string;
  category: string;
  priority: CaPriority | '';
  status: CaStatus;
  due: string;
  owner: string;
  asset: string;
  location: string;
  relatedNc: string;
}

export const EMPTY_CA_FORM: CaForm = {
  title: '', description: '', source: 'Non-Conformance', category: 'Safety', priority: '', status: 'Open', due: addDays(CP_TODAY, 14),
  owner: 'Facilities Team', asset: '', location: 'Riverside Plant – Production Hall', relatedNc: ''
};

const STEP_TEXT = ['CAPA raised', 'Corrective action implemented', 'Implementation verified', 'CAPA closed'];

function historyOf(id: string, steps: (string | null)[], owner: string, source: string): CaHistory[] {
  return steps.flatMap((s, i) => (s ? [{ at: isoLabel(s), text: i === 0 ? `${id} raised from ${source}` : STEP_TEXT[i]!, by: i === 0 ? 'Demo Admin' : owner }] : []));
}

interface Seed {
  id: string; title: string; description: string; source: string; category: string; priority: CaPriority; status: CaStatus; due: string;
  kind: ThumbKind; asset: string; location: string; owner: string; raised: string; steps: (string | null)[]; closedOn?: string;
  actions: CaCheck[]; rootCause: string; relatedNc: string; evidence: string[]; effectiveness?: Effectiveness;
}

function make(s: Seed): CorrectiveAction {
  return {
    ...s, closedOn: s.closedOn ?? null, effectiveness: s.effectiveness ?? (s.status === 'Closed' ? 'Effective' : 'Pending'),
    history: historyOf(s.id, s.steps, s.owner, s.source)
  };
}

const DESIGN_ROWS: CorrectiveAction[] = [
  make({
    id: 'CAPA-2026-0142', title: 'Expired Fire Extinguisher', description: 'Expired fire extinguisher – replacement', source: 'Non-Conformance',
    category: 'Safety', priority: 'High', status: 'Closed', due: rdIso('2026-11-25'), kind: 'extinguisher', asset: 'AST-0033 (Fire Extinguisher)',
    location: 'Riverside Plant – Production Hall', owner: 'Facilities Team', raised: rdIso('2026-11-18'), closedOn: rdIso('2026-11-24'), relatedNc: 'NC-2026-0087',
    steps: [rdIso('2026-11-18'), rdIso('2026-11-21'), rdIso('2026-11-24'), rdIso('2026-11-24')], rootCause: 'Extinguisher expiry not tracked in the asset register.',
    actions: [
      { label: 'Removed expired unit', done: true }, { label: 'Installed new compliant unit', done: true },
      { label: 'Updated asset record & certificate', done: true }, { label: 'Verified and closed', done: true }
    ],
    evidence: ['Replacement_photo.jpg', 'Service_certificate_FEX.pdf', 'Asset_register_update.xlsx']
  }),
  make({
    id: 'CAPA-2026-0143', title: 'Pressure Gauge Calibration', description: 'Pressure gauge out of calibration', source: 'Audit Finding',
    category: 'Calibration', priority: 'Medium', status: 'In Progress', due: rdIso('2026-11-28'), kind: 'gauge', asset: 'AST-0019 (Pressure Gauge)',
    location: 'Riverside Plant – Plant Room', owner: 'Maintenance Team', raised: rdIso('2026-11-19'), relatedNc: 'AF-2026-0041',
    steps: [rdIso('2026-11-19'), null, null, null], rootCause: 'Calibration interval missed after the gauge was moved.',
    actions: [
      { label: 'Tag gauge out of service', done: true }, { label: 'Send gauge to accredited lab', done: false },
      { label: 'Refit calibrated gauge', done: false }, { label: 'Update calibration schedule', done: false }
    ],
    evidence: ['Audit_finding_AF-0041.pdf']
  }),
  make({
    id: 'CAPA-2026-0144', title: 'Missing PPE at Work Area', description: 'Missing PPE at work area', source: 'Inspection', category: 'HSE',
    priority: 'High', status: 'In Progress', due: rdIso('2026-11-24'), kind: 'ppe', asset: 'Workshop PPE Station', location: 'Workshop',
    owner: 'HSE Team', raised: rdIso('2026-11-17'), relatedNc: 'INS-2026-0449', steps: [rdIso('2026-11-17'), rdIso('2026-11-20'), null, null],
    rootCause: 'PPE station not restocked after the weekly issue.',
    actions: [
      { label: 'Restock PPE station', done: true }, { label: 'Brief workshop staff', done: true },
      { label: 'Add PPE check to daily round', done: false }, { label: 'Verify on next inspection', done: false }
    ],
    evidence: ['PPE_station_photo.jpg', 'Toolbox_talk_attendance.pdf']
  }),
  make({
    id: 'CAPA-2026-0145', title: 'Liquid Leak Not Contained', description: 'Liquid leak not contained', source: 'Incident', category: 'Environment',
    priority: 'High', status: 'Overdue', due: rdIso('2026-11-22'), kind: 'leak', asset: 'AST-0022 (Diesel Tank)', location: 'Central Warehouse – Dock Area',
    owner: 'Operations Team', raised: rdIso('2026-11-15'), relatedNc: 'INC-2026-0112', steps: [rdIso('2026-11-15'), null, null, null],
    rootCause: 'Bund drain valve left open; no spill kit nearby.',
    actions: [
      { label: 'Contain and clean the leak', done: true }, { label: 'Close and lock bund drain valve', done: false },
      { label: 'Place spill kit at tank', done: false }, { label: 'Verify containment', done: false }
    ],
    evidence: ['Incident_report_INC-0112.pdf']
  }),
  make({
    id: 'CAPA-2026-0146', title: 'Incomplete Maintenance Record', description: 'Incomplete maintenance record', source: 'Audit Finding',
    category: 'Maintenance', priority: 'Medium', status: 'In Progress', due: rdIso('2026-11-27'), kind: 'gear', asset: 'AST-0025 (Chiller 02)',
    location: 'Block C, Level 1', owner: 'Maintenance Team', raised: rdIso('2026-11-18'), relatedNc: 'AF-2026-0044',
    steps: [rdIso('2026-11-18'), rdIso('2026-11-22'), null, null], rootCause: 'Work order closed without the checklist attached.',
    actions: [
      { label: 'Complete missing record', done: true }, { label: 'Make checklist mandatory on closure', done: true },
      { label: 'Review last 3 months of records', done: false }, { label: 'Verify and close', done: false }
    ],
    evidence: ['WO-2026-1183_checklist.pdf', 'Audit_finding_AF-0044.pdf']
  }),
  make({
    id: 'CAPA-2026-0147', title: 'Permit Display Missing', description: 'Permit display missing on site', source: 'Non-Conformance',
    category: 'Regulatory', priority: 'Medium', status: 'Open', due: rdIso('2026-11-30'), kind: 'permit', asset: 'Site Notice Board',
    location: 'Riverside Plant – Production Hall', owner: 'Facilities Team', raised: rdIso('2026-11-23'), relatedNc: 'NC-2026-0091', steps: [null, null, null, null],
    rootCause: 'Renewed permit was not printed for display.',
    actions: [
      { label: 'Print renewed permit', done: false }, { label: 'Display permit on notice board', done: false },
      { label: 'Add display check to site audit', done: false }, { label: 'Verify and close', done: false }
    ],
    evidence: []
  })
];

/* ---------- generated history so the list, KPIs and pager match the design figures ---------- */

interface Template { title: string; description: string; source: string; category: string; kind: ThumbKind; asset: string; }

const TEMPLATES: Template[] = [
  { title: 'Emergency Light Failure', description: 'Emergency light not working – repair', source: 'Inspection', category: 'Safety', kind: 'electrical', asset: 'Emergency Light' },
  { title: 'Expired Fire Extinguisher', description: 'Expired fire extinguisher – replacement', source: 'Non-Conformance', category: 'Safety', kind: 'extinguisher', asset: 'Fire Extinguisher' },
  { title: 'Gauge Calibration Overdue', description: 'Gauge calibration overdue', source: 'Audit Finding', category: 'Calibration', kind: 'gauge', asset: 'Pressure Gauge' },
  { title: 'PPE Not Worn', description: 'PPE not worn in workshop', source: 'Inspection', category: 'HSE', kind: 'ppe', asset: 'Workshop PPE Station' },
  { title: 'Oil Spill Near Generator', description: 'Oil spill near generator', source: 'Incident', category: 'Environment', kind: 'leak', asset: 'Generator' },
  { title: 'PM Record Not Signed', description: 'PM record not signed off', source: 'Audit Finding', category: 'Maintenance', kind: 'gear', asset: 'Chiller' },
  { title: 'Permit Expired at Site', description: 'Operating permit expired at site', source: 'Non-Conformance', category: 'Regulatory', kind: 'permit', asset: 'Site Permit' },
  { title: 'Blocked Fire Exit', description: 'Fire exit blocked by stores', source: 'Inspection', category: 'Safety', kind: 'shield', asset: 'Fire Exit Door' },
  { title: 'Chemical Label Missing', description: 'Chemical storage label missing', source: 'Audit Finding', category: 'HSE', kind: 'sop', asset: 'Chemical Store' },
  { title: 'Generator Exhaust Leak', description: 'Generator exhaust leak found', source: 'Incident', category: 'Environment', kind: 'generator', asset: 'Generator' },
  { title: 'Forklift Check Skipped', description: 'Forklift daily check skipped', source: 'Inspection', category: 'HSE', kind: 'forklift', asset: 'Forklift' },
  { title: 'Lift Certificate Not Displayed', description: 'Lift certificate not displayed', source: 'Non-Conformance', category: 'Regulatory', kind: 'permit', asset: 'Passenger Lift' },
  { title: 'AHU Filter Not Replaced', description: 'AHU filter not replaced on time', source: 'Audit Finding', category: 'Maintenance', kind: 'ahu', asset: 'AHU Unit' }
];

const GENERIC_ACTIONS = ['Contain the issue', 'Implement correction', 'Verify on site', 'Update records and close'];

function generate(): CorrectiveAction[] {
  const rnd = seeded(142);
  // Design totals: 128 CAPAs = 82 Closed, 25 In Progress, 12 Overdue, 9 Open (design rows included)
  const statuses = shuffle(spread<CaStatus>({ Closed: 81, 'In Progress': 22, Overdue: 11, Open: 8 }), rnd);
  // 9 open CAPAs fall due in the next 30 days; 3 of them are design rows
  let dueSoonLeft = 6;
  return statuses.map((status, i) => {
    const n = 141 - i;
    const id = `CAPA-2026-${String(n).padStart(4, '0')}`;
    const t = TEMPLATES[Math.floor(rnd() * TEMPLATES.length)]!;
    const priority: CaPriority = rnd() < 0.35 ? 'High' : rnd() < 0.75 ? 'Medium' : 'Low';
    const owner = CA_OWNERS[Math.floor(rnd() * CA_OWNERS.length)]!;
    const location = CA_LOCATIONS[Math.floor(rnd() * CA_LOCATIONS.length)]!;
    let raised = addDays(CP_TODAY, -(10 + i * 2 + Math.floor(rnd() * 3)));
    let due = addDays(raised, 7 + Math.floor(rnd() * 14));
    let stage = 0;
    let closedOn: string | null = null;
    if (status === 'Closed') {
      stage = 4;
      closedOn = addDays(due, -Math.floor(rnd() * 4));
    } else if (status === 'Overdue') {
      stage = 1 + Math.floor(rnd() * 2);
      due = addDays(CP_TODAY, -(2 + Math.floor(rnd() * 20)));
      raised = addDays(due, -14);
    } else {
      stage = status === 'Open' ? 0 : 1 + Math.floor(rnd() * 2);
      raised = addDays(CP_TODAY, -(1 + Math.floor(rnd() * 10)));
      due = dueSoonLeft-- > 0 ? addDays(CP_TODAY, 3 + Math.floor(rnd() * 25)) : addDays(CP_TODAY, 35 + Math.floor(rnd() * 45));
    }
    const span = Math.max(3, (closedOn ? Math.round((Date.parse(closedOn) - Date.parse(raised)) / 864e5) : 9));
    const steps = [0, 1, 2, 3].map((k) => (k < stage ? (k === 3 && closedOn ? closedOn : addDays(raised, Math.round((span * k) / 3))) : null));
    const asset = `A-${String(100 + ((n * 37) % 900)).padStart(6, '0')} (${t.asset})`;
    const ncPrefix = t.source === 'Non-Conformance' ? 'NC' : t.source === 'Audit Finding' ? 'AF' : t.source === 'Inspection' ? 'INS' : 'INC';
    return make({
      id, title: t.title, description: t.description, source: t.source, category: t.category, priority, status, due, kind: t.kind, asset,
      location, owner, raised, steps, closedOn: closedOn ?? undefined, relatedNc: `${ncPrefix}-2026-${String(20 + ((n * 7) % 80)).padStart(4, '0')}`,
      rootCause: 'Root cause recorded in the linked finding.',
      actions: GENERIC_ACTIONS.map((label, k) => ({ label, done: k < stage })),
      evidence: stage ? ['Finding_report.pdf', ...(stage > 1 ? ['Site_photo.jpg'] : []), ...(stage > 3 ? ['Closure_sign_off.pdf'] : [])] : [],
      effectiveness: status === 'Closed' ? (rnd() < 0.86 ? 'Effective' : rnd() < 0.5 ? 'Not Effective' : 'Pending') : 'Pending'
    });
  });
}

export const CA_SEED: CorrectiveAction[] = mockOnly(() => [...DESIGN_ROWS, ...generate()], []);
