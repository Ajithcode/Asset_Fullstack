import { CP_TODAY, ThumbKind, addDays, isoLabel, seeded, shuffle, spread } from '../cp-common';
import { rdIso, mockOnly } from 'shared-ui';

export type PaStatus = 'Open' | 'Planned' | 'In Progress' | 'Overdue' | 'Closed';
export type PaPriority = 'High' | 'Medium' | 'Low';
export type PaEffectiveness = 'Effective' | 'Not Effective' | 'Pending';

export const PA_STATUSES: PaStatus[] = ['Open', 'Planned', 'In Progress', 'Overdue', 'Closed'];
export const PA_PRIORITIES: PaPriority[] = ['High', 'Medium', 'Low'];
export const PA_SOURCES = ['Audit Finding', 'Inspection', 'Maintenance', 'Regulatory', 'Risk Assessment', 'Incident'];
export const PA_CATEGORIES = ['Safety', 'Environment', 'Equipment', 'Regulatory', 'Security'];
export const PA_OWNERS = ['Facilities Team', 'HSE Team', 'Maintenance Team', 'Quality Team', 'Security Team'];
export const PA_STEPS = ['Identify', 'Plan', 'Implement', 'Close'];

export interface PaCheck { label: string; done: boolean; }
export interface PaHistory { at: string; text: string; by: string; }

export interface PreventiveAction {
  id: string;
  title: string;
  description: string;
  source: string;
  category: string;
  priority: PaPriority;
  status: PaStatus;
  due: string;
  owner: string;
  /** Icon in the list */
  kind: ThumbKind;
  /** Picture of the related asset */
  assetKind: ThumbKind;
  asset: string;
  location: string;
  /** Planned dates of Identify / Plan / Implement / Close */
  stepDates: string[];
  /** Steps completed (0–4) */
  stage: number;
  actions: PaCheck[];
  evidence: string[];
  risk: string;
  effectiveness: PaEffectiveness;
  history: PaHistory[];
}

export type PaDetailTab = 'details' | 'plan' | 'evidence' | 'history';
export type PaView = 'main' | 'risk' | 'source' | 'effectiveness' | 'reports';

export interface PaForm {
  title: string;
  description: string;
  source: string;
  category: string;
  priority: PaPriority | '';
  status: PaStatus;
  due: string;
  owner: string;
  asset: string;
  location: string;
}

export const EMPTY_PA_FORM: PaForm = {
  title: '', description: '', source: 'Audit Finding', category: 'Safety', priority: '', status: 'Planned', due: addDays(CP_TODAY, 30),
  owner: 'Facilities Team', asset: '', location: 'Riverside Plant – Production Hall'
};

const STEP_TEXT = ['Risk identified', 'Action planned', 'Implementation completed', 'Action closed'];

function historyOf(id: string, dates: string[], stage: number, owner: string, source: string): PaHistory[] {
  return dates.slice(0, stage).map((d, i) => ({ at: isoLabel(d), text: i === 0 ? `${id} raised from ${source}` : STEP_TEXT[i]!, by: i === 0 ? 'Demo Admin' : owner }));
}

type Seed = Omit<PreventiveAction, 'history' | 'effectiveness'> & { effectiveness?: PaEffectiveness };

function make(s: Seed): PreventiveAction {
  return { ...s, effectiveness: s.effectiveness ?? 'Pending', history: historyOf(s.id, s.stepDates, s.stage, s.owner, s.source) };
}

const DESIGN_ROWS: PreventiveAction[] = [
  make({
    id: 'PA-2026-0081', title: 'Review fire extinguisher locations', source: 'Audit Finding', category: 'Safety', priority: 'High', status: 'In Progress',
    description: 'Review fire extinguisher locations and ensure availability in all critical areas.', due: rdIso('2026-11-30'), owner: 'Facilities Team',
    kind: 'shield', assetKind: 'extinguisher', asset: 'Fire Extinguishers – Block A', location: 'Block A, all levels',
    stepDates: [rdIso('2026-11-18'), rdIso('2026-11-21'), rdIso('2026-11-24'), rdIso('2026-11-30')], stage: 2,
    actions: [
      { label: 'Confirm locations on site', done: true }, { label: 'Update inventory list', done: true }, { label: 'Verify inspection records', done: true },
      { label: 'Install missing units', done: false }, { label: 'Close action after validation', done: false }
    ],
    evidence: ['Audit_finding_AF-0052.pdf', 'Block_A_layout.pdf'], risk: 'Extinguisher not reachable within 15 m in critical areas.'
  }),
  make({
    id: 'PA-2026-0082', title: 'Improve ventilation in storage area', source: 'Inspection', category: 'Environment', priority: 'Medium', status: 'Open',
    description: 'Improve ventilation in the chemical storage area to keep fumes below exposure limits.', due: rdIso('2026-12-15'), owner: 'HSE Team',
    kind: 'leaf', assetKind: 'ahu', asset: 'Exhaust Fan EF-04', location: 'Warehouse 1 – Storage', stepDates: [rdIso('2026-11-20'), rdIso('2026-11-28'), rdIso('2026-12-08'), rdIso('2026-12-15')],
    stage: 1, actions: [{ label: 'Measure air changes per hour', done: true }, { label: 'Design extra exhaust', done: false }, { label: 'Install and test', done: false }],
    evidence: ['Air_quality_readings.xlsx'], risk: 'Fume build-up during summer months.'
  }),
  make({
    id: 'PA-2026-0083', title: 'Calibrate pressure sensors regularly', source: 'Maintenance', category: 'Equipment', priority: 'Medium', status: 'Planned',
    description: 'Add pressure sensors to the 6-monthly calibration plan.', due: rdIso('2026-12-20'), owner: 'Maintenance Team',
    kind: 'sensor', assetKind: 'gauge', asset: 'Pressure Sensors PS-01..PS-12', location: 'Riverside Plant – Plant Room', stepDates: [rdIso('2026-11-22'), rdIso('2026-12-01'), rdIso('2026-12-12'), rdIso('2026-12-20')],
    stage: 1, actions: [{ label: 'List all pressure sensors', done: true }, { label: 'Add to calibration plan', done: false }, { label: 'Book accredited lab', done: false }],
    evidence: [], risk: 'Sensor drift goes unnoticed between failures.'
  }),
  make({
    id: 'PA-2026-0084', title: 'Update SOP for chemical handling', source: 'Regulatory', category: 'Regulatory', priority: 'High', status: 'Closed',
    description: 'Update the chemical handling SOP to the new regulation and train staff.', due: rdIso('2027-01-05'), owner: 'Quality Team',
    kind: 'sop', assetKind: 'sop', asset: 'SOP-HSE-014', location: 'All sites', stepDates: [rdIso('2026-11-02'), rdIso('2026-11-08'), rdIso('2026-11-16'), rdIso('2026-11-20')],
    stage: 4, actions: [{ label: 'Draft SOP update', done: true }, { label: 'Approve SOP', done: true }, { label: 'Train staff', done: true }],
    evidence: ['SOP-HSE-014_rev3.pdf', 'Training_attendance.pdf'], risk: 'Non-compliance with the updated chemical regulation.', effectiveness: 'Effective'
  }),
  make({
    id: 'PA-2026-0085', title: 'Improve access control in warehouse', source: 'Risk Assessment', category: 'Security', priority: 'Low', status: 'In Progress',
    description: 'Fit card access to the warehouse side doors.', due: rdIso('2027-01-18'), owner: 'Security Team',
    kind: 'access', assetKind: 'access', asset: 'Warehouse Side Doors D3, D4', location: 'Central Warehouse – Bay 1', stepDates: [rdIso('2026-11-10'), rdIso('2026-11-25'), rdIso('2027-01-05'), rdIso('2027-01-18')],
    stage: 2, actions: [{ label: 'Survey doors', done: true }, { label: 'Order card readers', done: true }, { label: 'Install readers', done: false }, { label: 'Test and close', done: false }],
    evidence: ['Risk_assessment_RA-019.pdf'], risk: 'Unauthorised entry through unmonitored doors.'
  }),
  make({
    id: 'PA-2026-0086', title: 'Install spill prevention measures', source: 'Incident', category: 'Environment', priority: 'Medium', status: 'Overdue',
    description: 'Install drip trays and bunding at the diesel transfer point.', due: rdIso('2027-01-28'), owner: 'HSE Team',
    kind: 'spill', assetKind: 'leak', asset: 'Diesel Transfer Point', location: 'Central Warehouse – Dock Area', stepDates: [rdIso('2026-10-20'), rdIso('2026-10-28'), rdIso('2026-11-15'), rdIso('2027-01-28')],
    stage: 2, actions: [{ label: 'Order drip trays', done: true }, { label: 'Build bund wall', done: false }, { label: 'Verify containment', done: false }],
    evidence: [], risk: 'Diesel spill reaching the storm drain.'
  })
];

interface Template { title: string; source: string; category: string; kind: ThumbKind; assetKind: ThumbKind; asset: string; }

const TEMPLATES: Template[] = [
  { title: 'Add emergency light test to monthly round', source: 'Inspection', category: 'Safety', kind: 'electrical', assetKind: 'electrical', asset: 'Emergency Lights' },
  { title: 'Fit guards on conveyor nip points', source: 'Risk Assessment', category: 'Safety', kind: 'shield', assetKind: 'gear', asset: 'Conveyor C-02' },
  { title: 'Replace ageing fire hose reels', source: 'Audit Finding', category: 'Safety', kind: 'extinguisher', assetKind: 'extinguisher', asset: 'Hose Reels' },
  { title: 'Add oil-water separator check', source: 'Maintenance', category: 'Environment', kind: 'leaf', assetKind: 'pump', asset: 'Oil-Water Separator' },
  { title: 'Schedule vibration analysis for pumps', source: 'Maintenance', category: 'Equipment', kind: 'sensor', assetKind: 'pump', asset: 'Fire Pumps' },
  { title: 'Track permit renewals 60 days ahead', source: 'Regulatory', category: 'Regulatory', kind: 'sop', assetKind: 'permit', asset: 'Site Permits' },
  { title: 'Install CCTV at loading bay', source: 'Risk Assessment', category: 'Security', kind: 'access', assetKind: 'access', asset: 'Loading Bay' },
  { title: 'Add spill kits at generator yard', source: 'Incident', category: 'Environment', kind: 'spill', assetKind: 'generator', asset: 'Generator Yard' },
  { title: 'Forklift pre-use checklist on tablet', source: 'Inspection', category: 'Safety', kind: 'shield', assetKind: 'forklift', asset: 'Forklift Fleet' },
  { title: 'Upgrade AHU filters to F7', source: 'Audit Finding', category: 'Equipment', kind: 'sensor', assetKind: 'ahu', asset: 'AHU Units' }
];

const OWNERS = PA_OWNERS;
const LOCATIONS = ['Riverside Plant – Production Hall', 'Riverside Plant – Plant Room', 'Central Warehouse – Dock Area', 'Central Warehouse – Bay 1', 'Generator Yard', 'All sites'];

function generate(): PreventiveAction[] {
  const rnd = seeded(81);
  // Design totals: 74 = 52 Closed, 15 In Progress, 5 Overdue, 1 Open, 1 Planned (design rows included)
  const statuses = shuffle(spread<PaStatus>({ Closed: 51, 'In Progress': 13, Overdue: 4 }), rnd);
  // 8 open actions fall due in the next 30 days; 3 of them are design rows
  let dueSoonLeft = 5;
  return statuses.map((status, i) => {
    const n = 80 - i;
    const t = TEMPLATES[Math.floor(rnd() * TEMPLATES.length)]!;
    const priority: PaPriority = rnd() < 0.3 ? 'High' : rnd() < 0.7 ? 'Medium' : 'Low';
    let due: string;
    let stage: number;
    if (status === 'Closed') {
      due = addDays(CP_TODAY, -(5 + i * 3 + Math.floor(rnd() * 3)));
      stage = 4;
    } else if (status === 'Overdue') {
      due = addDays(CP_TODAY, -(3 + Math.floor(rnd() * 25)));
      stage = 2;
    } else {
      due = dueSoonLeft-- > 0 ? addDays(CP_TODAY, 4 + Math.floor(rnd() * 24)) : addDays(CP_TODAY, 40 + Math.floor(rnd() * 60));
      stage = 1 + Math.floor(rnd() * 2);
    }
    const start = addDays(due, -(20 + Math.floor(rnd() * 15)));
    const stepDates = [start, addDays(start, 5), addDays(start, 12), due];
    const actions = ['Assess the risk', 'Agree the preventive measure', 'Implement the measure', 'Validate and close'].map((label, k) => ({ label, done: k < stage }));
    return make({
      id: `PA-2026-${String(n).padStart(4, '0')}`, title: t.title, description: `${t.title}.`, source: t.source, category: t.category, priority, status, due,
      owner: OWNERS[Math.floor(rnd() * OWNERS.length)]!, kind: t.kind, assetKind: t.assetKind, asset: t.asset,
      location: LOCATIONS[Math.floor(rnd() * LOCATIONS.length)]!, stepDates, stage, actions,
      evidence: stage > 1 ? ['Risk_review.pdf', ...(stage > 3 ? ['Closure_sign_off.pdf'] : [])] : [], risk: 'Recurring finding in the area.',
      effectiveness: status === 'Closed' ? (rnd() < 0.85 ? 'Effective' : rnd() < 0.5 ? 'Not Effective' : 'Pending') : 'Pending'
    });
  });
}

export const PA_SEED: PreventiveAction[] = mockOnly(() => [...DESIGN_ROWS, ...generate()], []);
