import { rdLabel } from 'shared-ui';
/** Sample data of the Audit Trail page: 8 events as in the design followed by generated history (28,436 events in total). */

export type EventKind = 'user' | 'system' | 'security';
export type EventGroup = 'change' | 'access' | 'login' | 'system';

export interface FieldChange {
  field: string;
  prev: string;
  next: string;
}

export interface AuditEvent {
  /** The service's own key; event IDs can repeat */
  key?: string;
  id: string;
  /** Epoch ms */
  ts: number;
  user: string;
  module: string;
  action: string;
  record: string;
  details: string;
  ip: string;
  device: string;
  kind: EventKind;
  group: EventGroup;
  changes: FieldChange[];
}

export type TrailTab = 'log' | 'access' | 'changes' | 'login' | 'reports';

export const TOTAL_EVENTS = 28436;
/** Design figures for the KPI strip */
export const KPI_FIGURES = { user: 22108, system: 5132, security: 1244, today: 318 };

export const MODULES = ['Asset', 'Maintenance', 'Compliance', 'Inspection', 'Permit', 'User & Access', 'Configuration', 'Inventory', 'System'];
export const ACTIONS = ['Create', 'Update', 'Delete', 'Approve', 'Complete', 'View', 'Export', 'Login', 'Logout', 'Failed Login', 'Auto'];
export const USERS = ['Demo Admin', 'Aarav Mehta', 'Ananya Rao', 'Vikram Joshi', 'Neha Kulkarni', 'Meera Iyer', 'Kabir Shah', 'Rohan Desai', 'System'];

export const MODULE_TONES: Record<string, string> = {
  Asset: 'purple', Maintenance: 'blue', Compliance: 'purple', Inspection: 'purple', Permit: 'amber', 'User & Access': 'pink',
  Configuration: 'blue', Inventory: 'teal', System: 'grey'
};
export const ACTION_TONES: Record<string, string> = {
  Create: 'green', Update: 'blue', Delete: 'red', Approve: 'green', Complete: 'green', View: 'grey', Export: 'teal',
  Login: 'teal', Logout: 'grey', 'Failed Login': 'red', Auto: 'purple'
};
export const USER_COLORS: Record<string, string> = {
  'Demo Admin': '#4318ff', 'Syed Ali': '#4338ca', 'Ananya R.': '#7c3aed', Mudassar: '#3730a3', Gaurang: '#f59e0b', 'Sanjay P.': '#9333ea',
  Prasad: '#6b7280', 'Rohan Desai': '#0f766e', System: '#6b7280'
};

const BROWSER = 'Web Browser (Chrome, Windows)';

function at(y: number, mo: number, d: number, h: number, mi: number): number {
  return new Date(y, mo - 1, d, h, mi).getTime();
}

const SEED: AuditEvent[] = [
  { id: 'AUD-2026-845921', ts: at(2026, 11, 25, 10, 24), user: 'Demo Admin', module: 'Asset', action: 'Update', record: 'AST-0033', details: 'Changed status from In Service → Under Maintenance', ip: '10.20.30.45', device: BROWSER, kind: 'user', group: 'change',
    changes: [{ field: 'Asset Status', prev: 'In Service', next: 'Under Maintenance' }, { field: 'Assigned To', prev: 'Operations Team', next: 'Maintenance Team' }, { field: 'Next Service Date', prev: '', next: rdLabel('30 Nov 2026') }] },
  { id: 'AUD-2026-845920', ts: at(2026, 11, 25, 9, 47), user: 'Syed Ali', module: 'Maintenance', action: 'Create', record: 'WO-026481', details: 'Created work order for AST-0033', ip: '10.20.30.47', device: BROWSER, kind: 'user', group: 'change',
    changes: [{ field: 'Work Order', prev: '', next: 'WO-026481' }, { field: 'Asset', prev: '', next: 'AST-0033' }, { field: 'Priority', prev: '', next: 'High' }] },
  { id: 'AUD-2026-845919', ts: at(2026, 11, 24, 17, 18), user: 'Ananya R.', module: 'Compliance', action: 'Update', record: 'CERT-01345', details: 'Updated expiry date to 30 Nov 2027', ip: '10.20.31.12', device: 'Web Browser (Edge, Windows)', kind: 'user', group: 'change',
    changes: [{ field: 'Expiry Date', prev: rdLabel('30 Nov 2026'), next: rdLabel('30 Nov 2027') }] },
  { id: 'AUD-2026-845918', ts: at(2026, 11, 24, 15, 2), user: 'Mudassar', module: 'Inspection', action: 'Complete', record: 'INS-2026-0458', details: 'Marked inspection as Compliant', ip: '10.20.31.20', device: 'Mobile App (Android)', kind: 'user', group: 'change',
    changes: [{ field: 'Inspection Status', prev: 'In Progress', next: 'Completed' }, { field: 'Result', prev: '', next: 'Compliant' }] },
  { id: 'AUD-2026-845917', ts: at(2026, 11, 24, 11, 36), user: 'Gaurang', module: 'Permit', action: 'Approve', record: 'PER-00987', details: 'Approved work permit (Hot Work)', ip: '10.20.30.88', device: BROWSER, kind: 'user', group: 'change',
    changes: [{ field: 'Permit Status', prev: 'Pending Approval', next: 'Approved' }] },
  { id: 'AUD-2026-845916', ts: at(2026, 11, 23, 16, 11), user: 'Sanjay P.', module: 'User & Access', action: 'Update', record: 'USR-01234', details: 'Updated user role: Technician → Supervisor', ip: '10.20.30.66', device: BROWSER, kind: 'security', group: 'change',
    changes: [{ field: 'User Role', prev: 'Technician', next: 'Supervisor' }] },
  { id: 'AUD-2026-845915', ts: at(2026, 11, 23, 10, 5), user: 'Prasad', module: 'Configuration', action: 'Update', record: 'CFG-00056', details: 'Changed alert threshold (Temperature: 40°C → 45°C)', ip: '10.20.31.09', device: 'Web Browser (Firefox, Windows)', kind: 'user', group: 'change',
    changes: [{ field: 'Temperature Threshold', prev: '40°C', next: '45°C' }] },
  { id: 'AUD-2026-845914', ts: at(2026, 11, 22, 19, 59), user: 'System', module: 'System', action: 'Auto', record: 'SCH-00421', details: 'Automated backup completed (Success)', ip: '-', device: 'Scheduler Service', kind: 'system', group: 'system', changes: [] }
];

interface Template {
  module: string;
  action: string;
  prefix: string;
  details: (r: string, n: number) => string;
  group: EventGroup;
  kind: EventKind;
  changes?: (n: number) => FieldChange[];
}

const STATUSES = ['In Service', 'Under Maintenance', 'Standby', 'Out of Service'];
const TEMPLATES: Template[] = [
  { module: 'Asset', action: 'Update', prefix: 'A-', group: 'change', kind: 'user', details: (_r, n) => `Changed status from ${STATUSES[n % 4]} → ${STATUSES[(n + 1) % 4]}`,
    changes: (n) => [{ field: 'Asset Status', prev: STATUSES[n % 4], next: STATUSES[(n + 1) % 4] }] },
  { module: 'Asset', action: 'View', prefix: 'A-', group: 'access', kind: 'user', details: () => 'Viewed asset details' },
  { module: 'Maintenance', action: 'Create', prefix: 'WO-', group: 'change', kind: 'user', details: (_r, n) => `Created work order for A-${String(400 + (n % 500)).padStart(6, '0')}`,
    changes: (n) => [{ field: 'Work Order', prev: '', next: `WO-${String(20000 + n).padStart(6, '0')}` }] },
  { module: 'Maintenance', action: 'Complete', prefix: 'WO-', group: 'change', kind: 'user', details: () => 'Closed work order after completion',
    changes: () => [{ field: 'Work Order Status', prev: 'In Progress', next: 'Completed' }] },
  { module: 'Compliance', action: 'Update', prefix: 'CERT-', group: 'change', kind: 'user', details: () => 'Uploaded renewal certificate',
    changes: () => [{ field: 'Certificate File', prev: 'v1', next: 'v2' }] },
  { module: 'Inspection', action: 'Complete', prefix: 'INS-2026-', group: 'change', kind: 'user', details: (_r, n) => `Marked inspection as ${n % 5 ? 'Compliant' : 'Non-Compliant'}`,
    changes: (n) => [{ field: 'Result', prev: '', next: n % 5 ? 'Compliant' : 'Non-Compliant' }] },
  { module: 'Permit', action: 'Approve', prefix: 'PER-', group: 'change', kind: 'user', details: () => 'Approved work permit (Confined Space)',
    changes: () => [{ field: 'Permit Status', prev: 'Pending Approval', next: 'Approved' }] },
  { module: 'Inventory', action: 'Update', prefix: 'SKU-', group: 'change', kind: 'user', details: (_r, n) => `Adjusted stock quantity (${10 + (n % 20)} → ${9 + (n % 20)})`,
    changes: (n) => [{ field: 'Quantity on Hand', prev: String(10 + (n % 20)), next: String(9 + (n % 20)) }] },
  { module: 'Asset', action: 'Export', prefix: 'RPT-', group: 'access', kind: 'user', details: () => 'Exported asset register (CSV)' },
  { module: 'User & Access', action: 'Login', prefix: 'USR-', group: 'login', kind: 'security', details: () => 'Signed in successfully' },
  { module: 'User & Access', action: 'Logout', prefix: 'USR-', group: 'login', kind: 'security', details: () => 'Signed out' },
  { module: 'User & Access', action: 'Failed Login', prefix: 'USR-', group: 'login', kind: 'security', details: () => 'Failed sign-in attempt (invalid password)' },
  { module: 'Configuration', action: 'Update', prefix: 'CFG-', group: 'change', kind: 'user', details: () => 'Changed notification settings',
    changes: () => [{ field: 'Email Alerts', prev: 'Off', next: 'On' }] },
  { module: 'System', action: 'Auto', prefix: 'SCH-', group: 'system', kind: 'system', details: (_r, n) => (n % 2 ? 'Automated backup completed (Success)' : 'Scheduled PM work orders generated') },
  { module: 'Asset', action: 'Delete', prefix: 'A-', group: 'change', kind: 'user', details: () => 'Deleted duplicate asset record',
    changes: () => [{ field: 'Record', prev: 'Active', next: 'Deleted' }] }
];
const PEOPLE = USERS.filter((u) => u !== 'System');
const DEVICES = [BROWSER, 'Web Browser (Edge, Windows)', 'Mobile App (Android)', 'Mobile App (iOS)', 'Web Browser (Safari, macOS)'];

/** All 28,436 events, newest first */
export function buildEvents(): AuditEvent[] {
  const events = SEED.slice();
  const extra = TOTAL_EVENTS - SEED.length;
  const end = at(2026, 11, 22, 19, 0);
  const start = at(2026, 11, 18, 0, 1);
  const step = (end - start) / extra;
  let seed = 7;
  const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  for (let i = 0; i < extra; i++) {
    const t = TEMPLATES[Math.floor(rnd() * TEMPLATES.length)];
    if (!t) break;
    const n = Math.floor(rnd() * 100000);
    const system = t.kind === 'system';
    const record = `${t.prefix}${String(n % 99999).padStart(5, '0')}`;
    events.push({
      id: `AUD-2026-${String(845913 - i).padStart(6, '0')}`,
      ts: Math.round(end - i * step),
      user: system ? 'System' : PEOPLE[n % PEOPLE.length],
      module: t.module,
      action: t.action,
      record,
      details: t.details(record, n),
      ip: system ? '-' : `10.20.${30 + (n % 3)}.${10 + (n % 90)}`,
      device: system ? 'Scheduler Service' : DEVICES[n % DEVICES.length],
      kind: t.kind,
      group: t.group,
      changes: t.changes ? t.changes(n) : []
    });
  }
  return events;
}
