/** Shared records and types of the Issue & Exception Engine (incident → investigation → RCA → CAPA → closure). */

export type RecType = 'Incident' | 'Defect' | 'Issue';
export type Priority = 'High' | 'Medium' | 'Low';
export type RecStatus = 'Open' | 'In Progress' | 'Pending Action' | 'Resolved' | 'Closed';
export type InvPhase = 'Investigation' | 'Analysis' | 'Audit' | 'Completed';
export type RcaStatus = 'Completed' | 'In Progress' | 'Awaiting Approval';
export type CapaType = 'Corrective' | 'Preventive';
export type CapaStatus = 'Open' | 'In Progress' | 'Completed';
export type ClosureStatus = 'Ready to Close' | 'Pending Closure' | 'Closed';
export type EvidenceKind = 'log' | 'chart' | 'photo' | 'doc' | 'pdf';

export const REC_TYPES: RecType[] = ['Incident', 'Defect', 'Issue'];
export const PRIORITIES: Priority[] = ['High', 'Medium', 'Low'];
export const REC_STATUSES: RecStatus[] = ['Open', 'In Progress', 'Pending Action', 'Resolved', 'Closed'];
export const INV_PHASES: InvPhase[] = ['Investigation', 'Analysis', 'Audit', 'Completed'];
export const RCA_STATUSES: RcaStatus[] = ['Completed', 'In Progress', 'Awaiting Approval'];
export const CAPA_TYPES: CapaType[] = ['Corrective', 'Preventive'];
export const CAPA_STATUSES: CapaStatus[] = ['Open', 'In Progress', 'Completed'];
export const CLOSURE_STATUSES: ClosureStatus[] = ['Ready to Close', 'Pending Closure', 'Closed'];

export const CATEGORIES = ['Equipment', 'Sensor', 'Data / Mapping', 'Access Control', 'Terminal', 'Time & Attendance', 'Environment', 'Tracking'];
export const PEOPLE = ['Demo Admin', 'Asif', 'Vijith', 'Vijith K', 'Gaurang', 'Syed Ali', 'Mudassar', 'Krishna', 'Hareesh', 'Prasad'];
export const LOCATIONS = ['Metal Park – Block A', 'Metal Park – Block B', 'Main Office – Gate 2', 'Warehouse 3', 'Utility Yard'];
export const INV_TYPES = ['Technical', 'Process', 'Safety', 'Data Quality'];
export const CURRENT_PHASES = ['Evidence Collection', 'Data Analysis', 'Hypothesis Testing', 'Review'];
export const VERIFY_METHODS = ['On-site Inspection', 'Remote Telemetry Check', 'Functional Test', 'Document Review'];

export interface Evidence {
  name: string;
  source: string;
  addedOn: string;
  kind: EvidenceKind;
}

export interface Investigation {
  phase: InvPhase;
  owner: string;
  /** datetime-local value, e.g. 2026-11-27T10:35 */
  startTime: string;
  type: string;
  severity: Priority;
  currentPhase: string;
  notes: string;
  age: string;
}

export interface TimelineEntry {
  label: string;
  detail: string;
  state: 'done' | 'current' | 'todo';
}

export interface Preliminary {
  state: string;
  faultCode: string;
  temperature: string;
  pressure: string;
  runHours: string;
  observation: string;
}

export type FishboneKey = 'Man (People)' | 'Machine' | 'Method' | 'Material' | 'Measurement' | 'Environment';
export const FISHBONE_KEYS: FishboneKey[] = ['Man (People)', 'Machine', 'Method', 'Material', 'Measurement', 'Environment'];

export interface Why {
  q: string;
  a: string;
}

export interface Rca {
  id: string;
  status: RcaStatus;
  owner: string;
  date: string;
  closureDate: string;
  fishbone: Record<FishboneKey, string[]>;
  whys: Why[];
  rootCause: string;
  downtime: string;
  impact: string;
  recurrenceRisk: string;
}

export interface CapaTask {
  label: string;
  owner: string;
  done: boolean;
}

export interface Capa {
  id: string;
  title: string;
  type: CapaType;
  priority: Priority;
  status: CapaStatus;
  /** ISO date, e.g. 2026-11-30 */
  due: string;
  owner: string;
  description: string;
  tasks: CapaTask[];
  effectiveness: number;
  observationDays: number;
  recurrence: string;
}

export interface Attachment {
  name: string;
  size: string;
  kind: EvidenceKind;
}

export interface Approval {
  role: string;
  name: string;
  state: 'Approved' | 'Pending';
  on: string;
}

export interface Closure {
  capaStatus: 'Completed' | 'In Progress';
  resolution: 'Resolved' | 'Under Validation';
  status: ClosureStatus;
  summary: string;
  method: string;
  verifiedBy: string;
  /** datetime-local value */
  verifiedOn: string;
  remarks: string;
  openedOn: string;
  closedOn: string;
  totalTime: string;
  slaStatus: 'Within SLA' | 'Breached';
  attachments: Attachment[];
  approvals: Approval[];
}

export interface HistoryEntry {
  at: string;
  text: string;
  by: string;
}

export interface IeeRecord {
  ref: string;
  title: string;
  type: RecType;
  category: string;
  priority: Priority;
  status: RecStatus;
  /** Minutes left to the SLA target; null once resolved */
  slaMins: number | null;
  assignee: string;
  updated: string;
  asset: string;
  location: string;
  reportedBy: string;
  createdOn: string;
  slaDue: string;
  description: string;
  history: HistoryEntry[];
  inv?: Investigation;
  evidence?: Evidence[];
  timeline?: TimelineEntry[];
  prelim?: Preliminary;
  rca?: Rca;
  capa?: Capa;
  closure?: Closure;
}

const fb = (man: string[], machine: string[], method: string[], material: string[], measurement: string[], environment: string[]): Record<FishboneKey, string[]> => ({
  'Man (People)': man,
  Machine: machine,
  Method: method,
  Material: material,
  Measurement: measurement,
  Environment: environment
});

const approvals = (done: boolean): Approval[] => [
  { role: 'Asset Owner', name: 'Demo Admin', state: 'Approved', on: '30 Nov 2026 10:44' },
  { role: 'Maintenance Manager', name: 'Syed Ali', state: done ? 'Approved' : 'Pending', on: done ? '30 Nov 2026 10:48' : '' },
  { role: 'Quality / HSE', name: 'Gaurang', state: 'Pending', on: '' }
];

export const SEED_RECORDS: IeeRecord[] = [
  {
    ref: 'INC-100478', title: 'Compressor stopped unexpectedly', type: 'Incident', category: 'Equipment', priority: 'High', status: 'In Progress',
    slaMins: 84, assignee: 'Asif', updated: '27 Nov 10:24', asset: 'CMP-00145 (Air Compressor)', location: 'Metal Park – Block B',
    reportedBy: 'Demo Admin', createdOn: '27 Nov 2026 10:24', slaDue: '27 Nov 2026 11:48',
    description: 'Compressor CMP-00145 stopped unexpectedly at 10:20. Please investigate and restore.',
    history: [
      { at: '27 Nov 2026 10:24', text: 'Incident created', by: 'Demo Admin' },
      { at: '27 Nov 2026 10:30', text: 'Assigned to Asif', by: 'System' },
      { at: '27 Nov 2026 10:35', text: 'Investigation started', by: 'Demo Admin' }
    ],
    inv: { phase: 'Investigation', owner: 'Demo Admin', startTime: '2026-11-27T10:35', type: 'Technical', severity: 'High', currentPhase: 'Evidence Collection', notes: 'Collecting device logs, IoT telemetry and power data. Checking for overheat, pressure and fault codes.', age: '2h 15m' },
    evidence: [
      { name: 'Device Event Logs', source: 'IoT Platform', addedOn: '27 Nov 10:38', kind: 'pdf' },
      { name: 'Telemetry Trend (Pressure)', source: 'Sensor Data', addedOn: '27 Nov 10:40', kind: 'chart' },
      { name: 'Site Technician Photos', source: 'Mobile App', addedOn: '27 Nov 10:52', kind: 'photo' },
      { name: 'Configuration Snapshot', source: 'Asset System', addedOn: '27 Nov 11:00', kind: 'doc' }
    ],
    timeline: [
      { label: 'Investigation Started', detail: '27 Nov 2026 10:35 – By Demo Admin', state: 'done' },
      { label: 'Evidence Collected', detail: '27 Nov 2026 10:52 – Logs, telemetry, photos', state: 'done' },
      { label: 'Analysis In Progress', detail: '27 Nov 2026 11:10 – Reviewing trends & codes', state: 'current' },
      { label: 'RCA & Recommendations (Next)', detail: 'Pending', state: 'todo' }
    ],
    prelim: { state: 'Stopped', faultCode: 'F-217 (Overheat)', temperature: '98.5 (↑ High)', pressure: '7.6 (Normal)', runHours: '1,246 hrs', observation: 'Possible overheat due to high load. RCA in progress.' },
    rca: {
      id: 'RCA-100478', status: 'Completed', owner: 'Demo Admin', date: '27 Nov 2026 14:20', closureDate: '30 Nov 2026 16:05',
      fishbone: fb(['Incorrect operation', 'Insufficient training'], ['High temperature', 'Worn-out component', 'Poor maintenance'], ['No preventive check', 'SOP not followed'],
        ['Low quality part', 'Delayed replacement'], ['Sensor misreading', 'No calibration'], ['High ambient heat', 'Poor ventilation']),
      whys: [
        { q: 'Why did the compressor stop?', a: 'It overheated and triggered a safety shutdown.' },
        { q: 'Why did it overheat?', a: 'Cooling was insufficient.' },
        { q: 'Why was cooling insufficient?', a: 'The air filter was clogged.' },
        { q: 'Why was the filter clogged?', a: 'It was not replaced as per schedule.' },
        { q: 'Why was the replacement missed?', a: 'Preventive maintenance schedule was not monitored.' }
      ],
      rootCause: 'Preventive maintenance schedule for air filter replacement was not effectively monitored and executed.',
      downtime: '2 hrs 10 min', impact: '~ 3.4%', recurrenceRisk: 'Low (with CAPA)'
    },
    capa: {
      id: 'CAPA-100478', title: 'Replace air filter & update maintenance schedule', type: 'Corrective', priority: 'High', status: 'In Progress', due: '2026-11-30', owner: 'Demo Admin',
      description: 'Replace the air filter, clean the intake area and update the preventive maintenance schedule to avoid recurrence.',
      tasks: [
        { label: 'Replace air filter on CMP-00145', owner: 'Asif', done: true },
        { label: 'Clean intake area and ducting', owner: 'Asif', done: true },
        { label: 'Update PM schedule (filter every 500 hrs)', owner: 'Demo Admin', done: false },
        { label: 'Add overheat alert to IoT rules', owner: 'Vijith', done: false }
      ],
      effectiveness: 93.4, observationDays: 30, recurrence: '2 (-78%)'
    },
    closure: {
      capaStatus: 'Completed', resolution: 'Resolved', status: 'Ready to Close',
      summary: 'Compressor restarted after replacing air filter and updating maintenance schedule.', method: 'On-site Inspection', verifiedBy: 'Vijith K',
      verifiedOn: '2026-11-30T10:40', remarks: 'Issue resolved and verified. No further action required.',
      openedOn: '27 Nov 2026 10:35', closedOn: '30 Nov 2026 10:50', totalTime: '3 days 15 min', slaStatus: 'Within SLA',
      attachments: [
        { name: 'After_Service_Photo.jpg', size: '2.1 MB', kind: 'photo' },
        { name: 'Maintenance_Report.pdf', size: '1.3 MB', kind: 'pdf' },
        { name: 'Test_Validation.pdf', size: '0.9 MB', kind: 'pdf' }
      ],
      approvals: approvals(true)
    }
  },
  {
    ref: 'DEF-100331', title: 'Vibration sensor reading out of range', type: 'Defect', category: 'Sensor', priority: 'Medium', status: 'Open',
    slaMins: 250, assignee: 'Vijith', updated: '27 Nov 09:40', asset: 'VBS-00412 (Vibration Sensor)', location: 'Metal Park – Block A',
    reportedBy: 'Vijith', createdOn: '27 Nov 2026 09:40', slaDue: '27 Nov 2026 13:50',
    description: 'Vibration sensor VBS-00412 is reporting values above the configured range on Pump P-07.',
    history: [
      { at: '27 Nov 2026 09:40', text: 'Defect created from IoT alert', by: 'System' },
      { at: '27 Nov 2026 09:55', text: 'Analysis started', by: 'Vijith' }
    ],
    inv: { phase: 'Analysis', owner: 'Vijith', startTime: '2026-11-27T09:55', type: 'Technical', severity: 'Medium', currentPhase: 'Data Analysis', notes: 'Comparing sensor readings with a handheld analyser on Pump P-07.', age: '4h 10m' },
    evidence: [
      { name: 'Vibration Trend (7 days)', source: 'Sensor Data', addedOn: '27 Nov 10:05', kind: 'chart' },
      { name: 'Handheld Analyser Readings', source: 'Mobile App', addedOn: '27 Nov 11:20', kind: 'doc' }
    ],
    timeline: [
      { label: 'Investigation Started', detail: '27 Nov 2026 09:55 – By Vijith', state: 'done' },
      { label: 'Evidence Collected', detail: '27 Nov 2026 11:20 – Trend and analyser readings', state: 'done' },
      { label: 'Analysis In Progress', detail: '27 Nov 2026 11:40 – Comparing readings', state: 'current' },
      { label: 'RCA & Recommendations (Next)', detail: 'Pending', state: 'todo' }
    ],
    prelim: { state: 'Running', faultCode: 'S-104 (Out of range)', temperature: '61.2 (Normal)', pressure: '4.1 (Normal)', runHours: '3,980 hrs', observation: 'Sensor drift suspected; mechanical readings normal.' },
    rca: {
      id: 'RCA-100331', status: 'Completed', owner: 'Vijith', date: '28 Nov 2026 11:10', closureDate: '29 Nov 2026 15:30',
      fishbone: fb(['Sensor installed off-axis'], ['Loose mounting bracket'], ['No calibration interval set'], ['Ageing sensor element'], ['Uncalibrated since install', 'No reference check'], ['Heavy floor vibration']),
      whys: [
        { q: 'Why was the reading out of range?', a: 'The sensor reported inflated amplitudes.' },
        { q: 'Why were amplitudes inflated?', a: 'The sensor had drifted.' },
        { q: 'Why had it drifted?', a: 'It was never recalibrated.' },
        { q: 'Why was it not recalibrated?', a: 'No calibration interval was configured.' },
        { q: 'Why was no interval configured?', a: 'Sensor onboarding checklist missed calibration.' }
      ],
      rootCause: 'Sensor calibration interval was not configured during onboarding, leading to drift.',
      downtime: '0 hrs', impact: '~ 0.5%', recurrenceRisk: 'Low (with CAPA)'
    },
    capa: {
      id: 'CAPA-100331', title: 'Calibrate vibration sensor and retest', type: 'Corrective', priority: 'Medium', status: 'Open', due: '2026-12-05', owner: 'Vijith',
      description: 'Calibrate VBS-00412 against a reference analyser, retest and set a 6-month calibration interval.',
      tasks: [
        { label: 'Calibrate VBS-00412', owner: 'Vijith', done: false },
        { label: 'Retest and compare readings', owner: 'Vijith', done: false },
        { label: 'Set 6-month calibration interval', owner: 'Demo Admin', done: false }
      ],
      effectiveness: 88.5, observationDays: 30, recurrence: '1 (-50%)'
    },
    closure: {
      capaStatus: 'Completed', resolution: 'Resolved', status: 'Ready to Close',
      summary: 'Sensor recalibrated and readings validated against reference analyser.', method: 'Functional Test', verifiedBy: 'Demo Admin',
      verifiedOn: '2026-11-30T09:15', remarks: 'Readings within range for 48 hours.',
      openedOn: '27 Nov 2026 09:40', closedOn: '–', totalTime: '–', slaStatus: 'Within SLA',
      attachments: [{ name: 'Calibration_Certificate.pdf', size: '0.6 MB', kind: 'pdf' }],
      approvals: approvals(false)
    }
  },
  {
    ref: 'ISS-100290', title: 'Incorrect asset location on map', type: 'Issue', category: 'Data / Mapping', priority: 'Low', status: 'Open',
    slaMins: 1800, assignee: 'Gaurang', updated: '26 Nov 18:12', asset: 'FRK-00021 (Forklift)', location: 'Warehouse 3',
    reportedBy: 'Krishna', createdOn: '26 Nov 2026 18:12', slaDue: '28 Nov 2026 18:12',
    description: 'Forklift FRK-00021 shows in Block A on the site map while it is parked in Warehouse 3.',
    history: [{ at: '26 Nov 2026 18:12', text: 'Issue reported from mobile app', by: 'Krishna' }],
    inv: { phase: 'Investigation', owner: 'Gaurang', startTime: '2026-11-26T18:30', type: 'Data Quality', severity: 'Low', currentPhase: 'Evidence Collection', notes: 'Checking last BLE gateway pings and mobile app location edits.', age: '1d 6h' },
    evidence: [{ name: 'Gateway Ping Export', source: 'IoT Platform', addedOn: '26 Nov 18:40', kind: 'doc' }],
    timeline: [
      { label: 'Investigation Started', detail: '26 Nov 2026 18:30 – By Gaurang', state: 'done' },
      { label: 'Evidence Collected', detail: 'In progress', state: 'current' },
      { label: 'Analysis In Progress', detail: 'Pending', state: 'todo' },
      { label: 'RCA & Recommendations (Next)', detail: 'Pending', state: 'todo' }
    ],
    prelim: { state: 'Idle', faultCode: '–', temperature: '–', pressure: '–', runHours: '812 hrs', observation: 'Manual location edit overrides gateway position.' },
    rca: {
      id: 'RCA-100290', status: 'In Progress', owner: 'Gaurang', date: '28 Nov 2026 10:00', closureDate: '–',
      fishbone: fb(['Manual edit without check'], ['Gateway offline in Warehouse 3'], ['No location validation rule'], ['–'], ['Stale last-seen timestamp'], ['Metal racks block BLE signal']),
      whys: [
        { q: 'Why is the location wrong?', a: 'A manual edit set it to Block A.' },
        { q: 'Why was a manual edit accepted?', a: 'The app has no validation against gateway data.' },
        { q: 'Why is there no validation?', a: 'It was not in the mobile app scope.' },
        { q: 'Why was it out of scope?', a: 'Location rules were not defined.' },
        { q: 'Why were rules not defined?', a: 'No owner for location master data.' }
      ],
      rootCause: 'Mobile app accepts manual location edits without validating against gateway data.',
      downtime: '0 hrs', impact: 'None', recurrenceRisk: 'Medium'
    },
    capa: {
      id: 'CAPA-100290', title: 'Add asset location validation in mobile app', type: 'Preventive', priority: 'Medium', status: 'In Progress', due: '2026-12-10', owner: 'Gaurang',
      description: 'Validate manual location edits against the latest gateway position and require a reason for overrides.',
      tasks: [
        { label: 'Define location validation rule', owner: 'Gaurang', done: true },
        { label: 'Implement check in mobile app', owner: 'Krishna', done: false }
      ],
      effectiveness: 0, observationDays: 30, recurrence: '–'
    },
    closure: {
      capaStatus: 'In Progress', resolution: 'Under Validation', status: 'Pending Closure',
      summary: '', method: '', verifiedBy: '', verifiedOn: '', remarks: '',
      openedOn: '26 Nov 2026 18:12', closedOn: '–', totalTime: '–', slaStatus: 'Within SLA',
      attachments: [], approvals: approvals(false)
    }
  },
  {
    ref: 'INC-100276', title: 'Access door not responding', type: 'Incident', category: 'Access Control', priority: 'High', status: 'In Progress',
    slaMins: 125, assignee: 'Syed Ali', updated: '26 Nov 16:30', asset: 'ACD-00033 (Access Door)', location: 'Main Office – Gate 2',
    reportedBy: 'Hareesh', createdOn: '26 Nov 2026 16:30', slaDue: '26 Nov 2026 20:30',
    description: 'Access door at Gate 2 does not respond to card swipes.',
    history: [
      { at: '26 Nov 2026 16:30', text: 'Incident created', by: 'Hareesh' },
      { at: '26 Nov 2026 16:45', text: 'Controller audit started', by: 'Syed Ali' }
    ],
    inv: { phase: 'Audit', owner: 'Syed Ali', startTime: '2026-11-26T16:45', type: 'Technical', severity: 'High', currentPhase: 'Review', notes: 'Door controller audit trail under review; lock relay tested.', age: '2h 05m' },
    evidence: [
      { name: 'Controller Audit Trail', source: 'Access System', addedOn: '26 Nov 16:52', kind: 'log' },
      { name: 'Door Relay Test', source: 'Mobile App', addedOn: '26 Nov 17:20', kind: 'photo' }
    ],
    timeline: [
      { label: 'Investigation Started', detail: '26 Nov 2026 16:45 – By Syed Ali', state: 'done' },
      { label: 'Evidence Collected', detail: '26 Nov 2026 17:20 – Audit trail, relay test', state: 'done' },
      { label: 'Analysis In Progress', detail: '26 Nov 2026 17:40 – Audit review', state: 'done' },
      { label: 'RCA & Recommendations (Next)', detail: 'In progress', state: 'current' }
    ],
    prelim: { state: 'Faulted', faultCode: 'D-031 (Relay)', temperature: '–', pressure: '–', runHours: '–', observation: 'Lock relay failed after firmware update.' },
    rca: {
      id: 'RCA-100276', status: 'Completed', owner: 'Syed Ali', date: '27 Nov 2026 09:30', closureDate: '28 Nov 2026 12:00',
      fishbone: fb(['Update applied without test'], ['Relay fatigue'], ['No post-update health check'], ['–'], ['No door state monitoring'], ['Dust at gate']),
      whys: [
        { q: 'Why did the door not respond?', a: 'The lock relay did not energise.' },
        { q: 'Why did the relay not energise?', a: 'Firmware reset the relay timing.' },
        { q: 'Why was the timing reset?', a: 'Update applied default parameters.' },
        { q: 'Why were defaults not restored?', a: 'No post-update checklist.' },
        { q: 'Why was there no checklist?', a: 'Door health checks were never defined.' }
      ],
      rootCause: 'Firmware update reset relay timing and no door health check exists after updates.',
      downtime: '3 hrs 40 min', impact: 'Gate 2 closed', recurrenceRisk: 'Low (with CAPA)'
    },
    capa: {
      id: 'CAPA-100276', title: 'Implement door health check and auto alert', type: 'Preventive', priority: 'High', status: 'Open', due: '2026-12-12', owner: 'Syed Ali',
      description: 'Add a scheduled door health check and an auto alert when the door state does not change after a valid swipe.',
      tasks: [
        { label: 'Define door health check', owner: 'Syed Ali', done: false },
        { label: 'Configure auto alert rule', owner: 'Vijith', done: false }
      ],
      effectiveness: 0, observationDays: 30, recurrence: '–'
    },
    closure: {
      capaStatus: 'Completed', resolution: 'Resolved', status: 'Ready to Close',
      summary: 'Relay timing restored and door tested with 20 swipes.', method: 'Functional Test', verifiedBy: 'Hareesh',
      verifiedOn: '2026-11-28T12:30', remarks: 'Door operating normally.',
      openedOn: '26 Nov 2026 16:30', closedOn: '–', totalTime: '–', slaStatus: 'Within SLA',
      attachments: [{ name: 'Door_Test_Log.pdf', size: '0.4 MB', kind: 'pdf' }],
      approvals: approvals(false)
    }
  },
  {
    ref: 'DEF-100265', title: 'Face terminal camera blurred', type: 'Defect', category: 'Terminal', priority: 'Medium', status: 'Pending Action',
    slaMins: 380, assignee: 'Mudassar', updated: '26 Nov 14:18', asset: 'FTT-00008 (Face Terminal)', location: 'Main Office – Gate 2',
    reportedBy: 'Krishna', createdOn: '26 Nov 2026 14:18', slaDue: '27 Nov 2026 14:18',
    description: 'Face terminal FTT-00008 fails recognition because the camera image is blurred.',
    history: [
      { at: '26 Nov 2026 14:18', text: 'Defect created', by: 'Krishna' },
      { at: '26 Nov 2026 15:00', text: 'Waiting for lens cleaning kit', by: 'Mudassar' }
    ],
    inv: { phase: 'Investigation', owner: 'Mudassar', startTime: '2026-11-26T14:40', type: 'Technical', severity: 'Medium', currentPhase: 'Hypothesis Testing', notes: 'Lens smudge vs. focus fault; cleaning test scheduled.', age: '6h 20m' },
    evidence: [{ name: 'Camera Snapshot', source: 'Terminal', addedOn: '26 Nov 14:30', kind: 'photo' }],
    timeline: [
      { label: 'Investigation Started', detail: '26 Nov 2026 14:40 – By Mudassar', state: 'done' },
      { label: 'Evidence Collected', detail: '26 Nov 2026 14:30 – Snapshot', state: 'done' },
      { label: 'Analysis In Progress', detail: 'Cleaning test scheduled', state: 'current' },
      { label: 'RCA & Recommendations (Next)', detail: 'Pending', state: 'todo' }
    ],
    prelim: { state: 'Running', faultCode: 'C-012 (Image quality)', temperature: '34.0 (Normal)', pressure: '–', runHours: '6,120 hrs', observation: 'Dust film on lens; no focus error logged.' },
    rca: {
      id: 'RCA-100265', status: 'Completed', owner: 'Mudassar', date: '26 Nov 2026 17:00', closureDate: '27 Nov 2026 10:00',
      fishbone: fb(['Cleaning not assigned'], ['Exposed lens'], ['PM checklist lacks lens cleaning'], ['No lens cover'], ['No image quality KPI'], ['Dusty entrance']),
      whys: [
        { q: 'Why was the camera blurred?', a: 'A dust film covered the lens.' },
        { q: 'Why was there dust?', a: 'The terminal faces a dusty entrance.' },
        { q: 'Why was it not cleaned?', a: 'Lens cleaning is not in the PM checklist.' },
        { q: 'Why is it not in the checklist?', a: 'The checklist predates face terminals.' },
        { q: 'Why was it not updated?', a: 'No review cycle for PM checklists.' }
      ],
      rootCause: 'PM checklist does not include lens cleaning for face terminals.',
      downtime: '1 hr 20 min', impact: 'Manual attendance', recurrenceRisk: 'Low (with CAPA)'
    },
    capa: {
      id: 'CAPA-100265', title: 'Review and update PM checklist', type: 'Preventive', priority: 'Low', status: 'Completed', due: '2026-11-20', owner: 'Mudassar',
      description: 'Add weekly lens cleaning to the face terminal PM checklist and review all terminal checklists.',
      tasks: [
        { label: 'Add lens cleaning step', owner: 'Mudassar', done: true },
        { label: 'Review terminal checklists', owner: 'Krishna', done: true }
      ],
      effectiveness: 96.0, observationDays: 30, recurrence: '0 (-100%)'
    },
    closure: {
      capaStatus: 'Completed', resolution: 'Resolved', status: 'Ready to Close',
      summary: 'Lens cleaned and PM checklist updated; recognition rate back to 99%.', method: 'Remote Telemetry Check', verifiedBy: 'Krishna',
      verifiedOn: '2026-11-27T11:00', remarks: '',
      openedOn: '26 Nov 2026 14:18', closedOn: '–', totalTime: '–', slaStatus: 'Within SLA',
      attachments: [{ name: 'Recognition_Report.pdf', size: '0.7 MB', kind: 'pdf' }],
      approvals: approvals(false)
    }
  },
  {
    ref: 'ISS-100254', title: 'Duplicate attendance record', type: 'Issue', category: 'Time & Attendance', priority: 'Low', status: 'Resolved',
    slaMins: null, assignee: 'Krishna', updated: '26 Nov 11:05', asset: 'FTT-00004 (Face Terminal)', location: 'Metal Park – Block A',
    reportedBy: 'Hareesh', createdOn: '25 Nov 2026 09:12', slaDue: '27 Nov 2026 09:12',
    description: 'Two punches recorded for the same employee within one minute.',
    history: [{ at: '26 Nov 2026 11:05', text: 'Resolved – duplicate removed', by: 'Krishna' }]
  },
  {
    ref: 'INC-100241', title: 'Water quality sensor offline', type: 'Incident', category: 'Environment', priority: 'High', status: 'Open',
    slaMins: 230, assignee: 'Hareesh', updated: '25 Nov 17:27', asset: 'WQS-00017 (Water Quality Sensor)', location: 'Utility Yard',
    reportedBy: 'System', createdOn: '25 Nov 2026 17:27', slaDue: '25 Nov 2026 21:27',
    description: 'Water quality sensor WQS-00017 stopped sending data.',
    history: [{ at: '25 Nov 2026 17:27', text: 'Incident created from IoT heartbeat alert', by: 'System' }]
  },
  {
    ref: 'DEF-100233', title: 'Damaged BLE beacon housing', type: 'Defect', category: 'Tracking', priority: 'Medium', status: 'Resolved',
    slaMins: null, assignee: 'Prasad', updated: '25 Nov 14:02', asset: 'BLE-00391 (BLE Beacon)', location: 'Warehouse 3',
    reportedBy: 'Prasad', createdOn: '24 Nov 2026 10:00', slaDue: '26 Nov 2026 10:00',
    description: 'Beacon housing cracked; beacon replaced.',
    history: [{ at: '25 Nov 2026 14:02', text: 'Resolved – beacon replaced', by: 'Prasad' }]
  }
];

/** Monthly trend for the Reports tab (Jun → Nov 2026) */
export const TREND_LABELS = ['Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'];
export const TREND_REPORTED = [372, 398, 415, 402, 431, 400];
export const TREND_CLOSED = [351, 380, 409, 396, 420, 412];

/** Pressure / temperature trend shown on the Analysis & Evidence tab */
export const TELEMETRY_LABELS = ['09:40', '09:50', '10:00', '10:10', '10:20', '10:30'];
export const TELEMETRY_TEMP = [72.4, 78.9, 85.3, 92.1, 98.5, 64.0];
export const TELEMETRY_PRESSURE = [7.4, 7.5, 7.6, 7.6, 7.6, 0.4];
