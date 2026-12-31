/** Sample data of the Non-Conformance page. The first six NCs are the ones in the design; the rest are generated. */
import { Tone } from '../../../kit';
import { Cm2Doc, Cm2Event, REF_TODAY, addDays, pick, seeded } from '../cm2-common';
import { rdIso, mockOnly } from 'shared-ui';

export type NcStatus = 'Open' | 'In Progress' | 'Overdue' | 'Closed';
export type Severity = 'High' | 'Medium' | 'Low';
export type NcKind = 'extinguisher' | 'gauge' | 'signage' | 'tag' | 'permit' | 'maintenance' | 'electrical' | 'ppe';
export type SourceType = 'Asset Audit' | 'Internal Audit' | 'Regulatory Inspection' | 'Safety Walk' | 'Calibration Check' | 'Self-Report';

export interface Nc {
  id: string;
  /** Live data only: the record's own id, and whether the parts the list leaves out are there (attachments, history) */
  key?: string;
  loaded?: boolean;
  title: string;
  description: string;
  kind: NcKind;
  category: string;
  severity: Severity;
  /** ISO date-time */
  raisedOn: string;
  due: string;
  status: NcStatus;
  closedOn: string;
  asset: string;
  location: string;
  sourceType: SourceType;
  sourceRef: string;
  raisedBy: string;
  /** Text on the photo label, e.g. "EXPIRY : NOV 2026" */
  photoTag: string;
  rootCause: { method: string; cause: string; factors: string[] };
  capa: { action: string; owner: string; due: string; progress: number };
  /** Closure checklist, same order as CLOSURE_STEPS */
  checklist: boolean[];
  attachments: Cm2Doc[];
  history: Cm2Event[];
}

export const NC_STATUSES: NcStatus[] = ['Open', 'In Progress', 'Overdue', 'Closed'];
export const SEVERITIES: Severity[] = ['High', 'Medium', 'Low'];
export const NC_CATEGORIES = ['Safety', 'Calibration', 'HSE', 'Asset Control', 'Regulatory', 'Maintenance'];
export const SOURCE_TYPES: SourceType[] = ['Asset Audit', 'Internal Audit', 'Regulatory Inspection', 'Safety Walk', 'Calibration Check', 'Self-Report'];
export const NC_LOCATIONS = mockOnly(() => ['Riverside Plant – Production Hall', 'Central Warehouse – Dock Area', 'Riverside Plant – Utility Block', 'Zone B', 'Riverside Plant – Pump Room', 'Central Warehouse – Bay 1', 'Tech Park Office – Floor 1'], []);
export const PEOPLE = mockOnly(() => ['Auditor – Neha K.', 'Meera I.', 'Kabir S.', 'Meera I.', 'Isha V.', 'Demo Admin'], []);
export const RCA_METHODS = ['5 Whys', 'Fishbone (Ishikawa)', 'Fault Tree', 'Pareto'];
export const CLOSURE_STEPS = ['Replacement completed', 'Certificate / inspection updated', 'Record updated in Asset360', 'Verify & close NC'];

export const CATEGORY_TONES: Record<string, Tone> = {
  Safety: 'purple', Calibration: 'blue', HSE: 'green', 'Asset Control': 'blue', Regulatory: 'purple', Maintenance: 'green'
};
export const SEVERITY_TONES: Record<Severity, Tone> = { High: 'red', Medium: 'amber', Low: 'blue' };
export const STATUS_TONES: Record<NcStatus, Tone> = { Open: 'blue', 'In Progress': 'purple', Overdue: 'red', Closed: 'green' };

function docsFor(id: string, date: string): Cm2Doc[] {
  return [
    { name: `${id}_Photo_1.jpg`, size: '2.1 MB', date },
    { name: `${id}_Audit_Checklist.pdf`, size: '640 KB', date },
    { name: `${id}_Evidence_Note.docx`, size: '120 KB', date }
  ];
}

export function makeNc(p: Omit<Nc, 'attachments' | 'history' | 'checklist' | 'closedOn' | 'photoTag'> & Partial<Pick<Nc, 'checklist' | 'closedOn' | 'photoTag'>>): Nc {
  const day = p.raisedOn.slice(0, 10);
  const closed = p.status === 'Closed';
  return {
    closedOn: '',
    photoTag: '',
    checklist: CLOSURE_STEPS.map(() => closed),
    ...p,
    attachments: docsFor(p.id, day),
    history: [
      ...(closed ? [{ date: p.closedOn || p.due, text: 'NC verified and closed', by: 'Compliance Team' }] : []),
      ...(p.status === 'In Progress' || closed ? [{ date: addDays(day, 1), text: `CAPA assigned to ${p.capa.owner}`, by: 'Compliance Team' }] : []),
      { date: day, text: `NC raised from ${p.sourceRef}`, by: p.raisedBy }
    ]
  };
}

const SEED: Nc[] = [
  makeNc({
    id: 'NC-2026-0087', title: 'Fire Extinguisher Expired', description: 'Fire extinguisher expired', kind: 'extinguisher', category: 'Safety', severity: 'High',
    raisedOn: rdIso('2026-11-18T10:24'), due: rdIso('2026-11-25'), status: 'In Progress', asset: 'AST-0033', location: 'Riverside Plant – Production Hall', sourceType: 'Asset Audit',
    sourceRef: 'Asset Audit (AUD-0345)', raisedBy: 'Auditor – Neha K.', photoTag: 'EXPIRY : NOV 2026',
    rootCause: { method: '5 Whys', cause: 'Expiry reminder was not configured for the extinguisher after it was relocated to Block A.', factors: ['Asset relocation', 'Missing reminder'] },
    capa: { action: 'Replace the expired fire extinguisher with a valid, certified unit and update records.', owner: 'Meera I.', due: rdIso('2026-11-25'), progress: 50 },
    checklist: [true, false, false, false]
  }),
  makeNc({
    id: 'NC-2026-0088', title: 'Calibration Overdue – Flow Meter', description: 'Calibration overdue – flow meter', kind: 'gauge', category: 'Calibration', severity: 'Medium',
    raisedOn: rdIso('2026-11-18T14:10'), due: rdIso('2026-11-28'), status: 'Open', asset: 'AST-0004', location: 'Riverside Plant – Pump Room', sourceType: 'Calibration Check',
    sourceRef: 'Calibration Check (CAL-0219)', raisedBy: 'Isha V.', photoTag: 'CAL DUE : OCT 2026',
    rootCause: { method: '5 Whys', cause: '', factors: [] },
    capa: { action: 'Send the flow meter to the accredited lab for calibration and update the certificate.', owner: 'Kabir S.', due: rdIso('2026-11-28'), progress: 0 }
  }),
  makeNc({
    id: 'NC-2026-0089', title: 'Missing Safety Signage in Zone B', description: 'Missing safety signage in Zone B', kind: 'signage', category: 'HSE', severity: 'Medium',
    raisedOn: rdIso('2026-11-17T09:40'), due: rdIso('2026-11-24'), status: 'In Progress', asset: 'Zone B', location: 'Zone B', sourceType: 'Safety Walk',
    sourceRef: 'Safety Walk (SW-0112)', raisedBy: 'Meera I.',
    rootCause: { method: 'Fishbone (Ishikawa)', cause: 'Signage removed during painting works and not reinstated.', factors: ['Contractor works', 'No handover check'] },
    capa: { action: 'Install hazard and emergency exit signage in Zone B and add signage to the handover checklist.', owner: 'Meera I.', due: rdIso('2026-11-24'), progress: 60 },
    checklist: [true, true, false, false]
  }),
  makeNc({
    id: 'NC-2026-0090', title: 'Asset Not Tagged (Pump P-102)', description: 'Asset not tagged (Pump P-102)', kind: 'tag', category: 'Asset Control', severity: 'Low',
    raisedOn: rdIso('2026-11-16T11:05'), due: rdIso('2026-11-23'), status: 'Open', asset: 'P-102', location: 'Riverside Plant – Pump Room', sourceType: 'Asset Audit',
    sourceRef: 'Asset Audit (AUD-0345)', raisedBy: 'Auditor – Neha K.',
    rootCause: { method: '5 Whys', cause: '', factors: [] },
    capa: { action: 'Print and fix an RFID asset tag on Pump P-102 and verify it in Asset360.', owner: 'Kabir S.', due: rdIso('2026-11-23'), progress: 0 }
  }),
  makeNc({
    id: 'NC-2026-0091', title: 'Permit Not Available on Site', description: 'Permit not available on site', kind: 'permit', category: 'Regulatory', severity: 'High',
    raisedOn: rdIso('2026-11-15T08:30'), due: rdIso('2026-11-22'), status: 'Overdue', asset: 'Boiler-01', location: 'Riverside Plant – Utility Block', sourceType: 'Regulatory Inspection',
    sourceRef: 'Regulatory Inspection (RI-0031)', raisedBy: 'Meera I.',
    rootCause: { method: '5 Whys', cause: 'Permit copy kept in the site office instead of at the work point.', factors: ['Procedure not followed'] },
    capa: { action: 'Display the hot work permit at the work point and brief supervisors on permit display rules.', owner: 'Meera I.', due: rdIso('2026-11-22'), progress: 20 }
  }),
  makeNc({
    id: 'NC-2026-0092', title: 'Incomplete Maintenance Record', description: 'Incomplete maintenance record', kind: 'maintenance', category: 'Maintenance', severity: 'Medium',
    raisedOn: rdIso('2026-11-14T15:20'), due: rdIso('2026-11-21'), status: 'In Progress', asset: 'Chiller CH-3', location: 'Tech Park Office – Floor 1', sourceType: 'Internal Audit',
    sourceRef: 'Internal Audit (IA-0087)', raisedBy: 'Isha V.',
    rootCause: { method: '5 Whys', cause: 'Technician closed the work order without filling the checklist.', factors: ['Mobile app sync issue'] },
    capa: { action: 'Complete the missing PM checklist entries and make the checklist mandatory before closing work orders.', owner: 'Kabir S.', due: rdIso('2026-11-21'), progress: 75 },
    checklist: [true, true, true, false]
  })
];

const GEN_TEMPLATES: { title: string; kind: NcKind; category: string; action: string }[] = [
  { title: 'Fire Extinguisher Pressure Low', kind: 'extinguisher', category: 'Safety', action: 'Recharge or replace the extinguisher and update the inspection tag.' },
  { title: 'Emergency Light Not Working', kind: 'electrical', category: 'Safety', action: 'Replace the battery pack and test the emergency light.' },
  { title: 'Gauge Calibration Expired', kind: 'gauge', category: 'Calibration', action: 'Calibrate the gauge and upload the calibration certificate.' },
  { title: 'PPE Not Worn in Restricted Area', kind: 'ppe', category: 'HSE', action: 'Conduct a toolbox talk and add PPE checks at the area entry.' },
  { title: 'Spill Kit Missing', kind: 'signage', category: 'HSE', action: 'Place a stocked spill kit and add it to the weekly HSE checklist.' },
  { title: 'Asset Tag Damaged', kind: 'tag', category: 'Asset Control', action: 'Replace the asset tag and re-verify the asset location.' },
  { title: 'Asset Found at Wrong Location', kind: 'tag', category: 'Asset Control', action: 'Update the asset location in Asset360 and inform the custodian.' },
  { title: 'Statutory Certificate Not Displayed', kind: 'permit', category: 'Regulatory', action: 'Display the valid certificate at the equipment.' },
  { title: 'Lift Inspection Report Missing', kind: 'permit', category: 'Regulatory', action: 'Obtain the inspection report from the vendor and file it.' },
  { title: 'PM Task Skipped', kind: 'maintenance', category: 'Maintenance', action: 'Carry out the skipped PM task and review the scheduler settings.' },
  { title: 'Lubrication Record Missing', kind: 'maintenance', category: 'Maintenance', action: 'Record lubrication and update the PM checklist.' }
];
const ASSETS = ['AST-0059', 'AST-0022', 'AST-0046', 'AST-0043', 'AST-0057', 'AST-0041', 'P-104', 'CH-2', 'G-2', 'MDB-01', 'L-03'];

/**
 * Status mix of the 90 generated NCs. With the six design rows this gives the design KPIs:
 * 96 total, 62 closed, 18 in progress, 10 overdue, 6 open (on time).
 */
const GEN_MIX: [NcStatus, number][] = [['Closed', 62], ['In Progress', 15], ['Overdue', 9], ['Open', 4]];

function generate(): Nc[] {
  const rand = seeded(87);
  const statuses = GEN_MIX.flatMap(([s, n]) => Array.from({ length: n }, () => s));
  for (let i = statuses.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [statuses[i], statuses[j]] = [statuses[j]!, statuses[i]!];
  }
  return statuses.map((status, i) => {
    const t = pick(rand, GEN_TEMPLATES);
    const sourceType = pick(rand, SOURCE_TYPES);
    let raisedAgo: number;
    switch (status) {
      case 'Closed': raisedAgo = 20 + Math.floor(rand() * 160); break;
      case 'Overdue': raisedAgo = 15 + Math.floor(rand() * 40); break;
      default: raisedAgo = 1 + Math.floor(rand() * 12);
    }
    const raised = addDays(REF_TODAY, -raisedAgo);
    const due = status === 'Overdue' ? addDays(raised, 7) : addDays(raised, 7 + Math.floor(rand() * 21));
    const owner = pick(rand, PEOPLE.slice(1, 5));
    const ref = `${sourceType.split(' ').map((w) => w[0]).join('').toUpperCase()}-0${100 + Math.floor(rand() * 300)}`;
    const progress = status === 'Closed' ? 100 : status === 'Open' ? 0 : 10 * (1 + Math.floor(rand() * 8));
    const done = Math.round((progress / 100) * 3);
    return makeNc({
      id: i < 86 ? `NC-2026-${String(86 - i).padStart(4, '0')}` : `NC-2025-${String(498 - i).padStart(4, '0')}`,
      title: t.title,
      description: t.title.charAt(0) + t.title.slice(1).toLowerCase(),
      kind: t.kind,
      category: t.category,
      severity: pick(rand, ['High', 'Medium', 'Medium', 'Low'] as Severity[]),
      raisedOn: `${raised}T${String(8 + Math.floor(rand() * 9)).padStart(2, '0')}:${String(Math.floor(rand() * 60)).padStart(2, '0')}`,
      due,
      status,
      closedOn: status === 'Closed' ? addDays(raised, 3 + Math.floor(rand() * 25)) : '',
      asset: pick(rand, ASSETS),
      location: pick(rand, NC_LOCATIONS),
      sourceType,
      sourceRef: `${sourceType} (${ref})`,
      raisedBy: pick(rand, PEOPLE),
      rootCause: status === 'Open' ? { method: '5 Whys', cause: '', factors: [] } : { method: pick(rand, RCA_METHODS), cause: 'Inspection interval not followed; no reminder configured.', factors: ['Process gap'] },
      capa: { action: t.action, owner, due, progress },
      checklist: CLOSURE_STEPS.map((_, k) => status === 'Closed' || k < done)
    });
  });
}

export const SEED_NCS: Nc[] = mockOnly(() => [...SEED, ...generate()], []);

export type NcTab = 'list' | 'category' | 'source' | 'capa' | 'trends';
export type NcDetailTab = 'details' | 'root' | 'capa' | 'attachments' | 'history';

export interface NcForm {
  title: string;
  category: string;
  severity: Severity | '';
  asset: string;
  location: string;
  sourceType: SourceType | '';
  sourceRef: string;
  raisedBy: string;
  due: string;
  action: string;
  owner: string;
}

export const EMPTY_NC_FORM: NcForm = {
  title: '', category: '', severity: '', asset: '', location: '', sourceType: '', sourceRef: '', raisedBy: mockOnly(() => 'Demo Admin', ''), due: '', action: '', owner: ''
};
