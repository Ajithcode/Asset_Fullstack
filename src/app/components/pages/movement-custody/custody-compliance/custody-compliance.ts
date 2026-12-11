import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FE user entered, BE backend generated, FD field device, LM linked module. */
type Src = 'FD' | 'BE' | 'FE' | 'LM';
type Sev = 'Critical' | 'High' | 'Medium' | 'Low';
type VStatus = 'Open' | 'Acknowledged' | 'Resolved' | 'Waived';
type RuleId = 'CR-01' | 'CR-02' | 'CR-03' | 'CR-04' | 'CR-05' | 'CR-06' | 'CR-07' | 'CR-08';

interface Rule { id: RuleId; icon: string; name: string; desc: string; scope: string; checked: number; sev: Sev; src: Src[]; enabled: boolean; }
interface Ev { label: string; value: string; src: Src; }
interface Hist { at: string; by: string; text: string; }
interface Custodian { dept: string; site: string; active: boolean; assets: number; note: string; }
interface Seed {
  id: string; rule: RuleId; assetId: string; assetName: string; custodian: string; site: string;
  /** Detection time, 'YYYY-MM-DDTHH:mm'. */
  detected: string; sev: Sev; status: VStatus; txn: string; expected: string; observed: string;
  ev: [string, string, Src][];
  /** Hours from detection to resolution / waiver (closed violations only). */
  closedIn?: number; note?: string;
}
interface Viol extends Omit<Seed, 'ev' | 'closedIn' | 'note'> {
  dept: string; evidence: Ev[]; history: Hist[]; reminders: number; closedIn: number; note: string;
}

/** Reporting moment used for ages (sample data "now"). */
const AS_OF = new Date(shellDateText('2026-11-20T17:30', '2026-11-20'));
const HOUR = 3_600_000;
const TARGET = 98;
const ME = 'You (Asset Controller)';
const ACTIVE: VStatus[] = ['Open', 'Acknowledged'];

const RULES: Rule[] = [
  { id: 'CR-01', icon: '🤝', name: 'Handover acknowledged within 24h', desc: 'Receiver has accepted the handover (signature / confirmation captured) within 24 hours of initiation.', scope: 'All custody handovers', checked: 86, sev: 'Medium', src: ['BE'], enabled: true },
  { id: 'CR-02', icon: '👤', name: 'Custodian must be active employee', desc: 'Custodian is active and eligible (employee, team, department or approved vendor) — validated against the People360 HR sync.', scope: 'All active custody records', checked: 412, sev: 'High', src: ['BE', 'LM'], enabled: true },
  { id: 'CR-03', icon: '↩', name: 'Returnable assets returned by due date', desc: 'Temporary / external custody returned by the expected return date.', scope: 'Temporary & external custody', checked: 74, sev: 'Medium', src: ['BE', 'LM'], enabled: true },
  { id: 'CR-04', icon: '✍', name: 'Signature / photo captured at handover', desc: 'Sender and receiver signatures plus at least one condition photo captured at handover.', scope: 'All custody handovers', checked: 86, sev: 'Medium', src: ['FE'], enabled: true },
  { id: 'CR-05', icon: '🔐', name: 'High-value assets require dual custody', desc: 'Assets valued at INR 50,000 or more must have an active primary and secondary custodian.', scope: 'Assets ≥ INR 50,000', checked: 22, sev: 'High', src: ['BE', 'LM'], enabled: true },
  { id: 'CR-06', icon: '🔁', name: 'Periodic custody re-confirmation every 90 days', desc: 'Custodian re-confirms possession and condition of each asset at least every 90 days.', scope: 'Permanent custody', checked: 268, sev: 'Low', src: ['FE', 'BE'], enabled: true },
  { id: 'CR-07', icon: '📍', name: 'Custodian location matches asset location', desc: "Asset's last known location (RFID / BLE / GPS) is within the custodian's assigned site / zone.", scope: 'Tracked assets', checked: 190, sev: 'High', src: ['FD', 'LM'], enabled: true },
  { id: 'CR-08', icon: '⚖', name: 'No unresolved handover discrepancy', desc: 'No open condition, quantity or location discrepancy from a handover.', scope: 'All custody handovers', checked: 86, sev: 'High', src: ['FE', 'BE'], enabled: true }
];

const CUSTODIANS: Record<string, Custodian> = {
  'Rohan Desai': { dept: 'IT Department', site: 'Tech Park Office', active: true, assets: 14, note: 'Active · EMP-01456' },
  'Ananya R.': { dept: 'IT Department', site: 'Tech Park Office', active: false, assets: 6, note: 'Terminated 31 Oct 2026' },
  'Vikram Joshi': { dept: 'Admin', site: 'Tech Park Office', active: true, assets: 9, note: 'Active · EMP-00877' },
  'Neha Kulkarni': { dept: 'Warehouse', site: 'Riverside Plant', active: true, assets: 12, note: 'Active · EMP-01102' },
  'Sanjay Patil': { dept: 'Maintenance', site: 'Riverside Plant', active: true, assets: 11, note: 'Active · EMP-00321' },
  'Meera Iyer': { dept: 'Maintenance', site: 'Central Warehouse', active: true, assets: 16, note: 'Active · EMP-00555' },
  'Kabir Shah': { dept: 'Utilities', site: 'Central Warehouse', active: true, assets: 10, note: 'Active · EMP-00990' },
  'Ananya Rao': { dept: 'Maintenance', site: 'Tech Park Office', active: true, assets: 13, note: 'Active · EMP-02210' },
  'Isha Verma': { dept: 'Logistics', site: 'Tech Park Office', active: true, assets: 8, note: 'Active · EMP-01877' },
  'Aarav Mehta': { dept: 'Logistics', site: 'Tech Park Office', active: false, assets: 5, note: 'Resigned – notice ended 11 Nov 2026' }
};

/** Assets in active custody per department (denominator for department compliance). */
const DEPTS: { name: string; assets: number }[] = [
  { name: 'IT Department', assets: 64 }, { name: 'Admin', assets: 22 }, { name: 'Warehouse', assets: 40 }, { name: 'Maintenance', assets: 58 },
  { name: 'Utilities', assets: 18 }, { name: 'Maintenance', assets: 26 }, { name: 'Logistics', assets: 20 }
];

/** Monthly compliance score (rule average); the current month is computed live. */
const TREND: { m: string; v: number }[] = [
  { m: 'Jun', v: 94.2 }, { m: 'Jul', v: 95.0 }, { m: 'Aug', v: 96.1 }, { m: 'Sep', v: 95.6 }, { m: 'Oct', v: 96.8 }
];

const SEED: Seed[] = mockOnly(() => shellDates<Seed[]>([
  { id: 'CC-1058', rule: 'CR-01', assetId: 'AST-0022', assetName: 'Tugger Trolley', custodian: 'Neha Kulkarni', site: 'Riverside Plant', detected: '2026-11-20T15:20', sev: 'Medium', status: 'Open', txn: 'CT-2026-01503',
    expected: 'Receiver acceptance by 20 Nov 2026, 03:20 PM (24 h window)', observed: 'Handover still pending acceptance',
    ev: [['Handover initiated', '19 Nov 2026, 03:20 PM by Sanjay Patil', 'FE'], ['Sender signature', 'Captured', 'FE'], ['Receiver acceptance', 'Not received', 'BE']] },
  { id: 'CC-1057', rule: 'CR-01', assetId: 'AST-0044', assetName: 'CCTV Camera - Bullet', custodian: 'Kabir Shah', site: 'Central Warehouse', detected: '2026-11-20T08:45', sev: 'Medium', status: 'Acknowledged', txn: 'CT-2026-01509',
    expected: 'Receiver acceptance by 20 Nov 2026, 08:45 AM (24 h window)', observed: 'Handover pending – awaiting role-change approval',
    ev: [['Handover initiated', '19 Nov 2026, 08:45 AM by Meera Iyer', 'FE'], ['Approval', 'Pending – Maintenance Manager', 'LM'], ['Receiver acceptance', 'Not received', 'BE']] },
  { id: 'CC-1056', rule: 'CR-02', assetId: 'AST-0049', assetName: 'Business Laptop', custodian: 'Ananya R.', site: 'Tech Park Office', detected: '2026-11-01T02:00', sev: 'High', status: 'Open', txn: 'CT-2026-01122',
    expected: 'Custodian is an active employee', observed: 'Ananya R. – terminated 31 Oct 2026, asset not returned',
    ev: [['HR status (People360)', 'Terminated · 31 Oct 2026', 'LM'], ['Last HR sync', '20 Nov 2026, 02:00 AM', 'BE'], ['Assets still held', '6', 'BE']] },
  { id: 'CC-1055', rule: 'CR-02', assetId: 'AST-0029', assetName: 'CCTV Camera - Dome', custodian: 'Aarav Mehta', site: 'Tech Park Office', detected: '2026-11-12T02:00', sev: 'High', status: 'Acknowledged', txn: 'CT-2026-01290',
    expected: 'Custodian is an active employee', observed: 'Aarav Mehta – resigned, notice ended 11 Nov 2026',
    ev: [['HR status (People360)', 'Resigned · 11 Nov 2026', 'LM'], ['Exit clearance', 'Pending asset return', 'LM'], ['Assets still held', '5', 'BE']] },
  { id: 'CC-1054', rule: 'CR-03', assetId: 'AST-0015', assetName: 'Electric Pallet Jack', custodian: 'Kabir Shah', site: 'Central Warehouse', detected: '2026-11-15T17:00', sev: 'Medium', status: 'Open', txn: 'CT-2026-01340',
    expected: 'Returned to Central Warehouse › Store by 15 Nov 2026, 05:00 PM', observed: 'Not returned – last seen Central Warehouse › Store',
    ev: [['Expected return', '15 Nov 2026, 05:00 PM', 'FE'], ['Last location read', 'Central Warehouse › Store · 20 Nov 09:12 AM', 'FD'], ['Extension request', 'None', 'BE']] },
  { id: 'CC-1053', rule: 'CR-03', assetId: 'AST-0020', assetName: 'Cage Trolley', custodian: 'Vikram Joshi', site: 'Tech Park Office', detected: '2026-11-19T18:00', sev: 'Low', status: 'Open', txn: 'CT-2026-01418',
    expected: 'Returned to Tech Park Office › Store by 19 Nov 2026, 06:00 PM', observed: 'Not returned – still at Tech Park Office › Floor 1',
    ev: [['Expected return', '19 Nov 2026, 06:00 PM', 'FE'], ['Linked reservation', 'RV-2026-0146 blocked', 'LM']] },
  { id: 'CC-1052', rule: 'CR-03', assetId: 'AST-0027', assetName: 'Fire Alarm Panel', custodian: 'Meera Iyer', site: 'Central Warehouse', detected: '2026-11-05T17:00', sev: 'Medium', status: 'Resolved', txn: 'CT-2026-01488',
    expected: 'Returned from vendor by 05 Nov 2026, 05:00 PM', observed: 'Returned 06 Nov 2026, 11:00 PM (late)',
    ev: [['Expected return', '05 Nov 2026, 05:00 PM', 'FE'], ['Delivery note', 'DN-PC-2210', 'FE']], closedIn: 30, note: 'Asset returned from Summit Service Partners and checked in.' },
  { id: 'CC-1051', rule: 'CR-04', assetId: 'AST-0001', assetName: 'Diesel Generator 250 kVA', custodian: 'Sanjay Patil', site: 'Riverside Plant', detected: '2026-11-18T11:10', sev: 'Medium', status: 'Open', txn: 'CT-2026-01495',
    expected: 'Sender + receiver signatures and ≥ 1 condition photo', observed: 'Receiver signature missing · 0 photos',
    ev: [['Sender signature', 'Captured (Store Keeper)', 'FE'], ['Receiver signature', 'Missing', 'FE'], ['Condition photos', '0 of 1 required', 'FE'], ['Device', 'Handheld HH-PA-04 (offline sync)', 'FD']] },
  { id: 'CC-1050', rule: 'CR-04', assetId: 'AST-0004', assetName: 'HVAC Chiller 120 TR', custodian: 'Isha Verma', site: 'Tech Park Office', detected: '2026-11-17T09:40', sev: 'Low', status: 'Acknowledged', txn: 'CT-2026-01471',
    expected: 'Sender + receiver signatures and ≥ 1 condition photo', observed: 'Signatures captured · condition photo missing',
    ev: [['Signatures', 'Both captured', 'FE'], ['Condition photos', '0 of 1 required', 'FE']] },
  { id: 'CC-1049', rule: 'CR-05', assetId: 'AST-0011', assetName: 'UPS 100 kVA', custodian: 'Neha Kulkarni', site: 'Riverside Plant', detected: '2026-11-10T09:00', sev: 'High', status: 'Open', txn: 'CT-2026-00431',
    expected: 'Primary + secondary custodian (book value INR 185,000)', observed: 'Only primary custodian assigned',
    ev: [['Book value', 'INR 185,000', 'LM'], ['Primary custodian', 'Neha Kulkarni', 'BE'], ['Secondary custodian', 'None', 'BE']] },
  { id: 'CC-1048', rule: 'CR-05', assetId: 'AST-0016', assetName: 'Electric Pallet Jack', custodian: 'Sanjay Patil', site: 'Riverside Plant', detected: '2026-11-14T09:00', sev: 'Critical', status: 'Open', txn: 'CT-2026-00140',
    expected: 'Primary + secondary custodian (book value INR 420,000)', observed: 'Secondary custodian Kabir Shah moved to Central Warehouse on 13 Nov',
    ev: [['Book value', 'INR 420,000', 'LM'], ['Primary custodian', 'Sanjay Patil', 'BE'], ['Secondary custodian', 'Kabir Shah – transferred to Utilities, Central Warehouse', 'LM']] },
  { id: 'CC-1047', rule: 'CR-06', assetId: 'AST-0017', assetName: 'Platform Trolley', custodian: 'Rohan Desai', site: 'Tech Park Office', detected: '2026-11-08T00:00', sev: 'Low', status: 'Open', txn: 'CT-2026-00988',
    expected: 'Re-confirmed by 08 Nov 2026 (90 days)', observed: 'Last confirmed 10 Aug 2026 – 102 days ago',
    ev: [['Last re-confirmation', '10 Aug 2026 (mobile app)', 'FE'], ['Reminders sent', '2 (auto)', 'BE']] },
  { id: 'CC-1046', rule: 'CR-06', assetId: 'AST-0018', assetName: 'Platform Trolley', custodian: 'Ananya Rao', site: 'Tech Park Office', detected: '2026-11-02T00:00', sev: 'Low', status: 'Waived', txn: 'CT-2026-00702',
    expected: 'Re-confirmed by 02 Nov 2026 (90 days)', observed: 'Custodian on approved leave 25 Oct – 20 Nov',
    ev: [['Last re-confirmation', '04 Aug 2026', 'FE'], ['Leave record', 'Approved · 25 Oct – 20 Nov 2026', 'LM']], closedIn: 26, note: 'Custodian on approved leave – re-confirmation due on return (valid until 30 Nov 2026).' },
  { id: 'CC-1045', rule: 'CR-06', assetId: 'AST-0025', assetName: 'Fire Pump', custodian: 'Meera Iyer', site: 'Central Warehouse', detected: '2026-11-16T00:00', sev: 'Low', status: 'Open', txn: 'CT-2026-01377',
    expected: 'Re-confirmed by 16 Nov 2026 (90 days)', observed: 'Last confirmed 18 Aug 2026 – 94 days ago',
    ev: [['Last re-confirmation', '18 Aug 2026', 'FE'], ['Reminders sent', '1 (auto)', 'BE']] },
  { id: 'CC-1044', rule: 'CR-07', assetId: 'AST-0012', assetName: 'Electric Forklift 2 Ton', custodian: 'Neha Kulkarni', site: 'Riverside Plant', detected: '2026-11-20T15:42', sev: 'High', status: 'Open', txn: 'CT-2026-01431',
    expected: 'Riverside Plant › Zone C (custodian zone)', observed: 'Riverside Plant › Zone C – Zone B',
    ev: [['Location source', 'GPS tracker GPS-1A22B0', 'FD'], ['Last fix', '20 Nov 2026, 03:42 PM', 'FD'], ['Movement request', 'None', 'LM']] },
  { id: 'CC-1043', rule: 'CR-07', assetId: 'AST-0025', assetName: 'Fire Pump', custodian: 'Ananya Rao', site: 'Tech Park Office', detected: '2026-11-19T13:20', sev: 'High', status: 'Acknowledged', txn: 'CT-2026-01366',
    expected: 'Tech Park Office › Floor 2', observed: 'Tech Park Office › Floor 2',
    ev: [['Location source', 'BLE gateway GW-HS-03', 'FD'], ['Movement request', 'MR-2026-0117 (pending approval)', 'LM']] },
  { id: 'CC-1042', rule: 'CR-08', assetId: 'AST-0046', assetName: 'Fire Pump', custodian: 'Vikram Joshi', site: 'Tech Park Office', detected: '2026-11-20T11:25', sev: 'High', status: 'Open', txn: 'CT-2026-01510',
    expected: 'Condition: Good (as handed over)', observed: 'Condition: Fair – speaker crackle reported by receiver',
    ev: [['Sender condition', 'Good', 'FE'], ['Receiver condition', 'Fair – speaker crackle', 'FE'], ['Photos', '2 attached', 'FE']] },
  { id: 'CC-1041', rule: 'CR-08', assetId: 'AST-0018', assetName: 'Platform Trolley', custodian: 'Isha Verma', site: 'Tech Park Office', detected: '2026-11-18T10:40', sev: 'Medium', status: 'Resolved', txn: 'CT-2026-01480',
    expected: '12 items handed over', observed: '11 items received – torque wrench missing',
    ev: [['Item count (sender)', '12', 'FE'], ['Item count (receiver)', '11', 'FE']], closedIn: 20, note: 'Torque wrench located at origin store and returned to kit.' },
  { id: 'CC-1040', rule: 'CR-02', assetId: 'AST-0060', assetName: 'Fire Alarm Panel', custodian: 'Ananya R.', site: 'Tech Park Office', detected: '2026-11-01T02:00', sev: 'High', status: 'Resolved', txn: 'CT-2026-01120',
    expected: 'Custodian is an active employee', observed: 'Ananya R. – terminated 31 Oct 2026',
    ev: [['HR status (People360)', 'Terminated · 31 Oct 2026', 'LM'], ['Returned to', 'Store', 'FE']], closedIn: 72, note: 'Phone returned to Store; custody closed under CT-2026-01299.' }
], '2026-11-20'), []);

const pad = (n: number): string => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const fmt = (d: Date): string => {
  const h = d.getHours() % 12 || 12;
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}, ${pad(h)}:${pad(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
};
const addH = (iso: string, h: number): string => fmt(new Date(new Date(iso).getTime() + h * HOUR));
const pctOf = (total: number, bad: number): number => (total ? Math.round(((total - bad) / total) * 1000) / 10 : 100);
const ruleName = (id: RuleId): string => RULES.find((r) => r.id === id)?.name ?? id;

/** Builds the initial history (newest first) from the violation's status. */
function seedHistory(s: Seed): Hist[] {
  const out: Hist[] = [{ at: fmt(new Date(s.detected)), by: 'Custody compliance engine', text: `Violation detected: ${ruleName(s.rule)}` }];
  if (s.status !== 'Open') out.push({ at: addH(s.detected, 2), by: s.custodian, text: 'Acknowledged by custodian' });
  if (s.status === 'Resolved') out.push({ at: addH(s.detected, s.closedIn ?? 4), by: 'Asset Controller', text: `Resolved – ${s.note ?? ''}` });
  if (s.status === 'Waived') out.push({ at: addH(s.detected, s.closedIn ?? 4), by: 'Asset Controller', text: `Waived – ${s.note ?? ''}` });
  return out.reverse();
}

/** Point on the gauge semicircle (centre 100,100) for a 0–1 fraction at radius r. */
const arcPt = (f: number, r: number): { x: number; y: number } => {
  const a = Math.PI * (1 - f);
  return { x: Math.round((100 + r * Math.cos(a)) * 10) / 10, y: Math.round((100 - r * Math.sin(a)) * 10) / 10 };
};

@Component({
  selector: 'app-custody-compliance',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './custody-compliance.html',
  styleUrls: ['../mc-shared.css', './custody-compliance.css']
})
export class CustodyCompliance {
  /** Site chosen in the header; records whose site is not a known scope stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly target = TARGET;
  readonly severities: Sev[] = ['Critical', 'High', 'Medium', 'Low'];
  readonly statuses: VStatus[] = ['Open', 'Acknowledged', 'Resolved', 'Waived'];
  readonly depts = DEPTS.map((d) => d.name);
  readonly sites = [...new Set(SEED.map((s) => s.site))];
  readonly asOfLabel = fmt(AS_OF);
  readonly waiveReasons = ['Approved business exception', 'Custodian on approved leave', 'Asset in transit / at vendor', 'Rule not applicable to asset', 'Duplicate of another violation'];
  readonly tgtTick = { a: arcPt(TARGET / 100, 66), b: arcPt(TARGET / 100, 94) };

  readonly rules = signal<Rule[]>(RULES.map((r) => ({ ...r })));
  readonly rows = signal<Viol[]>(SEED.map((s): Viol => ({
    id: s.id, rule: s.rule, assetId: s.assetId, assetName: s.assetName, custodian: s.custodian, site: s.site, detected: s.detected,
    sev: s.sev, status: s.status, txn: s.txn, expected: s.expected, observed: s.observed,
    dept: CUSTODIANS[s.custodian]?.dept ?? '—',
    evidence: s.ev.map(([label, value, src]) => ({ label, value, src })),
    history: seedHistory(s), reminders: 0, closedIn: s.closedIn ?? 0, note: s.note ?? ''
  })));

  siteF = signal(''); deptF = signal(''); ruleF = signal(''); sevF = signal(''); statusF = signal('active'); q = signal('');
  selectedId = signal(''); toast = signal('');
  lastChecked = signal(fmt(new Date(shellDateText('2026-11-20T17:00', '2026-11-20')))); running = signal(false);
  resolveNote = signal('');
  waiveOpen = signal(false); waiveReason = signal(''); waiveText = signal(''); waiveUntil = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.site) || this.siteScope.matches(r.site)));
  /** Open + Acknowledged violations in scope (all rules). */
  private readonly active = computed(() => this.siteRows().filter((r) => ACTIVE.includes(r.status)));
  private readonly enabledIds = computed(() => new Set(this.rules().filter((r) => r.enabled).map((r) => r.id)));
  /** Active violations of enabled rules — the basis of every score. */
  private readonly counted = computed(() => { const on = this.enabledIds(); return this.active().filter((r) => on.has(r.rule)); });

  readonly ruleRows = computed(() => this.rules().map((r) => {
    const v = this.active().filter((x) => x.rule === r.id).length;
    return { ...r, v, pct: pctOf(r.checked, v) };
  }));
  /** Overall score = average compliance % of the enabled rules. */
  readonly score = computed(() => {
    const on = this.ruleRows().filter((r) => r.enabled);
    return on.length ? Math.round((on.reduce((s, r) => s + r.pct, 0) / on.length) * 10) / 10 : 100;
  });
  readonly scoreTone = computed(() => (this.score() >= TARGET ? 'good' : this.score() >= 95 ? 'warn' : 'bad'));
  readonly enabledCount = computed(() => this.enabledIds().size);
  readonly rulesMeeting = computed(() => this.ruleRows().filter((r) => r.enabled && r.pct >= TARGET).length);

  readonly kpis = computed(() => {
    const c = this.counted();
    const n = (...ids: RuleId[]): string => String(c.filter((r) => ids.includes(r.rule)).length);
    return [
      { label: 'Custody Compliance', value: `${this.score()}%`, tone: this.score() >= TARGET ? 'green' : 'amber', src: 'BE' },
      { label: 'Unacknowledged Handovers', value: n('CR-01'), tone: 'purple', src: 'BE' },
      { label: 'Invalid / Inactive Custodians', value: n('CR-02'), tone: 'red', src: 'LM' },
      { label: 'Overdue Returns', value: n('CR-03'), tone: 'amber', src: 'BE' },
      { label: 'Open Custody Discrepancies', value: n('CR-07', 'CR-08'), tone: 'blue', src: 'FD' },
      { label: 'Missing Signatures / Photos', value: n('CR-04'), tone: 'lilac', src: 'FE' }
    ];
  });

  readonly byDept = computed(() => DEPTS.map((d) => {
    const v = this.counted().filter((r) => r.dept === d.name).length;
    return { name: d.name, assets: d.assets, v, pct: pctOf(d.assets, v) };
  }).sort((a, b) => a.pct - b.pct));

  readonly byCustodian = computed(() => Object.entries(CUSTODIANS).map(([name, c]) => {
    const v = this.counted().filter((r) => r.custodian === name).length;
    return { name, ...c, v, pct: pctOf(c.assets, v) };
  }).sort((a, b) => a.pct - b.pct || b.v - a.v));

  readonly trend = computed(() => {
    const pts = [...TREND, { m: 'Nov', v: this.score() }].map((p, i) => ({ ...p, x: 50 + i * 100, y: this.trendY(p.v) }));
    const line = pts.map((p) => `${p.x},${p.y}`).join(' ');
    return { pts, line, area: `M50,170 L${line.replace(/ /g, ' L')} L550,170 Z`, tY: this.trendY(TARGET) };
  });
  readonly trendTicks = [90, 92, 94, 96, 98, 100].map((v) => ({ v, y: this.trendY(v) }));

  /** Rows after every filter. */
  readonly filtered = computed(() => {
    const site = this.siteF(), dept = this.deptF(), rule = this.ruleF(), sev = this.sevF(), st = this.statusF(), q = this.q().trim().toLowerCase();
    const sevRank = (s: Sev): number => this.severities.indexOf(s);
    const isActive = (r: Viol): number => (ACTIVE.includes(r.status) ? 0 : 1);
    return this.siteRows().filter((r) =>
      (!site || r.site === site) && (!dept || r.dept === dept) && (!rule || r.rule === rule) && (!sev || r.sev === sev) &&
      (!st || (st === 'active' ? ACTIVE.includes(r.status) : r.status === st)) &&
      (!q || [r.id, r.assetId, r.assetName, r.custodian, r.txn, ruleName(r.rule)].some((v) => v.toLowerCase().includes(q))))
      .sort((a, b) => isActive(a) - isActive(b) || sevRank(a.sev) - sevRank(b.sev) || b.detected.localeCompare(a.detected));
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly selRule = computed(() => { const s = this.sel(); return this.rules().find((r) => r.id === (s ? s.rule : '')) ?? this.rules()[0]; });

  // ---- helpers ----
  private trendY(v: number): number { return Math.round((170 - ((Math.max(90, v) - 90) / 10) * 150) * 10) / 10; }
  ruleLabel(id: RuleId): string { return ruleName(id); }
  isOn(id: RuleId): boolean { return this.enabledIds().has(id); }
  isActive(r: Viol): boolean { return ACTIVE.includes(r.status); }
  ageH(r: Viol): number { return this.isActive(r) ? Math.max(0, (AS_OF.getTime() - new Date(r.detected).getTime()) / HOUR) : r.closedIn; }
  fmtAge(h: number): string { const t = Math.round(h); return t < 24 ? `${t}h` : `${Math.floor(t / 24)}d ${t % 24}h`; }
  when(r: Viol): string { return fmt(new Date(r.detected)); }
  sevClass(s: Sev): string { return s.toLowerCase(); }
  stClass(s: VStatus): string { return s === 'Open' ? 'op' : s === 'Acknowledged' ? 'ak' : s === 'Resolved' ? 'rs' : 'wv'; }
  pctClass(p: number): string { return p >= TARGET ? 'good' : p >= 95 ? 'warn' : 'bad'; }
  /** Bar width on an 80–100 % axis so small differences stay visible. */
  barW(p: number): number { return Math.max(2, Math.min(100, ((p - 80) / 20) * 100)); }
  initials(n: string): string { return n.replace(/^Dr\.\s*/, '').split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase(); }

  // ---- actions ----
  toggleRule(id: RuleId): void {
    this.rules.update((l) => l.map((r) => (r.id === id ? { ...r, enabled: !r.enabled } : r)));
    this.flash(`${id} ${this.isOn(id) ? 'enabled' : 'disabled'} – score recalculated.`);
  }
  filterRule(id: RuleId): void { this.ruleF.set(id); this.statusF.set('active'); this.flash(`Showing open violations of ${id}.`); }
  runCheck(): void {
    if (this.running()) return;
    this.running.set(true);
    setTimeout(() => {
      this.lastChecked.set(fmt(new Date()));
      this.running.set(false);
      this.flash(`Compliance check complete: ${this.enabledCount()} rules evaluated, ${this.counted().length} open violations.`);
    }, 1200);
  }
  resetFilters(): void { this.siteF.set(''); this.deptF.set(''); this.ruleF.set(''); this.sevF.set(''); this.statusF.set('active'); this.q.set(''); }

  view(id: string): void { this.selectedId.set(id); this.resolveNote.set(''); this.waiveOpen.set(false); }
  close(): void { this.selectedId.set(''); this.waiveOpen.set(false); }

  remind(): void {
    const s = this.sel();
    if (!s) return;
    this.patch(s.id, { reminders: s.reminders + 1 }, `Reminder sent to ${s.custodian} (email + in-app)`);
    this.flash(`Reminder sent to ${s.custodian}.`);
  }
  acknowledge(): void {
    const s = this.sel();
    if (!s || s.status !== 'Open') return;
    this.patch(s.id, { status: 'Acknowledged' }, 'Acknowledged');
    this.flash(`${s.id} acknowledged.`);
  }
  resolve(): void {
    const s = this.sel(), note = this.resolveNote().trim() || 'Rule condition satisfied on re-check.';
    if (!s) return;
    this.patch(s.id, { status: 'Resolved', closedIn: this.ageH(s), note }, `Resolved – ${note}`);
    this.resolveNote.set('');
    this.flash(`${s.id} marked resolved.`);
  }
  openWaive(): void { this.waiveReason.set(''); this.waiveText.set(''); this.waiveUntil.set(''); this.waiveOpen.set(true); }
  confirmWaive(): void {
    const s = this.sel(), reason = this.waiveReason(), txt = this.waiveText().trim(), until = this.waiveUntil();
    if (!s) return;
    if (!reason || !txt) { this.flash('Choose a reason and enter a justification.'); return; }
    const note = `${reason}: ${txt}${until ? ` (valid until ${until})` : ''}`;
    this.patch(s.id, { status: 'Waived', closedIn: this.ageH(s), note }, `Waived – ${note}`);
    this.waiveOpen.set(false);
    this.flash(`${s.id} waived.`);
  }

  private patch(id: string, p: Partial<Viol>, text: string): void {
    const h: Hist = { at: fmt(new Date()), by: ME, text };
    this.rows.update((l) => l.map((r) => (r.id === id ? { ...r, ...p, history: [h, ...r.history] } : r)));
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
