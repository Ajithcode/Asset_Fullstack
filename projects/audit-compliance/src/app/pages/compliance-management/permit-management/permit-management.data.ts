/** Sample data of the Permit Management page. The first six permits are the ones in the design; the rest are generated. */
import { Tone } from '../../../kit';
import { Cm2Doc, Cm2Event, REF_TODAY, addDays, pick, seeded } from '../cm2-common';
import { rdIso, mockOnly } from 'shared-ui';

export type PermitType = 'Hot Work' | 'Confined Space' | 'Height Work' | 'Electrical' | 'Excavation' | 'Lifting';
export type PermitStatus = 'Active' | 'Pending Approval' | 'Expiring' | 'Expired' | 'On Hold' | 'Closed';
export type RiskLevel = 'High' | 'Medium' | 'Low';
export type ApprovalState = 'Approved' | 'Pending' | 'Rejected';

export interface PermitApproval {
  role: string;
  name: string;
  state: ApprovalState;
  date: string;
}

export interface PermitCondition {
  text: string;
  done: boolean;
}

export interface Permit {
  id: string;
  /** Live data only: the record's own id, and whether the parts the list leaves out are there (checklist, approvals, documents …) */
  key?: string;
  loaded?: boolean;
  title: string;
  type: PermitType;
  asset: string;
  location: string;
  site: string;
  /** ISO date-times */
  from: string;
  to: string;
  status: PermitStatus;
  contractor: string;
  issuedBy: string;
  description: string;
  risk: RiskLevel;
  safety: string;
  workOrder: string;
  /** Compliance & Validations checklist, same order as COMPLIANCE_CHECKS */
  checks: boolean[];
  approvals: PermitApproval[];
  conditions: PermitCondition[];
  documents: Cm2Doc[];
  history: Cm2Event[];
}

export const PERMIT_TYPES: PermitType[] = ['Hot Work', 'Confined Space', 'Height Work', 'Electrical', 'Excavation', 'Lifting'];
export const PERMIT_STATUSES: PermitStatus[] = ['Active', 'Pending Approval', 'Expiring', 'Expired', 'On Hold', 'Closed'];
export const RISK_LEVELS: RiskLevel[] = ['High', 'Medium', 'Low'];
export const SITES = mockOnly(() => ['Riverside Plant – Utility Block', 'Riverside Plant – Utility Block', 'Building 2', 'Tech Park Office – Floor 1', 'Central Warehouse – Zone C', 'Yard'], []);
export const CONTRACTORS = mockOnly(() => ['ABC Maintenance Ltd', 'Apex Safety Services', 'Delta Electrical Co.', 'Prime Lifting Ltd', 'Bright Contracting', 'In-house Team'], []);
export const ISSUERS = ['Safety Officer', 'HSE Manager', 'Site Engineer', 'Plant Manager'];

export const TYPE_TONES: Record<PermitType, Tone> = {
  'Hot Work': 'red', 'Confined Space': 'purple', 'Height Work': 'blue', Electrical: 'purple', Excavation: 'amber', Lifting: 'blue'
};

export const STATUS_TONES: Record<PermitStatus, Tone> = {
  Active: 'green', 'Pending Approval': 'amber', Expiring: 'amber', Expired: 'red', 'On Hold': 'purple', Closed: 'grey'
};

export const COMPLIANCE_CHECKS = [
  'Risk assessment completed',
  'Method statement approved',
  'Required certifications verified',
  'Safety briefing and induction completed',
  'All conditions and controls in place'
];

/** Default conditions of each permit type */
export const TYPE_CONDITIONS: Record<PermitType, string[]> = {
  'Hot Work': ['Fire watch present during and 60 min after work', 'Combustibles removed within 11 m', 'Gas test before start and every 2 hours', 'Fire extinguisher at work point'],
  'Confined Space': ['Atmosphere tested (O₂, LEL, H₂S)', 'Standby attendant at entry point', 'Rescue plan and tripod in place', 'Forced ventilation running'],
  'Height Work': ['Full body harness with double lanyard', 'Scaffold inspected and tagged', 'Exclusion zone below work area', 'Wind speed below 38 km/h'],
  Electrical: ['Lock-out / tag-out applied', 'Absence of voltage verified', 'Insulated tools and arc-flash PPE', 'Authorised person supervising'],
  Excavation: ['Underground services scanned', 'Shoring / battering in place', 'Barricades and signage', 'Spoil kept 1 m from edge'],
  Lifting: ['Lift plan approved', 'Crane and rigging certified', 'Banksman assigned', 'Load path cleared of personnel']
};

const DESCRIPTIONS: Record<PermitType, string[]> = {
  'Hot Work': ['Welding on boiler pipeline', 'Grinding of support brackets', 'Cutting of old duct work'],
  'Confined Space': ['Internal inspection of tank', 'Cleaning of sump pit', 'Valve replacement inside vessel'],
  'Height Work': ['Roof membrane repair', 'Light fitting replacement', 'Solar panel cleaning'],
  Electrical: ['Breaker replacement in MDB', 'Cable termination works', 'Panel thermography and tightening'],
  Excavation: ['Trench for new water line', 'Foundation pit for pump skid', 'Cable trench reinstatement'],
  Lifting: ['Lifting of chiller unit', 'Pipe spool lifting to rack', 'Generator placement']
};

const SAFETY: Record<PermitType, string> = {
  'Hot Work': 'Fire watch, PPE, gas test',
  'Confined Space': 'Gas monitor, standby man, ventilation',
  'Height Work': 'Harness, scaffold tag, exclusion zone',
  Electrical: 'LOTO, insulated tools, arc-flash PPE',
  Excavation: 'Service scan, shoring, barricades',
  Lifting: 'Lift plan, banksman, certified rigging'
};

const TITLES: Record<PermitType, string> = {
  'Hot Work': 'Hot Work Permit', 'Confined Space': 'Confined Space Entry', 'Height Work': 'Work at Height', Electrical: 'Electrical Maintenance',
  Excavation: 'Excavation Permit', Lifting: 'Lifting Operation Permit'
};

const ASSETS: Record<PermitType, [string, string][]> = {
  'Hot Work': [['Boiler-01', 'Riverside Plant – Utility Block'], ['Boiler-02', 'Riverside Plant – Utility Block'], ['Pipe Rack PR-3', 'Central Warehouse – Zone C']],
  'Confined Space': [['Tank T-03', 'Riverside Plant – Utility Block'], ['Sump Pit SP-1', 'Riverside Plant – Utility Block'], ['Vessel V-12', 'Riverside Plant – Utility Block']],
  'Height Work': [['Rooftop', 'Building 2'], ['Atrium Lights', 'Tech Park Office – Floor 1'], ['Solar Array', 'Building 2']],
  Electrical: [['MDB-01', 'Tech Park Office – Floor 1'], ['SMDB-04', 'Building 2'], ['Transformer TX-2', 'Yard']],
  Excavation: [['Utility Trench', 'Central Warehouse – Zone C'], ['Pump Skid Pit', 'Riverside Plant – Utility Block'], ['Cable Route CR-7', 'Yard']],
  Lifting: [['Crane CR-02', 'Yard'], ['Chiller CH-3', 'Tech Park Office – Floor 1'], ['Generator G-2', 'Yard']]
};

function approvalsFor(status: PermitStatus, from: string): PermitApproval[] {
  const day = from.slice(0, 10);
  const pending = status === 'Pending Approval';
  return [
    { role: 'Requested by', name: 'Site Engineer – Kabir S.', state: 'Approved', date: addDays(day, -3) },
    { role: 'Area Supervisor', name: 'Neha K.', state: 'Approved', date: addDays(day, -2) },
    { role: 'Safety Officer', name: 'Meera I.', state: pending ? 'Pending' : 'Approved', date: pending ? '' : addDays(day, -1) },
    { role: 'Plant Manager', name: 'Meera I.', state: pending ? 'Pending' : 'Approved', date: pending ? '' : addDays(day, -1) }
  ];
}

export function makePermit(p: Omit<Permit, 'checks' | 'approvals' | 'conditions' | 'documents' | 'history'> & { checks?: boolean[] }): Permit {
  const all = p.status !== 'Pending Approval' && p.status !== 'On Hold';
  return {
    ...p,
    checks: p.checks ?? COMPLIANCE_CHECKS.map((_, i) => all || i < 2),
    approvals: approvalsFor(p.status, p.from),
    conditions: TYPE_CONDITIONS[p.type].map((text, i) => ({ text, done: all || i === 0 })),
    documents: [
      { name: `${p.id}_${p.type.replace(/\s+/g, '_')}_Permit.pdf`, size: '420 KB', date: p.from.slice(0, 10) },
      { name: 'Risk_Assessment.pdf', size: '1.2 MB', date: addDays(p.from.slice(0, 10), -2) },
      { name: 'Method_Statement.docx', size: '310 KB', date: addDays(p.from.slice(0, 10), -2) }
    ],
    history: [
      { date: addDays(p.from.slice(0, 10), -3), text: 'Permit request raised', by: 'Kabir S.' },
      ...(p.status === 'Pending Approval' ? [] : [{ date: addDays(p.from.slice(0, 10), -1), text: 'Permit approved and issued', by: p.issuedBy }])
    ]
  };
}

const SEED: Permit[] = [
  makePermit({ id: 'PER-2026-0145', title: 'Hot Work Permit', type: 'Hot Work', asset: 'Boiler-01', location: 'Riverside Plant – Utility Block', site: 'Riverside Plant – Utility Block', from: rdIso('2026-11-20T08:00'), to: rdIso('2026-11-22T18:00'), status: 'Active', contractor: 'ABC Maintenance Ltd', issuedBy: 'Safety Officer', description: 'Welding on boiler pipeline', risk: 'High', safety: 'Fire watch, PPE, gas test', workOrder: 'WO-2026-0789' }),
  makePermit({ id: 'PER-2026-0146', title: 'Confined Space Entry', type: 'Confined Space', asset: 'Tank T-03', location: 'Riverside Plant – Utility Block', site: 'Riverside Plant – Utility Block', from: rdIso('2026-11-18T07:00'), to: rdIso('2026-11-25T17:00'), status: 'Active', contractor: 'Apex Safety Services', issuedBy: 'HSE Manager', description: 'Internal inspection of tank', risk: 'High', safety: SAFETY['Confined Space'], workOrder: 'WO-2026-0772' }),
  makePermit({ id: 'PER-2026-0147', title: 'Work at Height', type: 'Height Work', asset: 'Rooftop', location: 'Bldg. 2', site: 'Building 2', from: rdIso('2026-11-25T08:00'), to: rdIso('2026-11-27T17:00'), status: 'Pending Approval', contractor: 'Bright Contracting', issuedBy: 'Site Engineer', description: 'Roof membrane repair', risk: 'Medium', safety: SAFETY['Height Work'], workOrder: 'WO-2026-0801' }),
  makePermit({ id: 'PER-2026-0148', title: 'Electrical Maintenance', type: 'Electrical', asset: 'MDB-01', location: 'Tech Park Office – Floor 1', site: 'Tech Park Office – Floor 1', from: rdIso('2026-11-15T08:00'), to: rdIso('2026-12-15T17:00'), status: 'Active', contractor: 'Delta Electrical Co.', issuedBy: 'Safety Officer', description: 'Breaker replacement in MDB', risk: 'High', safety: SAFETY.Electrical, workOrder: 'WO-2026-0754' }),
  makePermit({ id: 'PER-2026-0149', title: 'Excavation Permit', type: 'Excavation', asset: 'Utility Trench', location: 'Central Warehouse – Zone C', site: 'Central Warehouse – Zone C', from: rdIso('2026-11-28T07:00'), to: rdIso('2026-12-04T17:00'), status: 'Expiring', contractor: 'Bright Contracting', issuedBy: 'Site Engineer', description: 'Trench for new water line', risk: 'Medium', safety: SAFETY.Excavation, workOrder: 'WO-2026-0810' }),
  makePermit({ id: 'PER-2026-0150', title: 'Lifting Operation Permit', type: 'Lifting', asset: 'Crane CR-02', location: 'Yard', site: 'Yard', from: rdIso('2026-11-10T07:00'), to: rdIso('2027-11-10T17:00'), status: 'Active', contractor: 'Prime Lifting Ltd', issuedBy: 'Plant Manager', description: 'Lifting of chiller unit', risk: 'Medium', safety: SAFETY.Lifting, workOrder: 'WO-2026-0738' })
];

/**
 * Status mix of the 122 generated permits. With the six design rows this gives the design KPIs:
 * 128 total, 96 active (82 Active + 14 Expiring), 12 pending, 6 expired, 4 on hold, 10 closed.
 */
const GEN_MIX: [PermitStatus, number][] = [['Active', 78], ['Expiring', 13], ['Pending Approval', 11], ['Expired', 6], ['On Hold', 4], ['Closed', 10]];

function generate(): Permit[] {
  const rand = seeded(145);
  const statuses = GEN_MIX.flatMap(([s, n]) => Array.from({ length: n }, () => s));
  // shuffle so statuses are spread over the pages
  for (let i = statuses.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [statuses[i], statuses[j]] = [statuses[j]!, statuses[i]!];
  }
  return statuses.map((status, i) => {
    const type = pick(rand, PERMIT_TYPES);
    const [asset, location] = pick(rand, ASSETS[type]);
    let start: number;
    let length: number;
    switch (status) {
      case 'Expiring': start = -Math.floor(rand() * 20) - 1; length = -start + 1 + Math.floor(rand() * 29); break;
      case 'Expired': start = -60 - Math.floor(rand() * 60); length = 7 + Math.floor(rand() * 20); break;
      case 'Closed': start = -90 - Math.floor(rand() * 120); length = 3 + Math.floor(rand() * 10); break;
      case 'Pending Approval': start = 1 + Math.floor(rand() * 10); length = 2 + Math.floor(rand() * 10); break;
      default: start = -Math.floor(rand() * 30); length = -start + 31 + Math.floor(rand() * 300);
    }
    const from = addDays(REF_TODAY, start);
    const seq = 144 - i;
    return makePermit({
      id: `PER-2026-${String(seq).padStart(4, '0')}`,
      title: TITLES[type],
      type,
      asset,
      location,
      site: location,
      from: `${from}T0${7 + Math.floor(rand() * 3)}:00`,
      to: `${addDays(from, length)}T17:00`,
      status,
      contractor: pick(rand, CONTRACTORS),
      issuedBy: pick(rand, ISSUERS),
      description: pick(rand, DESCRIPTIONS[type]),
      risk: pick(rand, RISK_LEVELS),
      safety: SAFETY[type],
      workOrder: `WO-2026-${String(700 - i * 3).padStart(4, '0')}`
    });
  });
}

export const SEED_PERMITS: Permit[] = mockOnly(() => [...SEED, ...generate()], []);

export type PermitTab = 'permits' | 'requests' | 'queue' | 'expiring' | 'types' | 'reports';
export type PermitDetailTab = 'overview' | 'approvals' | 'conditions' | 'documents' | 'workorder';

export interface PermitForm {
  id: string;
  title: string;
  type: PermitType | '';
  asset: string;
  location: string;
  contractor: string;
  from: string;
  to: string;
  risk: RiskLevel | '';
  description: string;
  safety: string;
  workOrder: string;
}

export const EMPTY_PERMIT_FORM: PermitForm = {
  id: '', title: '', type: '', asset: '', location: '', contractor: '', from: '', to: '', risk: '', description: '', safety: '', workOrder: ''
};

export { SAFETY as TYPE_SAFETY, TITLES as TYPE_TITLES };
