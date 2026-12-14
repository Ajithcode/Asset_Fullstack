import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf } from 'shared-ui';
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
  'IT Store': 'Department', 'Maintenance Store': 'Department', 'Utilities Store': 'Department', 'Facilities Store': 'Department', 'Plant A Warehouse Store': 'Department',
  'Line-02 Shift Team': 'Team', 'Power Systems Team': 'Team',
  'Northwind Logistics (Transit)': 'Vendor', 'Precision Calibration LLC': 'Vendor', 'Lenovo Gulf (Supplier)': 'Vendor'
};
/** Completed handovers per asset, oldest first (sample ledger; the open handover is appended live). */
const CHAIN_SEED: Record<string, ChainEntry[]> = {
  'LT-00341': [
    ce('CT-2026-00912', 'Lenovo Gulf (Supplier)', 'IT Store', 'Permanent', '02 Mar 2026, 10:00 AM', 'HQ › Receiving Bay', 'Goods receipt (GRN-2026-0311)', 'New', 'Delivery note + GRN', 'Faisal A. (Store Keeper)'),
    ce('CT-2026-01452', 'IT Store', 'Rohan Desai', 'Temporary', '10 Oct 2026, 09:30 AM', 'HQ › IT Store', 'Project deployment', 'Good', 'Signatures (both) + 2 photos', 'Rohan Desai')],
  'FL-00056': [
    ce('CT-2026-00140', 'Plant A Warehouse Store', 'Sanjay P.', 'Permanent', '15 Jan 2026, 08:00 AM', 'Plant A › Warehouse', 'Operator allocation', 'Good', 'Signatures (both) + 3 photos', 'Sanjay P.'),
    ce('CT-2026-01431', 'Sanjay P.', 'Neha K.', 'Permanent', '08 Oct 2026, 10:15 AM', 'Plant A › Warehouse', 'Team reassignment', 'Good', 'Signatures (both) + 4 photos', 'Neha K.')],
  'PR-00218': [
    ce('CT-2026-01390', 'Facilities Store', 'Meera I.', 'Temporary', '02 Oct 2026, 09:10 AM', 'HQ › Facilities Store', 'Office set-up', 'Good', 'Signatures (both)', 'Meera I.'),
    ce('CT-2026-01418', 'Meera I.', 'Vikram J.', 'Temporary', '05 Oct 2026, 02:30 PM', 'HQ › Admin Area', 'Cover during leave', 'Fair', 'Signatures (both) + 1 photo', 'Vikram J.')],
  'MM-00567': [ce('CT-2026-01377', 'Maintenance Store', 'Meera I.', 'Permanent', '01 Oct 2026, 11:00 AM', 'Plant B › Maintenance', 'Calibration duty', 'Good', 'Signatures (both)', 'Meera I.')],
  'TL-00127': [
    ce('CT-2026-00877', 'Maintenance Store', 'Line-02 Shift Team', 'Temporary', '04 Aug 2026, 07:00 AM', 'Plant A › Line-02', 'Line shutdown works', 'Good', 'Signatures (both)', 'Kabir S. (Team Lead)'),
    ce('CT-2026-01112', 'Line-02 Shift Team', 'Kabir S.', 'Temporary', '30 Aug 2026, 06:00 PM', 'Plant A › Line-02', 'Team handover to lead', 'Good', 'Signatures (both)', 'Kabir S.'),
    ce('CT-2026-01299', 'Kabir S.', 'Sanjay P.', 'Temporary', '28 Sep 2026, 09:15 AM', 'Plant A › Line-02', 'Repairs', 'Good', 'Signatures (both) + 1 photo', 'Sanjay P.')],
  'CAM-00088': [ce('CT-2026-01204', 'Maintenance Store', 'Meera I.', 'Permanent', '14 Sep 2026, 10:00 AM', 'Plant B › Maintenance', 'Inspections', 'Good', 'Signatures (both)', 'Meera I.')],
  'AST-0001': [
    ce('CT-2026-00431', 'Power Systems Team', 'Neha K.', 'Permanent', '12 Apr 2026, 09:00 AM', 'Plant A › Power House', 'Standby duty', 'Good', 'Signatures (both) + 2 photos', 'Neha K.'),
    ce('CT-2026-01497', 'Neha K.', 'Northwind Logistics (Transit)', 'Transit', '19 Nov 2026, 07:30 AM', 'Plant A › Dispatch Bay', 'Movement to Plant B (MV-2026-0412)', 'Good', 'Signatures (both) + seal photo', 'Imran S. (Driver)')],
  'DR-00412': [ce('CT-2026-01340', 'Utilities Store', 'Kabir S.', 'Temporary', '12 Sep 2026, 08:00 AM', 'Plant B › Utility Store', 'Installation job', 'Good', 'Signatures (both)', 'Kabir S.')],
  'CAL-00019': [
    ce('CT-2026-00655', 'Maintenance Store', 'Meera I.', 'Permanent', '20 Jun 2026, 09:00 AM', 'Plant B › Maintenance', 'Calibration duty', 'Good', 'Signatures (both)', 'Meera I.'),
    ce('CT-2026-01488', 'Meera I.', 'Precision Calibration LLC', 'External', '11 Nov 2026, 10:00 AM', 'Plant B › Maintenance', 'Annual calibration (PO-2026-0772)', 'Good', 'Signatures (both) + delivery note', 'Joseph T. (Vendor Rep.)')]
};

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

  readonly rows = signal<Row[]>([
    { id: 'LT-00341', name: 'Laptop', category: 'IT Equipment', model: 'ThinkPad T14', serial: 'PF35784522', custodian: 'Rohan Desai', role: 'IT Specialist', empId: 'EMP-01456', dept: 'IT Department', unit: 'Operations', contact: '+971 50 123 4567', email: 'ahmed.khan@dcs.ae', from: '10 Oct 2026, 09:30 AM', until: '20 Nov 2026, 06:00 PM', location: 'HQ › IT Department', purpose: 'Project Deployment', remarks: 'Assigned for project work at HQ.', status: 'In Custody', transfers: 0,
      txn: 'CT-2026-01452', custodyType: 'Temporary', prevCustodian: 'IT Store', newCustodian: '—', handoverDate: '10 Oct 2026, 09:30 AM', handoverLocation: 'HQ › IT Store', handoverReason: 'Project deployment', condition: 'Good', evidence: 'Signatures (both) + 2 photos', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Rohan Desai', '10 Oct 2026, 09:30 AM', 'CT-2026-01452 | Temporary'), ev('Issued from IT Store', '10 Oct 2026, 09:10 AM', 'Condition: Good')] },
    { id: 'FL-00056', name: 'Forklift', category: 'Material Handling', model: 'H25D', serial: 'FK88120', custodian: 'Neha K.', role: 'Warehouse Lead', empId: 'EMP-01102', dept: 'Warehouse', unit: 'Operations', contact: '+971 50 222 1100', email: 'naveen.r@dcs.ae', from: '08 Oct 2026, 10:15 AM', until: '—', location: 'Plant A › Warehouse', purpose: 'Loading', remarks: 'Daily use.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01431', custodyType: 'Permanent', prevCustodian: 'Sanjay P.', newCustodian: '—', handoverDate: '08 Oct 2026, 10:15 AM', handoverLocation: 'Plant A › Warehouse', handoverReason: 'Team reassignment', condition: 'Good', evidence: 'Signatures (both) + 4 photos', acceptance: 'Accepted', movementRef: 'MV-2026-0388', approvalRequired: true, wf: 5,
      history: [ev('Custody switched to Neha K.', '08 Oct 2026, 10:15 AM', 'CT-2026-01431 | Previous: Sanjay P.'), ev('Handover approved', '08 Oct 2026, 09:40 AM', 'Approver: Operations Manager'), ev('Handover initiated by Sanjay P.', '07 Oct 2026, 04:00 PM', 'Reason: Team reassignment')] },
    { id: 'PR-00218', name: 'Printer', category: 'Office Equipment', model: 'HP M506', serial: 'PR55012', custodian: 'Vikram J.', role: 'Office Admin', empId: 'EMP-00877', dept: 'Admin', unit: 'Corporate', contact: '+971 50 333 2200', email: 'sami.m@dcs.ae', from: '05 Oct 2026, 02:30 PM', until: '19 Nov 2026, 06:00 PM', location: 'HQ › Admin Area', purpose: 'Office Use', remarks: '—', status: 'In Custody', transfers: 2,
      txn: 'CT-2026-01418', custodyType: 'Temporary', prevCustodian: 'Meera I.', newCustodian: '—', handoverDate: '05 Oct 2026, 02:30 PM', handoverLocation: 'HQ › Admin Area', handoverReason: 'Cover during leave', condition: 'Fair', evidence: 'Signatures (both) + 1 photo', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody switched to Vikram J.', '05 Oct 2026, 02:30 PM', 'CT-2026-01418 | Previous: Meera I.'), ev('Custody switched to Meera I.', '02 Oct 2026, 09:10 AM', 'CT-2026-01390 | Previous: Facilities Store')] },
    { id: 'MM-00567', name: 'Measurement Meter', category: 'Test & Measurement', model: 'Fluke 87V', serial: 'FL87V991', custodian: 'Meera I.', role: 'Technician', empId: 'EMP-00555', dept: 'Maintenance', unit: 'Operations', contact: '+971 50 444 3300', email: 'mohamed.k@dcs.ae', from: '01 Oct 2026, 11:00 AM', until: '—', location: 'Plant B › Maintenance', purpose: 'Calibration', remarks: '—', status: 'In Custody', transfers: 0,
      txn: 'CT-2026-01377', custodyType: 'Permanent', prevCustodian: 'Maintenance Store', newCustodian: '—', handoverDate: '01 Oct 2026, 11:00 AM', handoverLocation: 'Plant B › Maintenance', handoverReason: 'Calibration duty', condition: 'Good', evidence: 'Signatures (both)', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Meera I.', '01 Oct 2026, 11:00 AM', 'CT-2026-01377 | Permanent')] },
    { id: 'TL-00127', name: 'Tool Kit (Heavy Duty)', category: 'Tools', model: '–', serial: 'TK00127', custodian: 'Sanjay P.', role: 'Supervisor', empId: 'EMP-00321', dept: 'Maintenance', unit: 'Operations', contact: '+971 50 555 4400', email: 'rakesh.p@dcs.ae', from: '28 Sep 2026, 09:15 AM', until: '18 Nov 2026, 06:00 PM', location: 'Plant A › Line-02', purpose: 'Repairs', remarks: '—', status: 'Pending Handover', transfers: 1,
      txn: 'CT-2026-01503', custodyType: 'Temporary', prevCustodian: 'Kabir S.', newCustodian: 'Neha K.', handoverDate: '19 Nov 2026, 03:20 PM', handoverLocation: 'Plant A › Line-02', handoverReason: 'Shift change', condition: 'Good', evidence: 'Sender signature + 1 photo', acceptance: 'Pending', movementRef: '—', approvalRequired: false, wf: 3,
      history: [ev('Asset scanned & condition verified', '19 Nov 2026, 03:25 PM', 'Condition: Good'), ev('Handover initiated by Sanjay P.', '19 Nov 2026, 03:20 PM', 'CT-2026-01503 | To: Neha K.'), ev('Custody switched to Sanjay P.', '28 Sep 2026, 09:15 AM', 'Previous: Kabir S.')] },
    { id: 'CAM-00088', name: 'Thermal Camera', category: 'Test & Measurement', model: 'FLIR E8', serial: 'FE8-77120', custodian: 'Meera I.', role: 'Technician', empId: 'EMP-00555', dept: 'Maintenance', unit: 'Operations', contact: '+971 50 444 3300', email: 'mohamed.k@dcs.ae', from: '14 Sep 2026, 10:00 AM', until: '—', location: 'Plant B › Maintenance', purpose: 'Inspections', remarks: '—', status: 'Pending Handover', transfers: 0,
      txn: 'CT-2026-01509', custodyType: 'Permanent', prevCustodian: 'Maintenance Store', newCustodian: 'Kabir S.', handoverDate: '20 Nov 2026, 08:45 AM', handoverLocation: 'Plant B › Maintenance', handoverReason: 'Role change', condition: 'Good', evidence: 'Sender signature + 2 photos', acceptance: 'Pending', movementRef: '—', approvalRequired: true, wf: 2,
      history: [ev('Asset scanned & condition verified', '20 Nov 2026, 08:50 AM', 'Condition: Good'), ev('Handover initiated by Meera I.', '20 Nov 2026, 08:45 AM', 'CT-2026-01509 | To: Kabir S.'), ev('Custody accepted by Meera I.', '14 Sep 2026, 10:00 AM', 'Issued from Maintenance Store')] },
    { id: 'AST-0001', name: 'Generator', category: 'Power Equipment', model: 'CAT DE110', serial: 'GN110-4521', custodian: 'Northwind Logistics (Transit)', role: 'Transit Carrier', empId: '—', dept: 'External Carrier', unit: 'Logistics', contact: '+971 4 800 2000', email: 'dispatch@aflogistics.ae', from: '19 Nov 2026, 07:30 AM', until: '21 Nov 2026, 06:00 PM', location: 'Plant A › Dispatch Bay', purpose: 'Inter-site transfer', remarks: 'In transit to Plant B.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01497', custodyType: 'Transit', prevCustodian: 'Neha K.', newCustodian: '—', handoverDate: '19 Nov 2026, 07:30 AM', handoverLocation: 'Plant A › Dispatch Bay', handoverReason: 'Movement to Plant B', condition: 'Good', evidence: 'Signatures (both) + seal photo', acceptance: 'Accepted', movementRef: 'MV-2026-0412', approvalRequired: true, wf: 5,
      history: [ev('Transit custody accepted by carrier', '19 Nov 2026, 07:30 AM', 'CT-2026-01497 | MV-2026-0412'), ev('Handover approved', '18 Nov 2026, 05:00 PM', 'Approver: Logistics Manager'), ev('Handover initiated by Neha K.', '18 Nov 2026, 02:00 PM', 'Reason: Movement to Plant B')] },
    { id: 'DR-00412', name: 'Drill', category: 'Tools', model: 'DCD996', serial: 'DR44120', custodian: 'Kabir S.', role: 'Technician', empId: 'EMP-00990', dept: 'Utilities', unit: 'Operations', contact: '+971 50 666 5500', email: 'hassan.b@dcs.ae', from: '12 Sep 2026, 08:00 AM', until: '15 Nov 2026, 05:00 PM', location: 'Plant B › Utility Room', purpose: 'Installation', remarks: '—', status: 'In Custody', transfers: 0, closed: false,
      txn: 'CT-2026-01340', custodyType: 'Temporary', prevCustodian: 'Utilities Store', newCustodian: '—', handoverDate: '12 Sep 2026, 08:00 AM', handoverLocation: 'Plant B › Utility Store', handoverReason: 'Installation job', condition: 'Good', evidence: 'Signatures (both)', acceptance: 'Accepted', movementRef: '—', approvalRequired: false, wf: 5,
      history: [ev('Custody accepted by Kabir S.', '12 Sep 2026, 08:00 AM', 'CT-2026-01340 | Temporary')] },
    { id: 'CAL-00019', name: 'Pressure Calibrator', category: 'Test & Measurement', model: 'Fluke 729', serial: 'FC729-3310', custodian: 'Precision Calibration LLC', role: 'Calibration Vendor', empId: '—', dept: 'External Vendor', unit: 'Procurement', contact: '+971 4 330 1200', email: 'service@precisioncal.ae', from: '11 Nov 2026, 10:00 AM', until: '25 Nov 2026, 05:00 PM', location: 'Vendor › Precision Calibration Lab', purpose: 'Annual calibration', remarks: 'Sent under PO-2026-0772.', status: 'In Custody', transfers: 1,
      txn: 'CT-2026-01488', custodyType: 'External', prevCustodian: 'Meera I.', newCustodian: '—', handoverDate: '11 Nov 2026, 10:00 AM', handoverLocation: 'Plant B › Maintenance', handoverReason: 'Annual calibration', condition: 'Good', evidence: 'Signatures (both) + delivery note', acceptance: 'Accepted', movementRef: 'MV-2026-0405', approvalRequired: true, wf: 5,
      history: [ev('External custody accepted by Precision Calibration LLC', '11 Nov 2026, 10:00 AM', 'CT-2026-01488 | External'), ev('Handover approved', '10 Nov 2026, 04:00 PM', 'Approver: Maintenance Manager')] }
  ]);

  /** Completed handovers per asset (chain of custody); acceptances made on this screen are appended. */
  readonly chain = signal<Record<string, ChainEntry[]>>(CHAIN_SEED);
  readonly custodianTypes: CustodianType[] = ['Person', 'Team', 'Department', 'Vendor'];
  readonly custodyTypes: CType[] = ['Permanent', 'Temporary', 'Transit', 'External'];

  /** Contact details of known custodians, used when custody switches to a new person. */
  private readonly directory: Record<string, Person> = Object.fromEntries(
    this.rows().filter((r) => r.empId !== '—').map((r): [string, Person] => [r.custodian, { role: r.role, empId: r.empId, dept: r.dept, unit: r.unit, contact: r.contact, email: r.email }])
  );

  /** Reporting date: overdue status and overdue days are computed against this date. */
  asOf = signal('2026-11-20');
  readonly asOfEnd = computed(() => new Date(`${this.asOf() || '2026-11-20'}T23:59:59`));
  readonly asOfLabel = computed(() => fmtDate(this.asOfEnd()));

  readonly kpis = computed(() => [
    { label: 'Assets Under Custody', value: '18,450', tone: 'purple' }, { label: 'Active Custodians', value: '1,245', tone: 'green' },
    { label: 'Custody Transfers (MTD)', value: '326', tone: 'blue' }, { label: `Overdue Returns (as of ${this.asOfLabel()})`, value: '24', tone: 'amber' },
    { label: 'Custody Exceptions', value: '8', tone: 'red' }, { label: 'Custody Compliance', value: '98.5%', tone: 'lilac' }
  ]);
  readonly actions = [['⇄', 'Transfer Custody'], ['🤝', 'Handover'], ['↦', 'Check-Out'], ['↤', 'Check-In'], ['📅', 'Extend Custody'], ['👤', 'Release Custody'], ['🕘', 'View History'], ['⬇', 'Download Report']];
  readonly categories = [...new Set(this.rows().map((r) => r.category))];
  readonly types = [...new Set(this.rows().map((r) => r.name))];
  readonly custodians = [...new Set(this.rows().map((r) => r.custodian))];
  readonly locations = [...new Set(this.rows().map((r) => r.location))];
  readonly stepTitles = ['Initiate Handover', 'Scan & Condition', 'Approval (if required)', 'Receiver Accepts', 'Custody Switched'];

  d = signal({ category: '', type: '', custodian: '', status: '', location: '', range: '2026-11-01' });
  applied = signal({ category: '', type: '', custodian: '', status: '', location: '', range: '' });
  search = signal(''); tab = signal<Tab>('register'); pageSize = signal(5); page = signal(1); selectedId = signal('LT-00341'); toast = signal('');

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
  reset(): void { const e = { category: '', type: '', custodian: '', status: '', location: '', range: '' }; this.d.set({ ...e, range: '2026-11-01' }); this.applied.set(e); this.search.set(''); this.page.set(1); }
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
