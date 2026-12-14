import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FE user entered, BE backend generated, FD field device, LM linked module. */
type Src = 'FE' | 'BE' | 'FD' | 'LM';
type TType = 'Inter-site' | 'Inter-department' | 'Project' | 'External';
type Status = 'Requested' | 'Approved' | 'In Transit' | 'On Loan' | 'Extended' | 'Overdue' | 'Return Initiated' | 'Returned' | 'Rejected';
type Cond = 'Good' | 'Fair' | 'Poor' | 'Damaged';
type Dialog = '' | 'new' | 'ext' | 'ret';
interface Hist { at: string; by: string; text: string; src: Src; }
interface ExtReq { date: string; reason: string; by: string; }
interface Tt {
  id: string; assetId: string; assetName: string; type: TType;
  /** Owning (lending) site — used for the site filter and header site scope. */
  site: string; from: string; to: string;
  borrower: string; borrowerOrg: string; purpose: string; requestedBy: string;
  /** Dates as 'YYYY-MM-DD'; '' when not reached yet. */
  requested: string; start: string; issued: string; expected: string; returned: string;
  /** Stored lifecycle status. 'Overdue' is derived from the expected return date. */
  status: Exclude<Status, 'Overdue'>;
  gp: string; mr: string; condIssue: Cond | ''; condReturn: Cond | ''; returnNotes: string;
  extReq: ExtReq | null; extensions: number; reminders: number; rejectReason: string;
  history: Hist[];
}
type Seed = Omit<Tt, 'history' | 'extReq' | 'extensions' | 'reminders' | 'rejectReason' | 'returnNotes' | 'condReturn' | 'returned'>
  & Partial<Pick<Tt, 'extReq' | 'extensions' | 'reminders' | 'rejectReason' | 'returnNotes' | 'condReturn' | 'returned'>>;
interface NewForm { assetId: string; type: TType; from: string; to: string; borrower: string; purpose: string; start: string; expected: string; gp: boolean; }

const STEPS = ['Requested', 'Approved', 'Issued / In Transit', 'On Loan', 'Return Initiated', 'Returned'];
const STATUSES: Status[] = ['Requested', 'Approved', 'In Transit', 'On Loan', 'Extended', 'Overdue', 'Return Initiated', 'Returned', 'Rejected'];
const TYPES: TType[] = ['Inter-site', 'Inter-department', 'Project', 'External'];
const CONDS: Cond[] = ['Good', 'Fair', 'Poor', 'Damaged'];
const ACTIVE: Status[] = ['In Transit', 'On Loan', 'Extended', 'Return Initiated'];
/** Sample-data "today". */
const TODAY = shellDateText('2026-12-10', '2026-12-10');
const DAY = 86_400_000;
const ME = 'You (Asset Controller)';
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

const ASSETS = mockOnly(() => [
  { id: 'AST-0044', name: 'CCTV Camera - Bullet', site: 'Riverside Plant', loc: 'Riverside Plant › Loading Bay' },
  { id: 'AST-0045', name: 'CCTV Camera - Bullet', site: 'Tech Park Office', loc: 'Tech Park Office › Floor 1' },
  { id: 'AST-0017', name: 'Platform Trolley', site: 'Tech Park Office', loc: 'Tech Park Office › Store' },
  { id: 'AST-0028', name: 'CCTV Camera - Dome', site: 'Riverside Plant', loc: 'Riverside Plant › Store' },
  { id: 'AST-0015', name: 'Electric Pallet Jack', site: 'Central Warehouse', loc: 'Central Warehouse › Store' },
  { id: 'AST-0044', name: 'CCTV Camera - Bullet', site: 'Central Warehouse', loc: 'Central Warehouse › Store' },
  { id: 'AST-0053', name: 'UPS 60 kVA', site: 'Tech Park Office', loc: 'Tech Park Office › Store' },
  { id: 'AST-0045', name: 'CCTV Camera - Bullet', site: 'Central Warehouse', loc: 'Central Warehouse › Zone A' },
  { id: 'AST-0011', name: 'UPS 100 kVA', site: 'Tech Park Office', loc: 'Tech Park Office › Staging Room' }
], []);

const SEED: Seed[] = mockOnly(() => shellDates<Seed[]>([
  { id: 'TT-2026-0151', assetId: 'AST-0001', assetName: 'Diesel Generator 250 kVA', type: 'Project', site: 'Riverside Plant', from: 'Riverside Plant › Loading Bay', to: 'Project Falcon – Tech Park Office', borrower: 'Neha Kulkarni', borrowerOrg: 'Production', purpose: 'Temporary power for site office during grid outage works', requestedBy: 'Neha Kulkarni', requested: '2026-11-17', start: '2026-11-20', issued: '2026-11-20', expected: '2026-12-12', status: 'On Loan', gp: 'GP-2026-0091', mr: 'MR-2026-0131', condIssue: 'Good' },
  { id: 'TT-2026-0152', assetId: 'AST-0044', assetName: 'CCTV Camera - Bullet', type: 'Inter-department', site: 'Tech Park Office', from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Facilities Department', borrower: 'Vikram Joshi', borrowerOrg: 'Facilities', purpose: 'Electrical panel hotspot survey – Floors 10-16', requestedBy: 'Vikram Joshi', requested: '2026-11-28', start: '2026-12-01', issued: '2026-12-01', expected: '2026-12-08', status: 'On Loan', gp: '', mr: 'MR-2026-0133', condIssue: 'Good', reminders: 1 },
  { id: 'TT-2026-0153', assetId: 'AST-0004', assetName: 'HVAC Chiller 120 TR', type: 'External', site: 'Central Warehouse', from: 'Central Warehouse › Store', to: 'Al Naboodah Contracting (Contractor)', borrower: 'Rashid T.', borrowerOrg: 'Apex Industrial Supplies', purpose: 'Flange bolting for pipeline tie-in (PO-0812)', requestedBy: 'Aarav Mehta', requested: '2026-11-06', start: '2026-11-10', issued: '2026-11-10', expected: '2026-11-30', status: 'On Loan', gp: 'GP-2026-0088', mr: 'MR-2026-0124', condIssue: 'Good', reminders: 2, extReq: { date: '2026-12-20', reason: 'Tie-in shutdown moved by client; 10 more working days needed.', by: 'Rashid T.' } },
  { id: 'TT-2026-0154', assetId: 'AST-0049', assetName: 'Business Laptop', type: 'Inter-site', site: 'Tech Park Office', from: 'Tech Park Office › Floor 1', to: 'Central Warehouse › Admin Office', borrower: 'Meera Iyer', borrowerOrg: 'Central Warehouse Operations', purpose: 'Temporary replacement while own laptop is under repair', requestedBy: 'Meera Iyer', requested: '2026-12-07', start: '2026-12-09', issued: '2026-12-09', expected: '2026-12-31', status: 'In Transit', gp: 'GP-2026-0094', mr: 'MR-2026-0136', condIssue: 'Good' },
  { id: 'TT-2026-0155', assetId: 'AST-0018', assetName: 'Platform Trolley', type: 'Inter-site', site: 'Riverside Plant', from: 'Riverside Plant › Zone C', to: 'Central Warehouse › Zone A', borrower: 'Kabir Shah', borrowerOrg: 'Central Warehouse Operations', purpose: 'Peak season inbound volume (own forklift in PM)', requestedBy: 'Kabir Shah', requested: '2026-11-12', start: '2026-11-15', issued: '2026-11-15', expected: '2026-12-15', status: 'Extended', gp: 'GP-2026-0086', mr: 'MR-2026-0127', condIssue: 'Good', extensions: 1 },
  { id: 'TT-2026-0156', assetId: 'AST-0018', assetName: 'Platform Trolley', type: 'Inter-department', site: 'Tech Park Office', from: 'Tech Park Office › Store', to: 'Tech Park Office › Floor 2', borrower: 'Meera Iyer', borrowerOrg: 'Administration', purpose: 'New-joiner induction week', requestedBy: 'Meera Iyer', requested: '2026-12-09', start: '2026-12-11', issued: '', expected: '2026-12-13', status: 'Requested', gp: '', mr: 'MR-2026-0138', condIssue: '' },
  { id: 'TT-2026-0157', assetId: 'AST-0027', assetName: 'Fire Alarm Panel', type: 'External', site: 'Central Warehouse', from: 'Tech Park Office › Floor 2', to: 'Emerson Process Mgmt. (Vendor)', borrower: 'Vikram S.', borrowerOrg: 'Summit Service Partners', purpose: 'Vendor calibration & firmware upgrade', requestedBy: 'Meera Iyer', requested: '2026-12-06', start: '2026-12-11', issued: '', expected: '2026-12-24', status: 'Approved', gp: 'GP-2026-0095', mr: 'MR-2026-0137', condIssue: '' },
  { id: 'TT-2026-0158', assetId: 'AST-0025', assetName: 'Fire Pump', type: 'Inter-department', site: 'Tech Park Office', from: 'Tech Park Office › Store', to: 'Tech Park Office › Floor 2', borrower: 'Ananya Rao', borrowerOrg: 'Maintenance', purpose: 'Additional pumps during bed-capacity surge', requestedBy: 'Ananya Rao', requested: '2026-11-27', start: '2026-11-28', issued: '2026-11-28', expected: '2026-12-10', status: 'Return Initiated', gp: '', mr: 'MR-2026-0132', condIssue: 'Good' },
  { id: 'TT-2026-0159', assetId: 'AST-0039', assetName: 'Cage Trolley', type: 'Inter-site', site: 'Central Warehouse', from: 'Central Warehouse › Zone D', to: 'Central Warehouse › Cargo Terminal', borrower: 'Rohan D.', borrowerOrg: 'Logistics', purpose: 'Cover for tug under engine overhaul', requestedBy: 'Rohan D.', requested: '2026-10-29', start: '2026-11-01', issued: '2026-11-01', expected: '2026-11-30', returned: '2026-12-02', status: 'Returned', gp: '', mr: 'MR-2026-0119', condIssue: 'Good', condReturn: 'Fair', returnNotes: 'Minor scuffs on rear bumper; tyre wear noted.' },
  { id: 'TT-2026-0160', assetId: 'AST-0046', assetName: 'Fire Pump', type: 'Project', site: 'Central Warehouse', from: 'Central Warehouse › Loading Bay', to: 'Project Orion – Expansion Site', borrower: 'Kiran J.', borrowerOrg: 'Production', purpose: 'Facade cladding installation', requestedBy: 'Kiran J.', requested: '2026-10-15', start: '2026-10-20', issued: '2026-10-20', expected: '2026-11-25', returned: '2026-11-24', status: 'Returned', gp: 'GP-2026-0079', mr: 'MR-2026-0112', condIssue: 'Good', condReturn: 'Good', returnNotes: 'All 42 components counted and returned.' },
  { id: 'TT-2026-0161', assetId: 'AST-0053', assetName: 'UPS 60 kVA', type: 'Inter-site', site: 'Tech Park Office', from: 'Tech Park Office › Spares Cage', to: 'Tech Park Office › Floor 1 Comms Room', borrower: 'Arjun P.', borrowerOrg: 'IT Infrastructure', purpose: 'Temporary uplink during floor refurbishment', requestedBy: 'Arjun P.', requested: '2026-12-05', start: '2026-12-08', issued: '', expected: '2026-12-22', status: 'Rejected', gp: '', mr: 'MR-2026-0135', condIssue: '', rejectReason: 'Spare is reserved for DC core redundancy; use Tech Park Office spare stock instead.' },
  { id: 'TT-2026-0162', assetId: 'AST-0001', assetName: 'Diesel Generator 250 kVA', type: 'External', site: 'Riverside Plant', from: 'Riverside Plant › Store', to: 'Orion Steel Fabrication (Contractor)', borrower: 'Joseph D.', borrowerOrg: 'Orion Electricals', purpose: 'Structural repairs on conveyor gantry', requestedBy: 'Aarav Mehta', requested: '2026-11-18', start: '2026-11-20', issued: '2026-11-20', expected: '2026-12-03', status: 'On Loan', gp: 'GP-2026-0090', mr: 'MR-2026-0129', condIssue: 'Fair', reminders: 2 },
  { id: 'TT-2026-0163', assetId: 'AST-0007', assetName: 'Air Handling Unit', type: 'Inter-site', site: 'Tech Park Office', from: 'Tech Park Office › Floor 2', to: 'Central Warehouse › Zone A', borrower: 'Rohan Desai', borrowerOrg: 'Operations', purpose: 'Mobile screening campaign', requestedBy: 'Rohan Desai', requested: '2026-12-01', start: '2026-12-03', issued: '2026-12-03', expected: '2026-12-17', status: 'On Loan', gp: 'GP-2026-0092', mr: 'MR-2026-0134', condIssue: 'Good', extReq: { date: '2026-12-24', reason: 'Campaign extended by one week at Ministry request.', by: 'Rohan Desai' } },
  { id: 'TT-2026-0164', assetId: 'AST-0029', assetName: 'CCTV Camera - Dome', type: 'Project', site: 'Riverside Plant', from: 'Riverside Plant › Store', to: 'Project Falcon – Tech Park Office', borrower: 'Neha Kulkarni', borrowerOrg: 'Production', purpose: 'Topographic survey of laydown area', requestedBy: 'Neha Kulkarni', requested: '2026-12-10', start: '2026-12-12', issued: '', expected: '2026-12-19', status: 'Requested', gp: 'GP-2026-0096 (draft)', mr: 'MR-2026-0139', condIssue: '' },
  { id: 'TT-2026-0165', assetId: 'AST-0014', assetName: 'Electric Forklift 2 Ton', type: 'Inter-department', site: 'Central Warehouse', from: 'Tech Park Office › Floor 2', to: 'Central Warehouse › Store Dept.', borrower: 'Meera Iyer', borrowerOrg: 'Maintenance', purpose: 'Drive fault diagnosis – Line 3', requestedBy: 'Meera Iyer', requested: '2026-11-29', start: '2026-12-01', issued: '2026-12-01', expected: '2026-12-08', returned: '2026-12-08', status: 'Returned', gp: '', mr: 'MR-2026-0130', condIssue: 'Good', condReturn: 'Good', returnNotes: 'Probes and case complete.' },
  { id: 'TT-2026-0166', assetId: 'AST-0021', assetName: 'Cage Trolley', type: 'External', site: 'Central Warehouse', from: 'Central Warehouse › Zone B', to: 'Events LLC (Vendor)', borrower: 'Priya L.', borrowerOrg: 'Facilities', purpose: 'Night works lighting for apron resurfacing', requestedBy: 'Rohan D.', requested: '2026-11-20', start: '2026-11-22', issued: '2026-11-22', expected: '2026-12-04', returned: '2026-12-05', status: 'Returned', gp: 'GP-2026-0089', mr: 'MR-2026-0128', condIssue: 'Good', condReturn: 'Damaged', returnNotes: 'Mast hinge bent; damage report DR-2026-0041 raised, cost recovery from vendor.' }
], '2026-12-10'), []);

const pad = (n: number): string => String(n).padStart(2, '0');
/** 'YYYY-MM-DD' → '10 Dec 2026'. */
const fmtD = (s: string): string => { if (!s) return '—'; const [y, m, d] = s.split('-'); return `${d} ${MON[+m - 1]} ${y}`; };
const addD = (s: string, n: number): string => new Date(Date.parse(s) + n * DAY).toISOString().slice(0, 10);
const diffD = (a: string, b: string): number => Math.round((Date.parse(a) - Date.parse(b)) / DAY);
const stamp = (): string => { const n = new Date(); return `${fmtD(TODAY)}, ${pad(n.getHours())}:${pad(n.getMinutes())}`; };

/** Builds the initial history (newest first) from the lifecycle the transfer has already passed. */
function seedHistory(s: Seed): Hist[] {
  const out: Hist[] = [{ at: `${fmtD(s.requested)}, 09:15`, by: s.requestedBy, text: `Request raised – ${s.type} transfer to ${s.to}`, src: 'FE' }];
  out.push({ at: `${fmtD(s.requested)}, 09:15`, by: 'Movement Request service', text: `Linked movement request ${s.mr} created`, src: 'LM' });
  if (s.status === 'Rejected') {
    out.push({ at: `${fmtD(addD(s.requested, 1))}, 11:40`, by: 'Site Asset Manager', text: `Rejected – ${s.rejectReason ?? ''}`, src: 'FE' });
    return out.reverse();
  }
  if (s.status === 'Requested') return out.reverse();
  out.push({ at: `${fmtD(addD(s.requested, 1))}, 10:05`, by: 'Site Asset Manager', text: 'Approved', src: 'FE' });
  if (s.gp) out.push({ at: `${fmtD(addD(s.requested, 1))}, 10:06`, by: 'Gate Pass module', text: `Returnable gate pass ${s.gp} generated`, src: 'LM' });
  if (!s.issued) return out.reverse();
  out.push({ at: `${fmtD(s.issued)}, 08:30`, by: 'Store Keeper', text: `Issued – condition at issue: ${s.condIssue || '—'}`, src: 'FE' });
  if (s.gp) out.push({ at: `${fmtD(s.issued)}, 09:02`, by: 'RFID gate portal', text: `Exit scanned against ${s.gp}`, src: 'FD' });
  if (s.status === 'In Transit') return out.reverse();
  out.push({ at: `${fmtD(s.issued)}, 14:20`, by: s.borrower, text: 'Receipt confirmed – asset on loan', src: 'FE' });
  for (let i = 0; i < (s.reminders ?? 0); i++) out.push({ at: `${fmtD(addD(s.expected, i * 3 - 1))}, 08:00`, by: 'Alerts & Notifications engine', text: `Return reminder ${i + 1} sent to ${s.borrower}`, src: 'BE' });
  if (s.extensions) out.push({ at: `${fmtD(addD(s.expected, -12))}, 16:10`, by: 'Site Asset Manager', text: `Extension approved – new return date ${fmtD(s.expected)}`, src: 'FE' });
  if (s.extReq) out.push({ at: `${fmtD(TODAY)}, 08:45`, by: s.extReq.by, text: `Extension requested to ${fmtD(s.extReq.date)} – ${s.extReq.reason}`, src: 'FE' });
  if (s.status === 'Return Initiated' || s.status === 'Returned') out.push({ at: `${fmtD(s.returned || s.expected)}, 09:30`, by: s.borrower, text: 'Return initiated', src: 'FE' });
  if (s.status === 'Returned') out.push({ at: `${fmtD(s.returned ?? s.expected)}, 15:45`, by: 'Store Keeper', text: `Returned – condition: ${s.condReturn ?? '—'}`, src: 'FE' });
  return out.reverse();
}

const emptyForm = (): NewForm => ({ assetId: '', type: 'Inter-site', from: '', to: '', borrower: '', purpose: '', start: addD(TODAY, 1), expected: addD(TODAY, 8), gp: true });

@Component({
  selector: 'app-temporary-transfer',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './temporary-transfer.html',
  styleUrls: ['../mc-shared.css', './temporary-transfer.css']
})
export class TemporaryTransfer {
  /** Site chosen in the header; records whose site is not a known scope stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly steps = STEPS;
  readonly statuses = STATUSES;
  readonly types = TYPES;
  readonly conds = CONDS;
  readonly assets = ASSETS;
  readonly todayLabel = fmtD(TODAY);
  readonly fmtD = fmtD;

  readonly rows = signal<Tt[]>(SEED.map((s) => ({
    extReq: null, extensions: 0, reminders: 0, rejectReason: '', returnNotes: '', condReturn: '', returned: '', ...s, history: seedHistory(s)
  })));
  readonly sites = [...new Set(SEED.map((s) => s.site))];

  siteF = signal(''); fromF = signal(''); toF = signal(''); statusF = signal<Status | ''>(''); typeF = signal<TType | ''>(''); q = signal('');
  selectedId = signal(''); toast = signal(''); dialog = signal<Dialog>('');
  rejectNote = signal(''); issueCond = signal<Cond>('Good');
  nf = signal<NewForm>(emptyForm()); nfTried = signal(false);
  extDate = signal(''); extReason = signal('');
  retCond = signal<Cond>('Good'); retNotes = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.site) || this.siteScope.matches(r.site)));
  /** Rows after every filter except status — status strip counts come from here. */
  private readonly base = computed(() => {
    const site = this.siteF(), from = this.fromF(), to = this.toF(), t = this.typeF(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!site || r.site === site) && (!t || r.type === t) && (!from || r.start >= from) && (!to || r.start <= to) &&
      (!q || [r.id, r.assetId, r.assetName, r.from, r.to, r.borrower, r.borrowerOrg, r.gp, r.mr].some((v) => v.toLowerCase().includes(q))));
  });
  readonly strip = computed(() => STATUSES.map((s) => ({ status: s, n: this.base().filter((r) => this.statusOf(r) === s).length })));
  readonly filtered = computed(() => {
    const st = this.statusF();
    const rank = (r: Tt): number => { const s = this.statusOf(r); return s === 'Overdue' ? 0 : s === 'Requested' ? 1 : ACTIVE.includes(s) || s === 'Approved' ? 2 : 3; };
    return this.base().filter((r) => !st || this.statusOf(r) === st)
      .sort((a, b) => rank(a) - rank(b) || a.expected.localeCompare(b.expected));
  });

  readonly kpis = computed(() => {
    const rows = this.siteRows();
    const active = rows.filter((r) => this.isActive(r));
    const overdue = rows.filter((r) => this.statusOf(r) === 'Overdue');
    const week = active.filter((r) => { const d = this.daysLeft(r); return d >= 0 && d <= 7; });
    const done = rows.filter((r) => r.status === 'Returned');
    const avg = done.length ? done.reduce((s, r) => s + diffD(r.returned, r.issued), 0) / done.length : 0;
    return [
      { label: 'Active Loans', value: String(active.length), tone: 'purple' },
      { label: 'Due This Week', value: String(week.length), tone: 'amber' },
      { label: 'Overdue', value: String(overdue.length), tone: 'red' },
      { label: 'Extension Requests', value: String(rows.filter((r) => r.extReq).length), tone: 'blue' },
      { label: 'Returned This Month', value: String(done.filter((r) => r.returned.startsWith(TODAY.slice(0, 7))).length), tone: 'green' },
      { label: 'Avg Loan Duration', value: `${avg.toFixed(1)} d`, tone: 'lilac' }
    ];
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly nfAsset = computed(() => ASSETS.find((a) => a.id === this.nf().assetId) ?? null);
  readonly nfErrors = computed(() => {
    const f = this.nf(), e: string[] = [];
    if (!f.assetId) e.push('asset');
    if (!f.to.trim()) e.push('to');
    if (!f.borrower.trim()) e.push('borrower');
    if (!f.purpose.trim()) e.push('purpose');
    if (!f.start) e.push('start');
    if (!f.expected || (f.start && f.expected <= f.start)) e.push('expected');
    return e;
  });

  // ---- derived per-row values ----
  /** Effective status: active loans past their expected return date show as Overdue. */
  statusOf(r: Tt): Status {
    return (r.status === 'On Loan' || r.status === 'Extended' || r.status === 'In Transit') && diffD(r.expected, TODAY) < 0 ? 'Overdue' : r.status;
  }
  isActive(r: Tt): boolean { return ACTIVE.includes(r.status); }
  daysLeft(r: Tt): number { return diffD(r.expected, TODAY); }
  /** Badge for the days remaining / overdue column. */
  due(r: Tt): { text: string; cls: string } {
    if (r.status === 'Returned') {
      const late = diffD(r.returned, r.expected);
      return late > 0 ? { text: `Returned ${late}d late`, cls: 'warn' } : { text: 'Returned on time', cls: 'ok' };
    }
    if (r.status === 'Rejected') return { text: '—', cls: 'na' };
    if (!this.isActive(r)) return { text: `${diffD(r.expected, r.start)}d planned`, cls: 'na' };
    const d = this.daysLeft(r);
    if (d < 0) return { text: `${-d}d overdue`, cls: 'bad' };
    if (d === 0) return { text: 'Due today', cls: 'warn' };
    return { text: `${d}d left`, cls: d <= 3 ? 'warn' : 'ok' };
  }
  stCls(s: Status): string { return ['rq', 'ap', 'tr', 'ol', 'ex', 'od', 'ri', 'rt', 'rj'][STATUSES.indexOf(s)]; }
  condCls(c: Cond | ''): string { return c ? c.toLowerCase() : 'none'; }
  private stepIdx(r: Tt): number {
    switch (r.status) {
      case 'Requested': return 0;
      case 'Approved': case 'Rejected': return 1;
      case 'In Transit': return 2;
      case 'On Loan': case 'Extended': return 3;
      case 'Return Initiated': return 4;
      default: return 5;
    }
  }
  stepCls(r: Tt, i: number): string {
    const idx = this.stepIdx(r);
    if (r.status === 'Returned' || i < idx) return 'done';
    if (i === idx) return r.status === 'Rejected' ? 'cur rej' : 'cur';
    return 'todo';
  }
  stepLabel(r: Tt, i: number): string { return i === 1 && r.status === 'Rejected' ? 'Rejected' : STEPS[i]; }
  /** Which actions apply to a transfer in its current state. */
  can(r: Tt, a: 'approve' | 'issue' | 'receive' | 'extend' | 'return' | 'confirm' | 'remind' | 'decideExt'): boolean {
    switch (a) {
      case 'approve': return r.status === 'Requested';
      case 'issue': return r.status === 'Approved';
      case 'receive': return r.status === 'In Transit';
      case 'extend': return (r.status === 'On Loan' || r.status === 'Extended') && !r.extReq;
      case 'return': return r.status === 'On Loan' || r.status === 'Extended';
      case 'confirm': return r.status === 'Return Initiated';
      case 'remind': return this.isActive(r);
      case 'decideExt': return !!r.extReq;
    }
  }

  view(id: string): void { this.selectedId.set(id); this.rejectNote.set(''); this.issueCond.set('Good'); }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.siteF.set(''); this.fromF.set(''); this.toF.set(''); this.statusF.set(''); this.typeF.set(''); this.q.set(''); }
  pickStatus(s: Status): void { this.statusF.set(this.statusF() === s ? '' : s); }

  // ---- new transfer dialog ----
  openNew(): void { this.nf.set(emptyForm()); this.nfTried.set(false); this.dialog.set('new'); }
  setNf<K extends keyof NewForm>(k: K, v: NewForm[K]): void {
    this.nf.update((f) => {
      const n: NewForm = { ...f, [k]: v };
      if (k === 'assetId') n.from = ASSETS.find((a) => a.id === v)?.loc ?? '';
      if (k === 'type') n.gp = v !== 'Inter-department';
      return n;
    });
  }
  bad(field: string): boolean { return this.nfTried() && this.nfErrors().includes(field); }
  submitNew(): void {
    this.nfTried.set(true);
    const f = this.nf(), a = this.nfAsset();
    if (this.nfErrors().length || !a) { this.flash('Complete the highlighted fields (return date must be after start).'); return; }
    const rows = this.rows();
    const next = (pre: string, list: string[]): string => `${pre}${String(Math.max(0, ...list.map((x) => +x.slice(8, 12) || 0)) + 1).padStart(4, '0')}`;
    const id = next('TT-2026-', rows.map((r) => r.id));
    const mr = next('MR-2026-', rows.map((r) => r.mr));
    const gp = f.gp ? `${next('GP-2026-', rows.filter((r) => r.gp).map((r) => r.gp))} (draft)` : '';
    const seed: Seed = {
      id, assetId: a.id, assetName: a.name, type: f.type, site: a.site, from: f.from || a.loc, to: f.to.trim(),
      borrower: f.borrower.trim(), borrowerOrg: f.type === 'External' ? f.to.trim() : '—', purpose: f.purpose.trim(), requestedBy: ME,
      requested: TODAY, start: f.start, issued: '', expected: f.expected, status: 'Requested', gp, mr, condIssue: ''
    };
    const t: Tt = { extReq: null, extensions: 0, reminders: 0, rejectReason: '', returnNotes: '', condReturn: '', returned: '', ...seed, history: [] };
    t.history = [
      ...(gp ? [{ at: stamp(), by: 'Gate Pass module', text: `Returnable gate pass ${gp} drafted`, src: 'LM' as Src }] : []),
      { at: stamp(), by: 'Movement Request service', text: `Linked movement request ${mr} created`, src: 'LM' },
      { at: stamp(), by: ME, text: `Request raised – ${f.type} transfer to ${t.to}`, src: 'FE' }
    ];
    this.rows.update((l) => [t, ...l]);
    this.dialog.set('');
    this.selectedId.set(id);
    this.flash(`${id} submitted for approval.`);
  }

  // ---- lifecycle actions ----
  approve(): void {
    const s = this.sel();
    if (!s) return;
    const gp = s.gp.replace(' (draft)', '');
    this.patch(s.id, { status: 'Approved', gp }, gp ? `Approved – returnable gate pass ${gp} activated` : 'Approved');
    this.flash(`${s.id} approved.`);
  }
  reject(): void {
    const s = this.sel(), why = this.rejectNote().trim();
    if (!s) return;
    if (!why) { this.flash('Enter a rejection reason.'); return; }
    this.patch(s.id, { status: 'Rejected', rejectReason: why, gp: s.gp ? `${s.gp.replace(' (draft)', '')} (cancelled)` : '' }, `Rejected – ${why}`);
    this.rejectNote.set('');
    this.flash(`${s.id} rejected.`);
  }
  issue(): void {
    const s = this.sel();
    if (!s) return;
    const transit = s.type !== 'Inter-department';
    this.patch(s.id, { status: transit ? 'In Transit' : 'On Loan', issued: TODAY, condIssue: this.issueCond() },
      `Issued – condition at issue: ${this.issueCond()}${transit ? ' · dispatched' : ' · handed over'}`);
    this.flash(`${s.id} issued.`);
  }
  receive(): void {
    const s = this.sel();
    if (!s) return;
    this.patch(s.id, { status: 'On Loan' }, `Receipt confirmed at ${s.to} – asset on loan`);
    this.flash(`${s.id} now on loan.`);
  }
  initiateReturn(): void {
    const s = this.sel();
    if (!s) return;
    this.patch(s.id, { status: 'Return Initiated' }, 'Return initiated');
    this.flash(`${s.id}: return initiated.`);
  }
  sendReminder(): void {
    const s = this.sel();
    if (!s) return;
    this.patch(s.id, { reminders: s.reminders + 1 }, `Return reminder sent to ${s.borrower} (due ${fmtD(s.expected)})`, 'BE');
    this.flash(`Reminder sent to ${s.borrower}.`);
  }

  openExt(): void { const s = this.sel(); if (!s) return; this.extDate.set(addD(s.expected, 7)); this.extReason.set(''); this.dialog.set('ext'); }
  submitExt(): void {
    const s = this.sel(), d = this.extDate(), why = this.extReason().trim();
    if (!s) return;
    if (!d || d <= s.expected) { this.flash('New return date must be after the current expected return.'); return; }
    if (!why) { this.flash('Enter a reason for the extension.'); return; }
    this.patch(s.id, { extReq: { date: d, reason: why, by: ME } }, `Extension requested to ${fmtD(d)} – ${why}`);
    this.dialog.set('');
    this.flash(`Extension request for ${s.id} submitted.`);
  }
  decideExt(ok: boolean): void {
    const s = this.sel();
    if (!s || !s.extReq) return;
    const d = s.extReq.date;
    if (ok) {
      this.patch(s.id, { extReq: null, expected: d, extensions: s.extensions + 1, status: s.status === 'On Loan' ? 'Extended' : s.status }, `Extension approved – new return date ${fmtD(d)}`);
    } else {
      this.patch(s.id, { extReq: null }, `Extension to ${fmtD(d)} rejected`);
    }
    this.flash(`${s.id}: extension ${ok ? 'approved' : 'rejected'}.`);
  }

  openRet(): void { const s = this.sel(); this.retCond.set(s && s.condIssue ? s.condIssue : 'Good'); this.retNotes.set(''); this.dialog.set('ret'); }
  submitRet(): void {
    const s = this.sel(), notes = this.retNotes().trim(), c = this.retCond();
    if (!s) return;
    if ((c === 'Poor' || c === 'Damaged') && !notes) { this.flash('Describe the damage / condition issue.'); return; }
    this.patch(s.id, { status: 'Returned', returned: TODAY, condReturn: c, returnNotes: notes || '—', extReq: null },
      `Returned – condition: ${c}${notes ? ` · ${notes}` : ''}${s.gp ? ` · ${s.gp} closed` : ''}`);
    this.dialog.set('');
    this.flash(`${s.id} returned${c === 'Damaged' ? ' – damage report raised' : ''}.`);
  }

  private patch(id: string, p: Partial<Tt>, text: string, src: Src = 'FE'): void {
    const h: Hist = { at: stamp(), by: src === 'BE' ? 'Alerts & Notifications engine' : ME, text, src };
    this.rows.update((l) => l.map((r) => (r.id === id ? { ...r, ...p, history: [h, ...r.history] } : r)));
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
