import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellAlign } from 'shared-ui';
import { RowMenu } from '../row-menu/row-menu';

type CStatus = 'In Custody' | 'Pending Handover' | 'Overdue';
type CType = 'Permanent' | 'Temporary' | 'Transit' | 'External';
/** Who holds custody: an individual, a team, a department (store) or an external vendor / carrier. */
type CustodianType = 'Person' | 'Team' | 'Department' | 'Vendor';
type Acceptance = 'Accepted' | 'Pending';
type Tab = 'register' | 'handover' | 'transfers' | 'overdue' | 'history';
type StepState = 'done' | 'cur' | 'todo' | 'skip';
interface Step { title: string; note: string; state: StepState; }
interface Ev { title: string; when: string; note: string; }
interface Person { role: string; empId: string; dept: string; unit: string; contact: string; email: string; }
interface Row {
  id: string; name: string; category: string; model: string; serial: string; custodian: string; role: string;
  empId: string; dept: string; unit: string; contact: string; email: string;
  from: string; until: string; location: string; purpose: string; remarks: string;
  /** Stored workflow status; "Overdue" is derived from the reporting date, never stored. */
  status: 'In Custody' | 'Pending Handover'; transfers: number; closed?: boolean;
  txn: string; custodyType: CType; prevCustodian: string;
  /** Receiving custodian of an open handover ('—' when none). */
  newCustodian: string;
  handoverDate: string; handoverLocation: string; handoverReason: string; condition: string;
  evidence: string; acceptance: Acceptance; movementRef: string;
  approvalRequired: boolean;
  /** Handover workflow steps completed (0–5). */
  wf: number;
  history: Ev[];
}
interface HistRow extends Ev { txn: string; id: string; name: string; }
/** One line of the chain-of-custody ledger: a single handover from one custodian to the next. */
interface ChainEntry {
  txn: string; from: string; to: string; custodyType: CType; date: string; location: string; reason: string;
  condition: string; evidence: string; receivedBy: string; acceptance: Acceptance; acceptedAt: string;
}
interface ChainRow extends ChainEntry { seq: number; fromType: CustodianType; toType: CustodianType; accountable: string; open: boolean; }
const ce = (txn: string, from: string, to: string, custodyType: CType, date: string, location: string, reason: string, condition: string, evidence: string, receivedBy: string, acceptedAt = date): ChainEntry =>
  ({ txn, from, to, custodyType, date, location, reason, condition, evidence, receivedBy, acceptance: 'Accepted', acceptedAt });
/** Non-person custodians (stores, teams, vendors, carriers); anyone not listed is a Person. */
const CUSTODIAN_TYPES: Record<string, CustodianType> = {
  'Store': 'Department', 'Utilities Store': 'Department', 'Riverside Plant Warehouse Store': 'Department',
  'Zone B Shift Team': 'Team', 'Power Systems Team': 'Team',
  'Northwind Logistics (Transit)': 'Vendor', 'Summit Service Partners': 'Vendor', 'Northwind Equipment Co.': 'Vendor'
};
/** Completed handovers per asset, oldest first (sample ledger; the open handover is appended live). */
const CHAIN_SEED: Record<string, ChainEntry[]> = mockOnly(() => ({
  'AST-0049': [
    ce('CT-2026-00912', 'Northwind Equipment Co.', 'Store', 'Permanent', '02 Mar 2026, 10:00 AM', 'Tech Park Office › Receiving Bay', 'Goods receipt (GRN-2026-0311)', 'New', 'Delivery note + GRN', 'Aarav Mehta (Store Keeper)'),
    ce('CT-2026-01452', 'Store', 'Rohan Desai', 'Temporary', shellDateText('10 Oct 2026, 09:30 AM', '2026-11-20'), 'Tech Park Office › Floor 1', 'Project deployment', 'Good', 'Signatures (both) + 2 photos', 'Rohan Desai')],
  'AST-0012': [
    ce('CT-2026-00140', 'Riverside Plant Warehouse Store', 'Sanjay Patil', 'Permanent', shellDateText('15 Jan 2026, 08:00 AM', '2026-11-20'), 'Riverside Plant › Zone C', 'Operator allocation', 'Good', 'Signatures (both) + 3 photos', 'Sanjay Patil'),
    ce('CT-2026-01431', 'Sanjay Patil', 'Neha Kulkarni', 'Permanent', shellDateText('08 Oct 2026, 10:15 AM', '2026-11-20'), 'Riverside Plant › Zone C', 'Team reassignment', 'Good', 'Signatures (both) + 4 photos', 'Neha Kulkarni')],
  'AST-0017': [
    ce('CT-2026-01390', 'Store', 'Meera Iyer', 'Temporary', shellDateText('02 Oct 2026, 09:10 AM', '2026-11-20'), 'Tech Park Office › Store', 'Office set-up', 'Good', 'Signatures (both)', 'Meera Iyer'),
    ce('CT-2026-01418', 'Meera Iyer', 'Vikram Joshi', 'Temporary', shellDateText('05 Oct 2026, 02:30 PM', '2026-11-20'), 'Tech Park Office › Floor 1', 'Cover during leave', 'Fair', 'Signatures (both) + 1 photo', 'Vikram Joshi')],
  'AST-0055': [ce('CT-2026-01377', 'Store', 'Meera Iyer', 'Permanent', '01 Oct 2026, 11:00 AM', 'Central Warehouse › Store', 'Calibration duty', 'Good', 'Signatures (both)', 'Meera Iyer')],
  'AST-0037': [
    ce('CT-2026-00877', 'Store', 'Zone B Shift Team', 'Temporary', shellDateText('04 Aug 2026, 07:00 AM', '2026-11-20'), 'Riverside Plant › Zone B', 'Line shutdown works', 'Good', 'Signatures (both)', 'Kabir Shah (Team Lead)'),
    ce('CT-2026-01112', 'Zone B Shift Team', 'Kabir Shah', 'Temporary', shellDateText('30 Aug 2026, 06:00 PM', '2026-11-20'), 'Riverside Plant › Zone B', 'Team handover to lead', 'Good', 'Signatures (both)', 'Kabir Shah'),
    ce('CT-2026-01299', 'Kabir Shah', 'Sanjay Patil', 'Temporary', shellDateText('28 Sep 2026, 09:15 AM', '2026-11-20'), 'Riverside Plant › Zone B', 'Repairs', 'Good', 'Signatures (both) + 1 photo', 'Sanjay Patil')],
  'AST-0044': [ce('CT-2026-01204', 'Store', 'Meera Iyer', 'Permanent', '14 Sep 2026, 10:00 AM', 'Central Warehouse › Store', 'Inspections', 'Good', 'Signatures (both)', 'Meera Iyer')],
  'AST-0001': [
    ce('CT-2026-00431', 'Power Systems Team', 'Neha Kulkarni', 'Permanent', '12 Apr 2026, 09:00 AM', 'Riverside Plant › Zone D', 'Standby duty', 'Good', 'Signatures (both) + 2 photos', 'Neha Kulkarni'),
    ce('CT-2026-01497', 'Neha Kulkarni', 'Northwind Logistics (Transit)', 'Transit', shellDateText('19 Nov 2026, 07:30 AM', '2026-11-20'), 'Riverside Plant › Zone D', 'Movement to Central Warehouse (MV-2026-0412)', 'Good', 'Signatures (both) + seal photo', 'Aarav Mehta (Driver)')],
  'AST-0041': [ce('CT-2026-01340', 'Utilities Store', 'Kabir Shah', 'Temporary', '12 Sep 2026, 08:00 AM', 'Central Warehouse › Store', 'Installation job', 'Good', 'Signatures (both)', 'Kabir Shah')],
  'AST-0027': [
    ce('CT-2026-00655', 'Store', 'Meera Iyer', 'Permanent', '20 Jun 2026, 09:00 AM', 'Central Warehouse › Store', 'Calibration duty', 'Good', 'Signatures (both)', 'Meera Iyer'),
    ce('CT-2026-01488', 'Meera Iyer', 'Summit Service Partners', 'External', shellDateText('11 Nov 2026, 10:00 AM', '2026-11-20'), 'Central Warehouse › Store', 'Annual calibration (PO-0772)', 'Good', 'Signatures (both) + delivery note', 'Joseph T. (Vendor Rep.)')]
}), {} as Record<string, ChainEntry[]>);

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** Parses '20 Nov 2026, 06:00 PM' or '20 Nov 2026' to a Date (null when '—' / unparseable). */
const toDate = (s: string): Date | null => {
  const m = /(\d{1,2}) (\w{3}) (\d{4})(?:,? (\d{1,2}):(\d{2}) ?(AM|PM))?/.exec(s);
  if (!m) return null;
  const hr = m[4] ? (+m[4] % 12) + (m[6] === 'PM' ? 12 : 0) : 0;
  return new Date(+m[3], MONTHS.indexOf(m[2]), +m[1], hr, m[5] ? +m[5] : 0);
};
const fmtDate = (d: Date): string => d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
const fmtDateTime = (d: Date): string => `${fmtDate(d)}, ${d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' })}`;
const ev = (title: string, when: string, note: string): Ev => ({ title, when, note });
const DAY = 86_400_000;

@Component({
  selector: 'app-custody-management',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './custody-management.html',
  styleUrls: ['../mc-shared.css', './custody-management.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class CustodyManagement {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly rows = signal<Row[]>(mockOnly(() => shellAlign(shellDates<Row[]>([
    { id: 'AST-0049', name: 'Business Laptop', category: 'IT Equipment', model: 'ThinkPad T14', serial: 'PF35784522', custodian: 'Rohan Desai', role: 'IT Specialist', empId: 'EMP-01456', dept: 'IT Department', unit: 'Operations', contact: '+91 98200 10959', email: 'ahmed.khan@demo-manufacturing.example', from: '10 Oct 2026, 09:30 AM', until: '20 Nov 2026, 06:00 PM', location: 'Tech Park Office › IT Department', purpose: 'Project Deployment', remarks: 'Assigned for project work at Tech Park Office.', status: 'In Custody', transfers: 0,
      txn: 'CT-2026-01452', custodyType: 'Temporary', prevCustodian: 'Store', newCustodian: '—', handoverDate: '10 Oct 2026, 09:30 AM', handoverLocation: 'Tech Park Office › Floor 1', handoverReason: 'Project deployment', condition: 'Good', evidence: 'Signatures (both) + 2 photos', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Rohan Desai', '10 Oct 2026, 09:30 AM', 'CT-2026-01452 | Temporary'), ev('Issued from Store', '10 Oct 2026, 09:10 AM', 'Condition: Good')] },
    { id: 'AST-0012', name: 'Electric Forklift 2 Ton', category: 'Material Handling', model: 'H25D', serial: 'FK88120', custodian: 'Neha Kulkarni', role: 'Warehouse Lead', empId: 'EMP-01102', dept: 'Warehouse', unit: 'Operations', contact: '+91 98200 11096', email: 'naveen.r@demo-manufacturing.example', from: '08 Oct 2026, 10:15 AM', until: '—', location: 'Riverside Plant › Zone C', purpose: 'Loading', remarks: 'Daily use.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01431', custodyType: 'Permanent', prevCustodian: 'Sanjay Patil', newCustodian: '—', handoverDate: '08 Oct 2026, 10:15 AM', handoverLocation: 'Riverside Plant › Zone C', handoverReason: 'Team reassignment', condition: 'Good', evidence: 'Signatures (both) + 4 photos', acceptance: 'Accepted', movementRef: 'MV-2026-0388', approvalRequired: true, wf: 5,
      history: [ev('Custody switched to Neha Kulkarni', '08 Oct 2026, 10:15 AM', 'CT-2026-01431 | Previous: Sanjay Patil'), ev('Handover approved', '08 Oct 2026, 09:40 AM', 'Approver: Operations Manager'), ev('Handover initiated by Sanjay Patil', '07 Oct 2026, 04:00 PM', 'Reason: Team reassignment')] },
    { id: 'AST-0020', name: 'Cage Trolley', category: 'Office Equipment', model: 'HP M506', serial: 'PR55012', custodian: 'Vikram Joshi', role: 'Office Admin', empId: 'EMP-00877', dept: 'Admin', unit: 'Corporate', contact: '+91 98200 11233', email: 'sami.m@demo-manufacturing.example', from: '05 Oct 2026, 02:30 PM', until: '19 Nov 2026, 06:00 PM', location: 'Tech Park Office › Floor 1', purpose: 'Office Use', remarks: '—', status: 'In Custody', transfers: 2,
      txn: 'CT-2026-01418', custodyType: 'Temporary', prevCustodian: 'Meera Iyer', newCustodian: '—', handoverDate: '05 Oct 2026, 02:30 PM', handoverLocation: 'Tech Park Office › Floor 1', handoverReason: 'Cover during leave', condition: 'Fair', evidence: 'Signatures (both) + 1 photo', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody switched to Vikram Joshi', '05 Oct 2026, 02:30 PM', 'CT-2026-01418 | Previous: Meera Iyer'), ev('Custody switched to Meera Iyer', '02 Oct 2026, 09:10 AM', 'CT-2026-01390 | Previous: Store')] },
    { id: 'AST-0027', name: 'Fire Alarm Panel', category: 'Test & Measurement', model: 'Fluke 87V', serial: 'FL87V991', custodian: 'Meera Iyer', role: 'Technician', empId: 'EMP-00555', dept: 'Maintenance', unit: 'Operations', contact: '+91 98200 11370', email: 'mohamed.k@demo-manufacturing.example', from: '01 Oct 2026, 11:00 AM', until: '—', location: 'Central Warehouse › Store', purpose: 'Calibration', remarks: '—', status: 'In Custody', transfers: 0,
      txn: 'CT-2026-01377', custodyType: 'Permanent', prevCustodian: 'Store', newCustodian: '—', handoverDate: '01 Oct 2026, 11:00 AM', handoverLocation: 'Central Warehouse › Store', handoverReason: 'Calibration duty', condition: 'Good', evidence: 'Signatures (both)', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Meera Iyer', '01 Oct 2026, 11:00 AM', 'CT-2026-01377 | Permanent')] },
    { id: 'AST-0022', name: 'Tugger Trolley', category: 'Tools', model: '–', serial: 'TK00127', custodian: 'Sanjay Patil', role: 'Supervisor', empId: 'EMP-00321', dept: 'Maintenance', unit: 'Operations', contact: '+91 98200 11507', email: 'rakesh.p@demo-manufacturing.example', from: '28 Sep 2026, 09:15 AM', until: '18 Nov 2026, 06:00 PM', location: 'Riverside Plant › Zone B', purpose: 'Repairs', remarks: '—', status: 'Pending Handover', transfers: 1,
      txn: 'CT-2026-01503', custodyType: 'Temporary', prevCustodian: 'Kabir Shah', newCustodian: 'Neha Kulkarni', handoverDate: '19 Nov 2026, 03:20 PM', handoverLocation: 'Riverside Plant › Zone B', handoverReason: 'Shift change', condition: 'Good', evidence: 'Sender signature + 1 photo', acceptance: 'Pending', movementRef: '—', approvalRequired: false, wf: 3,
      history: [ev('Asset scanned & condition verified', '19 Nov 2026, 03:25 PM', 'Condition: Good'), ev('Handover initiated by Sanjay Patil', '19 Nov 2026, 03:20 PM', 'CT-2026-01503 | To: Neha Kulkarni'), ev('Custody switched to Sanjay Patil', '28 Sep 2026, 09:15 AM', 'Previous: Kabir Shah')] },
    { id: 'AST-0044', name: 'CCTV Camera - Bullet', category: 'Test & Measurement', model: 'FLIR E8', serial: 'FE8-77120', custodian: 'Meera Iyer', role: 'Technician', empId: 'EMP-00555', dept: 'Maintenance', unit: 'Operations', contact: '+91 98200 11644', email: 'mohamed.k@demo-manufacturing.example', from: '14 Sep 2026, 10:00 AM', until: '—', location: 'Central Warehouse › Store', purpose: 'Inspections', remarks: '—', status: 'Pending Handover', transfers: 0,
      txn: 'CT-2026-01509', custodyType: 'Permanent', prevCustodian: 'Store', newCustodian: 'Kabir Shah', handoverDate: '20 Nov 2026, 08:45 AM', handoverLocation: 'Central Warehouse › Store', handoverReason: 'Role change', condition: 'Good', evidence: 'Sender signature + 2 photos', acceptance: 'Pending', movementRef: '—', approvalRequired: true, wf: 2,
      history: [ev('Asset scanned & condition verified', '20 Nov 2026, 08:50 AM', 'Condition: Good'), ev('Handover initiated by Meera Iyer', '20 Nov 2026, 08:45 AM', 'CT-2026-01509 | To: Kabir Shah'), ev('Custody accepted by Meera Iyer', '14 Sep 2026, 10:00 AM', 'Issued from Store')] },
    { id: 'AST-0001', name: 'Diesel Generator 250 kVA', category: 'Power Equipment', model: 'CAT DE110', serial: 'GN110-4521', custodian: 'Northwind Logistics (Transit)', role: 'Transit Carrier', empId: '—', dept: 'External Carrier', unit: 'Logistics', contact: '+91 98200 11781', email: 'dispatch@demo-manufacturing.example', from: '19 Nov 2026, 07:30 AM', until: '21 Nov 2026, 06:00 PM', location: 'Riverside Plant › Zone D', purpose: 'Inter-site transfer', remarks: 'In transit to Central Warehouse.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01497', custodyType: 'Transit', prevCustodian: 'Neha Kulkarni', newCustodian: '—', handoverDate: '19 Nov 2026, 07:30 AM', handoverLocation: 'Riverside Plant › Zone D', handoverReason: 'Movement to Central Warehouse', condition: 'Good', evidence: 'Signatures (both) + seal photo', acceptance: 'Accepted', movementRef: 'MV-2026-0412', approvalRequired: true, wf: 5,
      history: [ev('Transit custody accepted by carrier', '19 Nov 2026, 07:30 AM', 'CT-2026-01497 | MV-2026-0412'), ev('Handover approved', '18 Nov 2026, 05:00 PM', 'Approver: Logistics Manager'), ev('Handover initiated by Neha Kulkarni', '18 Nov 2026, 02:00 PM', 'Reason: Movement to Central Warehouse')] },
    { id: 'AST-0015', name: 'Electric Pallet Jack', category: 'Tools', model: 'DCD996', serial: 'DR44120', custodian: 'Kabir Shah', role: 'Technician', empId: 'EMP-00990', dept: 'Utilities', unit: 'Operations', contact: '+91 98200 11918', email: 'hassan.b@demo-manufacturing.example', from: '12 Sep 2026, 08:00 AM', until: '15 Nov 2026, 05:00 PM', location: 'Central Warehouse › Store', purpose: 'Installation', remarks: '—', status: 'In Custody', transfers: 0, closed: false,
      txn: 'CT-2026-01340', custodyType: 'Temporary', prevCustodian: 'Utilities Store', newCustodian: '—', handoverDate: '12 Sep 2026, 08:00 AM', handoverLocation: 'Central Warehouse › Store', handoverReason: 'Installation job', condition: 'Good', evidence: 'Signatures (both)', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Kabir Shah', '12 Sep 2026, 08:00 AM', 'CT-2026-01340 | Temporary')] },
    { id: 'AST-0047', name: 'Fire Alarm Panel', category: 'Test & Measurement', model: 'Fluke 729', serial: 'FC729-3310', custodian: 'Summit Service Partners', role: 'Calibration Vendor', empId: '—', dept: 'External Vendor', unit: 'Procurement', contact: '+91 98200 12055', email: 'service@demo-manufacturing.example', from: '11 Nov 2026, 10:00 AM', until: '25 Nov 2026, 05:00 PM', location: 'Vendor › Precision Service Partners', purpose: 'Annual calibration', remarks: 'Sent under PO-0772.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01488', custodyType: 'External', prevCustodian: 'Meera Iyer', newCustodian: '—', handoverDate: '11 Nov 2026, 10:00 AM', handoverLocation: 'Central Warehouse › Store', handoverReason: 'Annual calibration', condition: 'Good', evidence: 'Signatures (both) + delivery note', acceptance: 'Accepted', movementRef: 'MV-2026-0405', approvalRequired: true, wf: 5,
      history: [ev('External custody accepted by Summit Service Partners', '11 Nov 2026, 10:00 AM', 'CT-2026-01488 | External'), ev('Handover approved', '10 Nov 2026, 04:00 PM', 'Approver: Maintenance Manager')] }
  ], '2026-11-20'), 'id', { name: 'name', category: 'category', model: 'model', serial: 'serial' }), []));

  /** Completed handovers per asset (chain of custody); acceptances made on this screen are appended. */
  readonly chain = signal<Record<string, ChainEntry[]>>(CHAIN_SEED);
  readonly custodianTypes: CustodianType[] = ['Person', 'Team', 'Department', 'Vendor'];
  readonly custodyTypes: CType[] = ['Permanent', 'Temporary', 'Transit', 'External'];

  /** Contact details of known custodians, used when custody switches to a new person. */
  private readonly directory: Record<string, Person> = Object.fromEntries(
    this.rows().filter((r) => r.empId !== '—').map((r): [string, Person] => [r.custodian, { role: r.role, empId: r.empId, dept: r.dept, unit: r.unit, contact: r.contact, email: r.email }])
  );

  /** Reporting date: overdue status and overdue days are computed against this date. */
  asOf = signal(shellDateText('2026-11-20', '2026-11-20'));
  readonly asOfEnd = computed(() => new Date(`${this.asOf() || shellDateText('2026-11-20', '2026-11-20')}T23:59:59`));
  readonly asOfLabel = computed(() => fmtDate(this.asOfEnd()));

  readonly kpis = computed(() => {
    const l = this.siteRows();
    const bad = l.filter((r) => this.statusOf(r) === 'Overdue').length;
    return [
      { label: 'Assets Under Custody', value: String(l.length), tone: 'purple' }, { label: 'Active Custodians', value: String(new Set(l.map((r) => r.custodian)).size), tone: 'green' },
      { label: 'Custody Transfers', value: String(l.reduce((n, r) => n + r.transfers, 0)), tone: 'blue' }, { label: `Overdue Returns (as of ${this.asOfLabel()})`, value: String(bad), tone: 'amber' },
      { label: 'Custody Exceptions', value: String(l.filter((r) => r.condition !== 'Good' || r.acceptance === 'Pending').length), tone: 'red' }, { label: 'Custody Compliance', value: this.compliance().pct.toFixed(1) + '%', tone: 'lilac' }
    ];
  });
  readonly actions = [['⇄', 'Transfer Custody'], ['🤝', 'Handover'], ['↦', 'Check-Out'], ['↤', 'Check-In'], ['📅', 'Extend Custody'], ['👤', 'Release Custody'], ['🕘', 'View History'], ['⬇', 'Download Report']];
  readonly categories = [...new Set(this.rows().map((r) => r.category))];
  readonly types = [...new Set(this.rows().map((r) => r.name))];
  readonly custodians = [...new Set(this.rows().map((r) => r.custodian))];
  readonly locations = [...new Set(this.rows().map((r) => r.location))];
  readonly stepTitles = ['Initiate Handover', 'Scan & Condition', 'Approval (if required)', 'Receiver Accepts', 'Custody Switched'];

  d = signal({ category: '', type: '', custodian: '', status: '', location: '', range: shellDateText('2026-11-01', '2026-11-20') });
  applied = signal({ category: '', type: '', custodian: '', status: '', location: '', range: '' });
  search = signal(''); tab = signal<Tab>('register'); pageSize = signal(5); page = signal(1); selectedId = signal('AST-0049'); toast = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => this.page.set(1)); });
  }

  /** Whole days past the expected return date, measured at the end of the reporting date (0 if not overdue). */
  overdueDays(r: Row): number {
    const due = toDate(r.until);
    if (!due) return 0;
    const diff = this.asOfEnd().getTime() - due.getTime();
    return diff > 0 ? Math.max(1, Math.floor(diff / DAY)) : 0;
  }
  custodianTypeOf(name: string): CustodianType { return CUSTODIAN_TYPES[name] ?? 'Person'; }
  statusOf(r: Row): CStatus { return r.status === 'Pending Handover' ? 'Pending Handover' : this.overdueDays(r) > 0 ? 'Overdue' : 'In Custody'; }

  readonly counts = computed(() => ({ handover: this.siteRows().filter((r) => r.status === 'Pending Handover').length, transfers: this.siteRows().filter((r) => r.transfers > 0).length, overdue: this.siteRows().filter((r) => this.statusOf(r) === 'Overdue').length, history: this.historyRows().length }));
  /** Filters + search, independent of the active tab. */
  private readonly matching = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!f.category || r.category === f.category) && (!f.type || r.name === f.type) && (!f.custodian || r.custodian === f.custodian) && (!f.status || this.statusOf(r) === f.status) && (!f.location || r.location === f.location) &&
      (!q || [r.id, r.name, r.custodian, r.txn, r.newCustodian, r.prevCustodian].some((v) => v.toLowerCase().includes(q))));
  });
  readonly filtered = computed(() => {
    const t = this.tab();
    return this.matching().filter((r) =>
      t === 'register' || t === 'history' || (t === 'handover' && r.status === 'Pending Handover') || (t === 'transfers' && r.transfers > 0) || (t === 'overdue' && this.statusOf(r) === 'Overdue'));
  });
  readonly historyRows = computed<HistRow[]>(() => {
    const out: HistRow[] = [];
    for (const r of this.matching()) for (const e of r.history) out.push({ txn: r.txn, id: r.id, name: r.name, ...e });
    return out.sort((a, b) => (toDate(b.when)?.getTime() ?? 0) - (toDate(a.when)?.getTime() ?? 0));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((r) => r.id === this.selectedId()) ?? this.siteRows()[0] ?? this.rows()[0]);

  /** 5-step handover workflow of the selected asset (open handover, or the last completed one). */
  readonly workflow = computed<Step[]>(() => {
    const r = this.sel();
    return this.stepTitles.map((title, i) => {
      const skipped = i === 2 && !r.approvalRequired;
      const state: StepState = i < r.wf ? (skipped ? 'skip' : 'done') : i === r.wf ? 'cur' : 'todo';
      const note = [
        i < r.wf ? `By ${r.status === 'Pending Handover' ? r.custodian : r.prevCustodian}` : 'Current custodian',
        i < r.wf ? `Condition: ${r.condition}` : 'Scan + verify condition',
        skipped ? 'Not required' : i < r.wf ? 'Approved' : 'Awaiting approver',
        i < r.wf ? 'Accepted' : `Awaiting ${r.status === 'Pending Handover' ? r.newCustodian : 'receiver'}`,
        i < r.wf ? 'New custody active' : 'Previous custody closed on acceptance'
      ][i];
      return { title, note, state };
    });
  });
  /** Full chain of custody of the selected asset: every completed handover plus the open one (if any), newest first. */
  readonly chainRows = computed<ChainRow[]>(() => {
    const r = this.sel();
    const done: ChainEntry[] = this.chain()[r.id] ?? [];
    const open: ChainEntry[] = r.status === 'Pending Handover'
      ? [{ txn: r.txn, from: r.custodian, to: r.newCustodian, custodyType: r.custodyType, date: r.handoverDate, location: r.handoverLocation, reason: r.handoverReason, condition: r.condition, evidence: r.evidence, receivedBy: '—', acceptance: 'Pending', acceptedAt: '—' }]
      : [];
    return [...done, ...open].map((e, i): ChainRow => ({
      ...e, seq: i + 1, fromType: this.custodianTypeOf(e.from), toType: this.custodianTypeOf(e.to), open: e.acceptance === 'Pending',
      accountable: e.acceptance === 'Accepted' ? e.to : e.from
    })).reverse();
  });

  /** Custody compliance for the records in scope (the KPI tile shows the organisation-wide figure). */
  readonly compliance = computed(() => {
    const rows = this.siteRows(), total = rows.length || 1;
    const acknowledged = rows.filter((r) => r.acceptance === 'Accepted').length;
    const valid = rows.filter((r) => r.empId !== '—' || this.custodianTypeOf(r.custodian) !== 'Person').length;
    const overdue = rows.filter((r) => this.statusOf(r) === 'Overdue').length;
    const discrepancies = rows.filter((r) => r.condition === 'Damaged').length;
    const compliant = rows.filter((r) => r.acceptance === 'Accepted' && this.statusOf(r) !== 'Overdue' && r.condition !== 'Damaged').length;
    return { total: rows.length, acknowledged, valid, overdue, discrepancies, compliant, pct: Math.round((compliant / total) * 1000) / 10 };
  });

  readonly nextAction = computed(() => {
    const r = this.sel();
    if (r.status !== 'Pending Handover') return '';
    return r.wf <= 1 ? 'Confirm Scan & Condition' : r.wf === 2 ? 'Approve Handover' : 'Accept Handover';
  });

  /** Custody history of the selected asset, plus the expected return as an upcoming item. */
  readonly timeline = computed(() => {
    const r = this.sel();
    const items = r.history.map((e, i) => ({ ...e, cur: i === 0, upcoming: false }));
    return r.until === '—' ? items : [{ title: 'Return / Check-In (Expected)', when: r.until, note: this.overdueDays(r) ? `${this.overdueDays(r)} day(s) overdue as of ${this.asOfLabel()}` : '', cur: false, upcoming: true }, ...items];
  });

  upd(k: 'category' | 'type' | 'custodian' | 'status' | 'location' | 'range', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { category: '', type: '', custodian: '', status: '', location: '', range: '' }; this.d.set({ ...e, range: shellDateText('2026-11-01', '2026-11-20') }); this.applied.set(e); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  initials(n: string): string { return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: CStatus): string { return s === 'In Custody' ? 'ok' : s === 'Overdue' ? 'warn' : 'pend'; }
  typeClass(t: CType): string { return t === 'Permanent' ? 'perm' : t === 'Temporary' ? 'temp' : t === 'External' ? 'ext' : 'trans'; }
  ctClass(t: CustodianType): string { return t === 'Person' ? 'ct-p' : t === 'Team' ? 'ct-t' : t === 'Department' ? 'ct-d' : 'ct-v'; }
  act(label: string): void {
    if (label === 'Handover') { this.initiate(); return; }
    this.flash(`${label}: ${this.sel().id}`);
  }

  /** Step 1 — the current custodian starts a handover; they stay accountable until the receiver accepts. */
  initiate(): void {
    const r = this.sel();
    if (r.status === 'Pending Handover') { this.flash(`${r.id}: handover ${r.txn} already in progress.`); return; }
    const to = Object.keys(this.directory).find((n) => n !== r.custodian) ?? '—';
    const now = fmtDateTime(new Date());
    const txn = `CT-2026-${String(1510 + this.rows().filter((x) => x.wf < 5).length).padStart(5, '0')}`;
    this.patch(r.id, { status: 'Pending Handover', newCustodian: to, txn, wf: 1, acceptance: 'Pending', approvalRequired: r.custodyType === 'Permanent',
      handoverDate: now, handoverLocation: r.location, handoverReason: 'Handover', condition: '—', evidence: 'Sender signature pending', movementRef: '—',
      history: [ev(`Handover initiated by ${r.custodian}`, now, `${txn} | To: ${to}`), ...r.history] });
    this.setTab('handover');
    this.flash(`${r.id}: handover ${txn} initiated to ${to}.`);
  }

  /** Advances the open handover of the selected asset by one step (local only). */
  advance(): void {
    const r = this.sel();
    if (r.status !== 'Pending Handover') return;
    const now = fmtDateTime(new Date());
    if (r.wf <= 1) {
      this.patch(r.id, { wf: r.approvalRequired ? 2 : 3, condition: 'Good', evidence: 'Sender signature + 1 photo', history: [ev('Asset scanned & condition verified', now, 'Condition: Good'), ...r.history] });
      this.flash(`${r.id}: scan & condition confirmed.`);
    } else if (r.wf === 2) {
      this.patch(r.id, { wf: 3, history: [ev('Handover approved', now, 'Approver: Line Manager'), ...r.history] });
      this.flash(`${r.id}: handover approved — awaiting ${r.newCustodian}.`);
    } else {
      const to = r.newCustodian, p = this.directory[to];
      const entry: ChainEntry = { txn: r.txn, from: r.custodian, to, custodyType: r.custodyType, date: r.handoverDate, location: r.handoverLocation, reason: r.handoverReason,
        condition: r.condition, evidence: 'Signatures (both) + 1 photo', receivedBy: to, acceptance: 'Accepted', acceptedAt: now };
      this.chain.update((c) => ({ ...c, [r.id]: [...(c[r.id] ?? []), entry] }));
      this.patch(r.id, { ...(p ?? {}), status: 'In Custody', wf: 5, acceptance: 'Accepted', prevCustodian: r.custodian, custodian: to, newCustodian: '—', from: now, transfers: r.transfers + 1,
        evidence: 'Signatures (both) + 1 photo',
        history: [ev(`Custody switched to ${to}`, now, `${r.txn} | Previous: ${r.custodian} (custody closed)`), ev(`Handover accepted by ${to}`, now, 'Receiver signature captured'), ...r.history] });
      this.flash(`${r.id}: ${to} accepted — custody switched from ${r.custodian}.`);
    }
  }

  private patch(id: string, p: Partial<Row>): void { this.rows.update((l) => l.map((r) => (r.id === id ? { ...r, ...p } : r))); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2500); }
}
