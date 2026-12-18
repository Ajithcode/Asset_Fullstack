import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FD field device, BE backend generated, FE user entered, LM linked module. */
type Src = 'FD' | 'BE' | 'FE' | 'LM';
type Sev = 'Critical' | 'High' | 'Medium' | 'Low';
type Stage = 'Detected' | 'Assigned' | 'Investigating' | 'Corrective Action' | 'Verification' | 'Closed';
type ExType =
  | 'Unauthorized Movement' | 'Location Mismatch' | 'Restricted Zone Entry' | 'Unexpected Site Exit' | 'Missing Asset'
  | 'Stale Location' | 'Transit Delay' | 'Receipt Discrepancy' | 'Overdue Return' | 'Unaccepted Custody'
  | 'Invalid Custodian' | 'Reservation Conflict' | 'Asset Damage' | 'Maintenance Violation' | 'Tag Mapping Issue';
type TxnKind = 'Movement Request' | 'Dispatch' | 'Check-Out' | 'Custody' | 'Reservation' | 'Gate Pass' | 'Verification Audit' | '—';
interface TypeDef { type: ExType; icon: string; trigger: string; src: Src[]; sev: Sev; }
interface Hist { at: string; by: string; text: string; }
interface Exc {
  id: string; type: ExType; sev: Sev; assetId: string; assetName: string; site: string;
  /** Detection time, 'YYYY-MM-DDTHH:mm'. */
  detected: string; detectedBy: string; src: Src[];
  expected: string; observed: string; txnKind: TxnKind; txn: string;
  custodian: string; assignee: string; stage: Stage;
  rootCause: string; corrective: string; verification: string; closure: string;
  /** Hours from detection to closure (closed exceptions only). */
  resolvedIn: number;
  history: Hist[];
}
type Seed = Omit<Exc, 'history' | 'rootCause' | 'corrective' | 'verification' | 'closure' | 'resolvedIn'> & Partial<Pick<Exc, 'rootCause' | 'corrective' | 'verification' | 'closure' | 'resolvedIn'>>;

const STAGES: Stage[] = ['Detected', 'Assigned', 'Investigating', 'Corrective Action', 'Verification', 'Closed'];
/** Resolution SLA (hours) per severity. */
const SLA: Record<Sev, number> = { Critical: 4, High: 24, Medium: 48, Low: 72 };
/** Reporting moment used for ages (sample data "now"). */
const AS_OF = new Date(shellDateText('2026-11-20T17:30', '2026-11-20'));
const HOUR = 3_600_000;
const ME = 'You (Asset Controller)';

const TYPES: TypeDef[] = [
  { type: 'Unauthorized Movement', icon: '🚫', trigger: 'Asset moved without an approved movement request or required authorization', src: ['FD', 'BE'], sev: 'Critical' },
  { type: 'Location Mismatch', icon: '📍', trigger: 'Observed location differs from the expected (assigned / authorized) location', src: ['FD', 'BE', 'LM'], sev: 'High' },
  { type: 'Restricted Zone Entry', icon: '⛔', trigger: 'Asset tag detected inside a restricted zone / geofence', src: ['FD'], sev: 'Critical' },
  { type: 'Unexpected Site Exit', icon: '🚪', trigger: 'Asset detected leaving the site (gate RFID portal / GPS geofence) without gate pass or dispatch', src: ['FD', 'LM'], sev: 'Critical' },
  { type: 'Missing Asset', icon: '❓', trigger: 'Asset not found during physical verification or audit scan', src: ['FE', 'LM'], sev: 'High' },
  { type: 'Stale Location', icon: '⏱', trigger: 'No valid location update within the configured freshness period', src: ['BE'], sev: 'Medium' },
  { type: 'Transit Delay', icon: '🚚', trigger: 'Expected arrival time of a dispatch exceeded', src: ['BE', 'LM'], sev: 'Medium' },
  { type: 'Receipt Discrepancy', icon: '📦', trigger: 'Dispatched assets differ from received assets (quantity, serial or condition)', src: ['FE', 'LM'], sev: 'High' },
  { type: 'Overdue Return', icon: '↩', trigger: 'Check-out expected return time exceeded', src: ['BE', 'LM'], sev: 'Medium' },
  { type: 'Unaccepted Custody', icon: '🤝', trigger: 'Receiver has not accepted the custody handover within the acceptance window', src: ['BE'], sev: 'Medium' },
  { type: 'Invalid Custodian', icon: '👤', trigger: 'Custodian is inactive, terminated or not eligible for the asset category', src: ['BE', 'LM'], sev: 'High' },
  { type: 'Reservation Conflict', icon: '📅', trigger: 'Overlapping booking, or reserved asset unavailable / in use at reservation start', src: ['BE', 'LM'], sev: 'Low' },
  { type: 'Asset Damage', icon: '🛠', trigger: 'Damage recorded during handover, check-in or receipt inspection', src: ['FE'], sev: 'High' },
  { type: 'Maintenance Violation', icon: '🔧', trigger: 'Asset under maintenance / locked out was issued, checked out or moved', src: ['BE', 'LM'], sev: 'Critical' },
  { type: 'Tag Mapping Issue', icon: '🏷', trigger: 'Invalid, duplicate or conflicting asset-tag association', src: ['FD', 'BE'], sev: 'Medium' }
];

const SEED: Seed[] = mockOnly(() => shellDates<Seed[]>([
  { id: 'EXC-0231', type: 'Unauthorized Movement', sev: 'Critical', assetId: 'AST-0012', assetName: 'Electric Forklift 2 Ton', site: 'Riverside Plant', detected: '2026-11-20T15:42', detectedBy: 'GPS tracker GPS-1A22B0', src: ['FD', 'BE'], expected: 'Riverside Plant › Zone C', observed: 'Riverside Plant › Zone C – Zone B', txnKind: '—', txn: '—', custodian: 'Vikram Joshi', assignee: '—', stage: 'Detected' },
  { id: 'EXC-0230', type: 'Restricted Zone Entry', sev: 'Critical', assetId: 'AST-0017', assetName: 'Platform Trolley', site: 'Riverside Plant', detected: '2026-11-20T14:05', detectedBy: 'BLE AoA locator LOC-PA-12', src: ['FD'], expected: 'Riverside Plant › Zone B', observed: 'Riverside Plant › Zone C (restricted)', txnKind: '—', txn: '—', custodian: 'Sanjay Patil', assignee: 'Security Desk – Riverside Plant', stage: 'Investigating' },
  { id: 'EXC-0229', type: 'Unexpected Site Exit', sev: 'Critical', assetId: 'AST-0049', assetName: 'Business Laptop', site: 'Tech Park Office', detected: '2026-11-20T12:18', detectedBy: 'RFID gate portal Tech Park Office-G1', src: ['FD', 'LM'], expected: 'Tech Park Office › Floor 1', observed: 'Tech Park Office › Main Gate G1 (exit)', txnKind: 'Gate Pass', txn: 'GP-2026-0087 (expired)', custodian: 'Neha Kulkarni', assignee: 'Security Desk – Tech Park Office', stage: 'Assigned' },
  { id: 'EXC-0228', type: 'Maintenance Violation', sev: 'Critical', assetId: 'AST-0044', assetName: 'CCTV Camera - Bullet', site: 'Central Warehouse', detected: '2026-11-20T09:30', detectedBy: 'Check-Out service', src: ['BE', 'LM'], expected: 'Central Warehouse › Store Store (locked out)', observed: 'Central Warehouse › Store', txnKind: 'Check-Out', txn: 'CO-2026-0455', custodian: 'Meera Iyer', assignee: 'Maintenance Planner', stage: 'Corrective Action', rootCause: 'Lock-out flag not synced to Check-Out before issue (WO-0001 open).', corrective: 'Asset recalled to workshop; check-out blocked while WO open.' },
  { id: 'EXC-0227', type: 'Location Mismatch', sev: 'High', assetId: 'AST-0015', assetName: 'Electric Pallet Jack', site: 'Riverside Plant', detected: '2026-11-20T08:12', detectedBy: 'BLE gateway GW-PA-07', src: ['FD', 'BE', 'LM'], expected: 'Riverside Plant › Zone A', observed: 'Riverside Plant › Zone A', txnKind: 'Movement Request', txn: 'MR-2026-0118', custodian: 'Rohan Desai', assignee: 'Aarav Mehta', stage: 'Investigating' },
  { id: 'EXC-0226', type: 'Unaccepted Custody', sev: 'Medium', assetId: 'AST-0022', assetName: 'Tugger Trolley', site: 'Riverside Plant', detected: '2026-11-19T19:20', detectedBy: 'Custody service', src: ['BE'], expected: 'Custodian: Neha Kulkarni (receiver)', observed: 'Custodian: Sanjay Patil (handover pending)', txnKind: 'Custody', txn: 'CT-2026-01503', custodian: 'Sanjay Patil', assignee: 'Neha Kulkarni', stage: 'Assigned' },
  { id: 'EXC-0225', type: 'Transit Delay', sev: 'Medium', assetId: 'AST-0001', assetName: 'Diesel Generator 250 kVA', site: 'Central Warehouse', detected: '2026-11-19T18:00', detectedBy: 'Dispatch & Transit ETA monitor', src: ['BE', 'LM'], expected: 'Central Warehouse › Receiving Bay by 19 Nov, 06:00 PM', observed: 'In transit – NH48 near Pune (GPS)', txnKind: 'Dispatch', txn: 'DIS-000454', custodian: 'Northwind Logistics (Transit)', assignee: 'Logistics Control', stage: 'Investigating', rootCause: 'Carrier vehicle breakdown reported by driver.' },
  { id: 'EXC-0224', type: 'Overdue Return', sev: 'Medium', assetId: 'AST-0016', assetName: 'Electric Pallet Jack', site: 'Central Warehouse', detected: '2026-11-15T17:00', detectedBy: 'Check-Out service', src: ['BE', 'LM'], expected: 'Return to Central Warehouse › Store by 15 Nov, 05:00 PM', observed: 'Central Warehouse › Store (with Kabir Shah)', txnKind: 'Check-Out', txn: 'CO-2026-0451', custodian: 'Kabir Shah', assignee: 'Store Keeper – Central Warehouse', stage: 'Verification', rootCause: 'Installation job extended; no extension requested.', corrective: 'Return reminder sent; extension rejected; return scheduled 20 Nov.' },
  { id: 'EXC-0223', type: 'Stale Location', sev: 'Medium', assetId: 'AST-0053', assetName: 'UPS 60 kVA', site: 'Tech Park Office', detected: '2026-11-17T15:11', detectedBy: 'Location freshness policy (RFID 24 h)', src: ['BE'], expected: 'Update within 24 h (RFID checkpoint)', observed: 'Last seen Tech Park Office › Floor 1, 16 Nov 03:11 PM', txnKind: '—', txn: '—', custodian: '—', assignee: 'IT Asset Desk', stage: 'Assigned' },
  { id: 'EXC-0222', type: 'Missing Asset', sev: 'High', assetId: 'AST-0017', assetName: 'Platform Trolley', site: 'Tech Park Office', detected: '2026-11-16T11:30', detectedBy: 'Physical verification (handheld scan)', src: ['FE', 'LM'], expected: 'Tech Park Office › Floor 2', observed: 'Not found (no BLE signal since 02 Nov)', txnKind: 'Verification Audit', txn: 'PV-2026-0032', custodian: '—', assignee: 'Aarav Mehta', stage: 'Investigating' },
  { id: 'EXC-0221', type: 'Receipt Discrepancy', sev: 'High', assetId: 'AST-0018', assetName: 'Platform Trolley', site: 'Riverside Plant', detected: '2026-11-18T10:40', detectedBy: 'Receipt scan (RFID) by Store Keeper', src: ['FE', 'LM'], expected: '3 assets dispatched on DIS-000452', observed: '2 assets received – AST-0019 missing', txnKind: 'Dispatch', txn: 'DIS-000452', custodian: 'Store Keeper – Riverside Plant', assignee: 'Logistics Control', stage: 'Corrective Action', rootCause: 'Asset left on loading dock at origin.', corrective: 'Second consignment raised on MR-2026-0116.' },
  { id: 'EXC-0220', type: 'Asset Damage', sev: 'High', assetId: 'AST-0020', assetName: 'Cage Trolley', site: 'Tech Park Office', detected: '2026-11-18T16:05', detectedBy: 'Check-in inspection (Vikram Joshi)', src: ['FE'], expected: 'Condition: Good (at check-out)', observed: 'Condition: Damaged – cracked paper tray', txnKind: 'Check-Out', txn: 'CO-2026-0454', custodian: 'Vikram Joshi', assignee: 'Facilities Helpdesk', stage: 'Closed', rootCause: 'Dropped during relocation to Admin Area.', corrective: 'Tray replaced under WO-0013; user briefed on handling.', verification: 'Function test passed by Facilities.', closure: 'Repair cost charged to Admin cost centre.', resolvedIn: 40 },
  { id: 'EXC-0219', type: 'Invalid Custodian', sev: 'High', assetId: 'AST-0027', assetName: 'Fire Alarm Panel', site: 'Central Warehouse', detected: '2026-11-19T07:00', detectedBy: 'People360 HR sync (nightly)', src: ['BE', 'LM'], expected: 'Active, certified custodian', observed: 'Meera Iyer – calibration certificate expired', txnKind: 'Custody', txn: 'CT-2026-01377', custodian: 'Meera Iyer', assignee: '—', stage: 'Detected' },
  { id: 'EXC-0218', type: 'Reservation Conflict', sev: 'Low', assetId: 'AST-0037', assetName: 'Platform Trolley', site: 'Tech Park Office', detected: '2026-11-20T08:55', detectedBy: 'Reservation service', src: ['BE', 'LM'], expected: 'Available for RV-2026-0146 at 09:00', observed: 'Checked out to Vikram Joshi (not returned)', txnKind: 'Reservation', txn: 'RV-2026-0146', custodian: 'Vikram Joshi', assignee: 'Admin Front Desk', stage: 'Closed', rootCause: 'Previous check-out returned late.', corrective: 'Alternative asset AST-0038 offered and accepted.', verification: 'Requester confirmed alternative.', closure: 'Closed – alternative allocated.', resolvedIn: 2 },
  { id: 'EXC-0217', type: 'Tag Mapping Issue', sev: 'Medium', assetId: 'AST-0025', assetName: 'Fire Pump', site: 'Central Warehouse', detected: '2026-11-20T06:15', detectedBy: 'Tag registry validator', src: ['FD', 'BE'], expected: 'Tag BLE-2B71C8 → AST-0026 only', observed: 'BLE-2B71C8 also mapped to AST-0046', txnKind: '—', txn: '—', custodian: 'Meera Iyer', assignee: '—', stage: 'Detected' },
  { id: 'EXC-0216', type: 'Unauthorized Movement', sev: 'High', assetId: 'AST-0056', assetName: 'Split AC 2 Ton', site: 'Tech Park Office', detected: '2026-11-19T13:20', detectedBy: 'BLE gateway GW-HS-03', src: ['FD', 'BE'], expected: 'Tech Park Office › Floor 2', observed: 'Tech Park Office › Floor 2', txnKind: 'Movement Request', txn: 'MR-2026-0117 (pending approval)', custodian: 'Ananya Rao', assignee: 'Maintenance', stage: 'Verification', rootCause: 'Moved for emergency case before approval.', corrective: 'Retrospective approval of MR-2026-0117; asset returned to Floor 2.' },
  { id: 'EXC-0215', type: 'Stale Location', sev: 'Low', assetId: 'AST-0011', assetName: 'UPS 100 kVA', site: 'Tech Park Office', detected: '2026-11-18T09:00', detectedBy: 'Location freshness policy (RFID 24 h)', src: ['BE'], expected: 'Update within 24 h', observed: 'Last read Tech Park Office › Floor 1, 17 Nov', txnKind: '—', txn: '—', custodian: '—', assignee: 'DC Operations', stage: 'Closed', rootCause: 'RFID reader RD-DC-04 offline.', corrective: 'Reader restarted; firmware updated.', verification: 'Fresh read received 18 Nov 11:40.', closure: 'Device fault – closed.', resolvedIn: 3 },
  { id: 'EXC-0214', type: 'Location Mismatch', sev: 'Medium', assetId: 'AST-0023', assetName: 'Tugger Trolley', site: 'Central Warehouse', detected: '2026-11-20T13:10', detectedBy: 'GPS tracker GPS-9C03D1', src: ['FD', 'BE', 'LM'], expected: 'Central Warehouse › Zone A', observed: 'Central Warehouse › Apron Stand 14', txnKind: 'Check-Out', txn: 'CO-2026-0456', custodian: 'Kabir Shah', assignee: '—', stage: 'Detected' },
  { id: 'EXC-0213', type: 'Overdue Return', sev: 'Low', assetId: 'AST-0050', assetName: 'Business Laptop', site: 'Tech Park Office', detected: '2026-11-19T18:00', detectedBy: 'Check-Out service', src: ['BE', 'LM'], expected: 'Return to Tech Park Office › Floor 1 by 19 Nov, 06:00 PM', observed: 'Tech Park Office › IT Department (with Rohan Desai)', txnKind: 'Check-Out', txn: 'CO-2026-0453', custodian: 'Rohan Desai', assignee: '—', stage: 'Detected' },
  { id: 'EXC-0212', type: 'Unexpected Site Exit', sev: 'High', assetId: 'AST-0013', assetName: 'Electric Forklift 2 Ton', site: 'Riverside Plant', detected: '2026-11-17T22:40', detectedBy: 'GPS geofence Riverside Plant perimeter', src: ['FD', 'LM'], expected: 'Riverside Plant › Zone C', observed: 'Outside Riverside Plant perimeter (Gate 2)', txnKind: 'Movement Request', txn: 'MR-2026-0114', custodian: 'Neha Kulkarni', assignee: 'Security Desk – Riverside Plant', stage: 'Closed', rootCause: 'Authorized external job; gate pass not linked to MR.', corrective: 'Gate pass GP-2026-0084 linked retrospectively.', verification: 'Asset returned and scanned at Gate 2.', closure: 'False positive – process gap logged.', resolvedIn: 30 },
  { id: 'EXC-0211', type: 'Missing Asset', sev: 'Critical', assetId: 'AST-0028', assetName: 'CCTV Camera - Dome', site: 'Riverside Plant', detected: '2026-11-19T10:00', detectedBy: 'Cycle count (handheld RFID)', src: ['FE', 'LM'], expected: 'Riverside Plant › Store', observed: 'Not found', txnKind: 'Reservation', txn: 'RV-2026-0145', custodian: 'Rohan Desai', assignee: 'Aarav Mehta', stage: 'Assigned' },
  { id: 'EXC-0210', type: 'Asset Damage', sev: 'Medium', assetId: 'AST-0020', assetName: 'Cage Trolley', site: 'Tech Park Office', detected: '2026-11-20T11:25', detectedBy: 'Custody handover (Meera Iyer)', src: ['FE'], expected: 'Condition: Good', observed: 'Condition: Fair – speaker crackle', txnKind: 'Custody', txn: 'CT-2026-01509', custodian: 'Meera Iyer', assignee: 'IT Asset Desk', stage: 'Investigating' }
], '2026-11-20'), []);

const pad = (n: number): string => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const fmt = (d: Date): string => {
  const h = d.getHours() % 12 || 12;
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}, ${pad(h)}:${pad(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
};
const addH = (iso: string, h: number): string => fmt(new Date(new Date(iso).getTime() + h * HOUR));

/** Builds the initial history (newest first) from the stages the exception has already passed. */
function seedHistory(e: Seed): Hist[] {
  const idx = STAGES.indexOf(e.stage);
  const out: Hist[] = [{ at: fmt(new Date(e.detected)), by: e.detectedBy, text: `Exception raised: ${e.type} (${e.sev})` }];
  const step = e.resolvedIn ? e.resolvedIn / 5 : 0.5;
  if (idx >= 1) out.push({ at: addH(e.detected, step), by: 'Alerts & Notifications engine', text: `Assigned to ${e.assignee}` });
  if (idx >= 2) out.push({ at: addH(e.detected, step * 2), by: e.assignee, text: 'Investigation started' });
  if (idx >= 3) out.push({ at: addH(e.detected, step * 3), by: e.assignee, text: `Root cause: ${e.rootCause ?? '—'}` });
  if (idx >= 3 && e.corrective) out.push({ at: addH(e.detected, step * 3.2), by: e.assignee, text: `Corrective action: ${e.corrective}` });
  if (idx >= 4) out.push({ at: addH(e.detected, step * 4), by: e.assignee, text: 'Sent for verification' });
  if (idx >= 5) out.push({ at: addH(e.detected, e.resolvedIn ?? step * 5), by: 'Asset Controller', text: `Closed – ${e.closure ?? ''}` });
  return out.reverse();
}

@Component({
  selector: 'app-mc-exceptions',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-exceptions.html',
  styleUrls: ['../mc-shared.css', './mc-exceptions.css']
})
export class McExceptions {
  /** Site chosen in the header; records whose site is not a known scope stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly types = TYPES;
  readonly stages = STAGES;
  readonly severities: Sev[] = ['Critical', 'High', 'Medium', 'Low'];
  readonly sla = SLA;
  readonly assignees = ['Aarav Mehta', 'Security Desk – Riverside Plant', 'Security Desk – Tech Park Office', 'Logistics Control', 'IT Asset Desk', 'Maintenance Planner', 'Store Keeper – Central Warehouse', 'Maintenance', 'DC Operations'];
  readonly asOfLabel = fmt(AS_OF);

  readonly rows = signal<Exc[]>(SEED.map((s) => ({
    rootCause: '—', corrective: '—', verification: '—', closure: '—', resolvedIn: 0, ...s, history: seedHistory(s)
  })));
  readonly sites = [...new Set(SEED.map((s) => s.site))];

  typeF = signal<ExType | ''>(''); sevF = signal(''); stageF = signal('open'); siteF = signal(''); q = signal('');
  selectedId = signal(''); toast = signal('');
  assignTo = signal(''); corrText = signal(''); stageNote = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.site) || this.siteScope.matches(r.site)));
  /** Rows after every filter except the type chip — the chip counts come from here. */
  private readonly base = computed(() => {
    const sev = this.sevF(), st = this.stageF(), site = this.siteF(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!sev || r.sev === sev) && (!site || r.site === site) &&
      (!st || (st === 'open' ? r.stage !== 'Closed' : r.stage === st)) &&
      (!q || [r.id, r.assetId, r.assetName, r.txn, r.custodian, r.assignee, r.type].some((v) => v.toLowerCase().includes(q))));
  });
  readonly baseCount = computed(() => this.base().length);
  readonly chips = computed(() => TYPES.map((t) => ({ ...t, n: this.base().filter((r) => r.type === t.type).length })));
  readonly filtered = computed(() => {
    const t = this.typeF();
    const sevRank = (s: Sev): number => this.severities.indexOf(s);
    return this.base().filter((r) => !t || r.type === t)
      .sort((a, b) => (a.stage === 'Closed' ? 1 : 0) - (b.stage === 'Closed' ? 1 : 0) || sevRank(a.sev) - sevRank(b.sev) || b.detected.localeCompare(a.detected));
  });

  readonly open = computed(() => this.siteRows().filter((r) => r.stage !== 'Closed'));
  readonly kpis = computed(() => {
    const open = this.open();
    const avg = open.length ? open.reduce((s, r) => s + this.ageH(r), 0) / open.length : 0;
    const closed = this.siteRows().filter((r) => r.stage === 'Closed');
    return [
      { label: 'Open Exceptions', value: String(open.length), tone: 'purple' },
      { label: 'Critical (open)', value: String(open.filter((r) => r.sev === 'Critical').length), tone: 'red' },
      { label: 'SLA Breached (open)', value: String(open.filter((r) => this.breached(r)).length), tone: 'amber' },
      { label: 'Average Age (open)', value: this.fmtAge(avg), tone: 'blue' },
      { label: `Closed · ${closed.filter((r) => !this.breached(r)).length} within SLA`, value: String(closed.length), tone: 'green' }
    ];
  });
  readonly byStage = computed(() => STAGES.map((s) => ({ stage: s, n: this.siteRows().filter((r) => r.stage === s).length })));

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly selType = computed(() => { const s = this.sel(); return s ? TYPES.find((t) => t.type === s.type) ?? TYPES[0] : TYPES[0]; });

  // ---- derived per-row values ----
  ageH(r: Exc): number { return r.stage === 'Closed' ? r.resolvedIn : Math.max(0, (AS_OF.getTime() - new Date(r.detected).getTime()) / HOUR); }
  breached(r: Exc): boolean { return this.ageH(r) > SLA[r.sev]; }
  slaPct(r: Exc): number { return Math.min(100, Math.round((this.ageH(r) / SLA[r.sev]) * 100)); }
  fmtAge(h: number): string { const t = Math.round(h); return t < 24 ? `${t}h` : `${Math.floor(t / 24)}d ${t % 24}h`; }
  when(r: Exc): string { return fmt(new Date(r.detected)); }
  stageIdx(s: Stage): number { return STAGES.indexOf(s); }
  stageClass(s: Stage): string { return ['det', 'asg', 'inv', 'cor', 'ver', 'clo'][STAGES.indexOf(s)]; }
  sevClass(s: Sev): string { return s.toLowerCase(); }
  icon(t: ExType): string { return TYPES.find((x) => x.type === t)?.icon ?? '⚠'; }

  readonly nextStage = computed<Stage | null>(() => { const s = this.sel(); if (!s) return null; const i = STAGES.indexOf(s.stage); return i < STAGES.length - 1 ? STAGES[i + 1] : null; });
  /** Contextual note captured when advancing out of the current stage. */
  readonly noteLabel = computed(() => {
    const s = this.sel();
    if (!s) return '';
    return s.stage === 'Assigned' ? 'Investigation note (optional)' : s.stage === 'Investigating' ? 'Root cause (required)' : s.stage === 'Verification' ? 'Verification result & closure notes (required)' : '';
  });

  view(id: string): void { this.selectedId.set(id); this.assignTo.set(''); this.corrText.set(''); this.stageNote.set(''); }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.typeF.set(''); this.sevF.set(''); this.stageF.set('open'); this.siteF.set(''); this.q.set(''); }
  pickStage(s: Stage): void { this.stageF.set(s); this.typeF.set(''); }

  assign(): void {
    const s = this.sel(), who = this.assignTo();
    if (!s || !who) { this.flash('Choose an assignee first.'); return; }
    this.patch(s.id, { assignee: who, stage: s.stage === 'Detected' ? 'Assigned' : s.stage }, `Assigned to ${who}`);
    this.assignTo.set('');
    this.flash(`${s.id} assigned to ${who}.`);
  }

  addCorrective(): void {
    const s = this.sel(), txt = this.corrText().trim();
    if (!s || !txt) { this.flash('Describe the corrective action first.'); return; }
    if (this.stageIdx(s.stage) < 2) { this.flash('Start the investigation before adding corrective actions.'); return; }
    const corrective = s.corrective === '—' ? txt : `${s.corrective}; ${txt}`;
    const stage: Stage = s.stage === 'Investigating' && s.rootCause !== '—' ? 'Corrective Action' : s.stage;
    this.patch(s.id, { corrective, stage }, `Corrective action: ${txt}`);
    this.corrText.set('');
    this.flash(`${s.id}: corrective action recorded.`);
  }

  advance(): void {
    const s = this.sel(), next = this.nextStage(), note = this.stageNote().trim();
    if (!s || !next) return;
    if (s.stage === 'Detected' && s.assignee === '—') { this.flash('Assign the exception before moving it on.'); return; }
    if (s.stage === 'Investigating' && !note && s.rootCause === '—') { this.flash('Enter the root cause to continue.'); return; }
    if (s.stage === 'Corrective Action' && s.corrective === '—') { this.flash('Add at least one corrective action.'); return; }
    if (s.stage === 'Verification' && !note) { this.flash('Enter the verification result & closure notes.'); return; }
    const p: Partial<Exc> = { stage: next };
    let text = `Moved to ${next}`;
    if (s.stage === 'Investigating' && note) { p.rootCause = note; text = `Root cause: ${note}`; }
    if (s.stage === 'Assigned' && note) text = `Investigation started – ${note}`;
    if (next === 'Closed') { p.verification = note; p.closure = note; p.resolvedIn = this.ageH(s); text = `Verified & closed – ${note}`; }
    this.patch(s.id, p, text);
    this.stageNote.set('');
    this.flash(`${s.id} → ${next}`);
  }

  private patch(id: string, p: Partial<Exc>, text: string): void {
    const h: Hist = { at: fmt(new Date()), by: ME, text };
    this.rows.update((l) => l.map((r) => (r.id === id ? { ...r, ...p, history: [h, ...r.history] } : r)));
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
