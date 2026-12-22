import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellAssetFacts, shellMovableTags } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';

type GpType = 'Returnable' | 'Non-returnable';
type GpStatus = 'Draft' | 'Pending Approval' | 'Approved' | 'Exited' | 'Returned' | 'Closed' | 'Overdue' | 'Rejected';
type Tab = 'all' | GpStatus;
type StepState = 'done' | 'pending' | 'waiting' | 'rejected';
interface GpAsset { id: string; name: string; cat: string; }
interface Step { role: string; who: string; at: string; state: StepState; }
interface Ev { t: string; n: string; at: string; }
interface Guard { ok: boolean; reason: string; at: string; dir: 'Exit' | 'Entry'; }
/** Tags read by the gate RFID portal for this pass. */
interface Rfid { at: string; portal: string; tags: string[]; }
interface Gp {
  no: string; type: GpType; req: string; dis: string; purpose: string; from: string; to: string; gate: string;
  assets: GpAsset[]; by: string; vehicle: string; validFrom: string; validTo: string; returnBy: string; approver: string;
  status: GpStatus; exitAt: string; entryAt: string; reason: string; chain: Step[]; history: Ev[]; rfid: Rfid | null; guard: Guard | null;
}
interface MrRef { req: string; dis: string; purpose: string; from: string; to: string; gate: string; vehicle: string; assets: GpAsset[]; }

/** Demo gate clock: sample data is dated around this moment. */
const GATE_NOW = new Date(2026, 10, 18, 12, 0).getTime();
const TODAY = shellDateText('18 Nov 2026', '2026-11-18');
const MON = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];
/** "18 Nov 2026, 10:45 AM" or "18 Nov 2026, 22:45" → epoch ms. */
function t(s: string): number {
  const m = /^(\d{1,2}) ([A-Za-z]{3}) (\d{4})(?:,? (\d{1,2}):(\d{2})\s*(AM|PM)?)?/.exec(s.trim());
  if (!m) return NaN;
  let h = +(m[4] ?? 0);
  if (m[6] === 'PM' && h < 12) h += 12;
  if (m[6] === 'AM' && h === 12) h = 0;
  return new Date(+m[3], MON.indexOf(m[2].toLowerCase()), +m[1], h, +(m[5] ?? 0)).getTime();
}
/** Same sample asset IDs the Dispatch / Transit tab shows for the request. */
const cnc = (n: number): GpAsset[] => { const pool = shellMovableTags(); return Array.from({ length: n }, (_, i) => { const f = shellAssetFacts(pool[i % pool.length]); return { id: f.tag, name: f.name, cat: f.category }; }); };
const chain = (by: string, at: string, sup: StepState, sec: StepState, supAt = '', secAt = ''): Step[] => [
  { role: 'Requested', who: by, at, state: 'done' },
  { role: 'Supervisor Approval', who: 'Demo Admin', at: supAt, state: sup },
  { role: 'Security Approval', who: 'Aarav Mehta (Security)', at: secAt, state: sec }
];

/** Movement requests / dispatches a gate pass can be linked to (IDs as in Dispatch / Transit). */
const MRS: MrRef[] = [
  { req: 'MR-2026-0118', dis: 'DIS-000456', purpose: 'Transfer', from: 'Riverside Plant › Store', to: 'Riverside Plant › Zone B', gate: 'Riverside Plant › Zone D', vehicle: 'Fleet Van 01', assets: cnc(5) },
  { req: 'MR-2026-0116', dis: 'DIS-000454', purpose: 'Deployment', from: 'Central Warehouse › Store', to: 'Central Warehouse › Store', gate: 'Central Warehouse › Store › Exit Gate', vehicle: 'Fleet Van 02', assets: cnc(3) },
  { req: 'MR-2026-0115', dis: 'DIS-000453', purpose: 'Transfer', from: 'Central Warehouse › Zone A', to: 'Central Warehouse › Zone C', gate: 'Central Warehouse › Store', vehicle: 'Fleet Van 03', assets: cnc(8) },
  { req: 'MR-2026-0114', dis: 'DIS-000452', purpose: 'Return', from: 'Central Warehouse › Zone D', to: 'Riverside Plant › Store', gate: 'Central Warehouse › Zone D › Main Gate', vehicle: 'Northwind Equipment Co.', assets: cnc(1) },
  { req: 'MR-2026-0111', dis: 'DIS-000457', purpose: 'Relocation', from: 'Tech Park Office › Floor 2', to: 'Tech Park Office › Floor 1', gate: 'Tech Park Office › Loading Bay', vehicle: 'Fleet Van 04', assets: cnc(4) },
  { req: 'MR-2026-0113', dis: 'DIS-000450', purpose: 'Deployment', from: 'Riverside Plant › Store', to: 'Client Site – Tech Park Office', gate: 'Riverside Plant › Zone D', vehicle: 'Fleet Van 01', assets: [{ id: 'AST-0028', name: 'CCTV Camera - Dome', cat: 'Survey Eq.' }, { id: 'AST-0029', name: 'CCTV Camera - Dome', cat: 'Survey Eq.' }] },
  { req: 'MR-2026-0110', dis: 'DIS-000449', purpose: 'Transfer', from: 'Tech Park Office › Floor 1', to: 'Central Warehouse › Office', gate: 'Tech Park Office › Loading Bay', vehicle: 'Fleet Van 04', assets: [{ id: 'AST-0049', name: 'Business Laptop', cat: 'IT Equipment' }, { id: 'AST-0050', name: 'Business Laptop', cat: 'IT Equipment' }, { id: 'AST-0053', name: 'UPS 60 kVA', cat: 'IT Equipment' }] },
  { req: 'MR-2026-0109', dis: 'DIS-000448', purpose: 'Deployment', from: 'Central Warehouse › Store', to: 'Central Warehouse › Zone D', gate: 'Central Warehouse › Store', vehicle: 'Northwind Equipment Co.', assets: [{ id: 'AST-0001', name: 'Diesel Generator 250 kVA', cat: 'Tools' }] },
  { req: 'MR-2026-0105', dis: 'DIS-000444', purpose: 'Deployment', from: 'Central Warehouse › Store', to: 'Central Warehouse › Zone D', gate: 'Central Warehouse › Store › Exit Gate', vehicle: 'Fleet Van 02', assets: [{ id: 'AST-0002', name: 'Diesel Generator 500 kVA', cat: 'Power Eq.' }] },
  { req: 'MR-2026-0108', dis: 'DIS-000447', purpose: 'Disposal', from: 'Riverside Plant › Store', to: 'EnviroServe (e-waste vendor)', gate: 'Riverside Plant › Store › Gate', vehicle: 'Vendor truck DXB-K-55120', assets: [{ id: 'AST-0051', name: 'Business Laptop', cat: 'IT Equipment' }, { id: 'AST-0052', name: 'Business Laptop', cat: 'IT Equipment' }, { id: 'AST-0049', name: 'Business Laptop', cat: 'IT Equipment' }] },
  { req: 'MR-2026-0102', dis: 'DIS-000441', purpose: 'Repair', from: 'Tech Park Office › Floor 1', to: 'Summit Service Partners, Pune', gate: 'Tech Park Office › Loading Bay', vehicle: 'Northwind Equipment Co.', assets: [{ id: 'AST-0050', name: 'Business Laptop', cat: 'IT Equipment' }, { id: 'AST-0051', name: 'Business Laptop', cat: 'IT Equipment' }] },
  { req: 'MR-2026-0099', dis: 'DIS-000438', purpose: 'Calibration', from: 'Central Warehouse › Zone B', to: 'Summit Service Partners, Bhiwandi', gate: 'Central Warehouse › Store', vehicle: 'Fleet Van 03', assets: [{ id: 'AST-0027', name: 'Fire Alarm Panel', cat: 'Test & Measurement' }, { id: 'AST-0047', name: 'Fire Alarm Panel', cat: 'Test & Measurement' }, { id: 'AST-0060', name: 'Fire Alarm Panel', cat: 'Test & Measurement' }] }
];
const mr = (req: string): MrRef => MRS.find((m) => m.req === req) ?? MRS[0];
const base = (req: string) => { const m = mr(req); return { req: m.req, dis: m.dis, purpose: m.purpose, from: m.from, to: m.to, gate: m.gate, vehicle: m.vehicle, assets: m.assets }; };

@Component({
  selector: 'app-gate-pass',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './gate-pass.html',
  styleUrls: ['../mc-shared.css', './gate-pass.css']
})
export class GatePass {
  /** Site chosen in the header; passes whose gate names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: passes whose validity starts in it. */
  private readonly dateScope = inject(DateScopeService);

  readonly mrs = MRS;
  readonly statuses: GpStatus[] = ['Draft', 'Pending Approval', 'Approved', 'Exited', 'Returned', 'Closed', 'Overdue', 'Rejected'];
  readonly approvers = ['Demo Admin (Supervisor)', 'Rohan Desai (Operations Head)', 'Aarav Mehta (Security)'];
  readonly gateNowLabel = shellDateText('18 Nov 2026, 12:00 PM', '2026-11-18');

  readonly rows = signal<Gp[]>(mockOnly(() => shellDates<Gp[]>([
    { ...base('MR-2026-0118'), no: 'GP-2026-0456', type: 'Non-returnable', by: 'Rohan Desai', validFrom: '18 Nov 2026, 08:00 AM', validTo: '18 Nov 2026, 11:59 PM', returnBy: '', approver: 'Demo Admin (Supervisor)', status: 'Exited', exitAt: '18 Nov 2026, 10:45 AM', entryAt: '', reason: 'Zone B capacity expansion – permanent transfer.',
      chain: chain('Rohan Desai', '17 Nov 2026, 03:10 PM', 'done', 'done', '17 Nov 2026, 04:02 PM', '18 Nov 2026, 07:40 AM'), rfid: { at: '18 Nov 2026, 10:44 AM', portal: 'Riverside Plant › Zone D – RFID Portal P1', tags: ['AST-0015', 'AST-0016', 'AST-0012', 'AST-0013', 'AST-0034'] }, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '18 Nov 2026, 10:43 AM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Rohan Desai', at: '17 Nov 2026, 03:10 PM' }, { t: 'Approved by supervisor', n: 'Demo Admin', at: '17 Nov 2026, 04:02 PM' }, { t: 'Approved by security', n: 'Aarav Mehta', at: '18 Nov 2026, 07:40 AM' }, { t: 'Guard scan – valid', n: 'Guard: Sanjay Patil', at: '18 Nov 2026, 10:43 AM' }, { t: 'RFID portal – 5/5 matched', n: 'Gate 1 – Portal P1', at: '18 Nov 2026, 10:44 AM' }, { t: 'Exit confirmed', n: 'Guard: Sanjay Patil', at: '18 Nov 2026, 10:45 AM' }] },
    { ...base('MR-2026-0116'), no: 'GP-2026-0454', type: 'Returnable', by: 'Operations Head', validFrom: '17 Nov 2026, 02:00 PM', validTo: '17 Nov 2026, 11:59 PM', returnBy: '28 Feb 2027, 05:00 PM', approver: 'Rohan Desai (Operations Head)', status: 'Exited', exitAt: '17 Nov 2026, 04:31 PM', entryAt: '', reason: 'Deployment to Central Warehouse workshop for Q1 project; to be returned on completion.',
      chain: chain('Operations Head', '17 Nov 2026, 11:20 AM', 'done', 'done', '17 Nov 2026, 12:05 PM', '17 Nov 2026, 01:30 PM'), rfid: { at: '17 Nov 2026, 04:30 PM', portal: 'Central Warehouse › Store › Exit Gate – RFID Portal', tags: ['AST-0015', 'AST-0016', 'AST-0012'] }, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '17 Nov 2026, 04:29 PM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Operations Head', at: '17 Nov 2026, 11:20 AM' }, { t: 'Approved (supervisor + security)', n: 'Demo Admin / Aarav Mehta', at: '17 Nov 2026, 01:30 PM' }, { t: 'RFID portal – 3/3 matched', n: 'Exit Gate portal', at: '17 Nov 2026, 04:30 PM' }, { t: 'Exit confirmed', n: 'Guard: Salim A.', at: '17 Nov 2026, 04:31 PM' }] },
    { ...base('MR-2026-0115'), no: 'GP-2026-0453', type: 'Non-returnable', by: 'Aarav Mehta', validFrom: '17 Nov 2026, 01:00 PM', validTo: '18 Nov 2026, 06:00 PM', returnBy: '', approver: 'Demo Admin (Supervisor)', status: 'Approved', exitAt: '', entryAt: '', reason: 'Line rebalancing – Zone A to Zone C via external yard road.',
      chain: chain('Aarav Mehta', '17 Nov 2026, 10:15 AM', 'done', 'done', '17 Nov 2026, 11:00 AM', '17 Nov 2026, 12:20 PM'), guard: null,
      rfid: { at: '18 Nov 2026, 09:58 AM', portal: 'Central Warehouse › Store – RFID Portal P2', tags: ['AST-0015', 'AST-0016', 'AST-0013', 'AST-0014', 'AST-0034', 'AST-0035', 'AST-0036', 'AST-0012'] },
      history: [{ t: 'Gate pass requested', n: 'Aarav Mehta', at: '17 Nov 2026, 10:15 AM' }, { t: 'Approved (supervisor + security)', n: 'Demo Admin / Aarav Mehta', at: '17 Nov 2026, 12:20 PM' }, { t: 'RFID portal – mismatch (1 missing, 1 extra)', n: 'Gate 2 – Portal P2', at: '18 Nov 2026, 09:58 AM' }, { t: 'Vehicle held at gate queue', n: 'Security', at: '18 Nov 2026, 10:05 AM' }] },
    { ...base('MR-2026-0114'), no: 'GP-2026-0452', type: 'Non-returnable', by: 'Sanjay Patil', validFrom: '16 Nov 2026, 09:00 AM', validTo: '16 Nov 2026, 06:00 PM', returnBy: '', approver: 'Demo Admin (Supervisor)', status: 'Closed', exitAt: '16 Nov 2026, 11:15 AM', entryAt: '', reason: 'Return of surplus asset from project site to main store.',
      chain: chain('Sanjay Patil', '15 Nov 2026, 04:00 PM', 'done', 'done', '15 Nov 2026, 05:10 PM', '16 Nov 2026, 08:30 AM'), rfid: null, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '16 Nov 2026, 11:12 AM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Sanjay Patil', at: '15 Nov 2026, 04:00 PM' }, { t: 'Approved', n: 'Demo Admin / Aarav Mehta', at: '16 Nov 2026, 08:30 AM' }, { t: 'Exit confirmed (manual – no RFID portal at site)', n: 'Guard: Joseph M.', at: '16 Nov 2026, 11:15 AM' }, { t: 'Closed – received at Riverside Plant › Store (RC-2026-0094)', n: 'System', at: '16 Nov 2026, 03:30 PM' }] },
    { ...base('MR-2026-0111'), no: 'GP-2026-0457', type: 'Non-returnable', by: 'Rohan Desai', validFrom: '18 Nov 2026, 01:00 PM', validTo: '18 Nov 2026, 08:00 PM', returnBy: '', approver: 'Aarav Mehta (Security)', status: 'Pending Approval', exitAt: '', entryAt: '', reason: 'Floor 2 → Floor 1 relocation; route via loading bay and external ramp.',
      chain: chain('Rohan Desai', '18 Nov 2026, 08:40 AM', 'done', 'pending', '18 Nov 2026, 09:15 AM'), rfid: null, guard: null,
      history: [{ t: 'Gate pass requested', n: 'Rohan Desai', at: '18 Nov 2026, 08:40 AM' }, { t: 'Approved by supervisor', n: 'Demo Admin', at: '18 Nov 2026, 09:15 AM' }] },
    { ...base('MR-2026-0113'), no: 'GP-2026-0451', type: 'Returnable', by: 'Kabir Shah', validFrom: '18 Nov 2026, 07:00 AM', validTo: '18 Nov 2026, 05:00 PM', returnBy: '21 Nov 2026, 05:00 PM', approver: 'Demo Admin (Supervisor)', status: 'Approved', exitAt: '', entryAt: '', reason: 'Survey equipment for 3-day client site survey.',
      chain: chain('Kabir Shah', '17 Nov 2026, 02:00 PM', 'done', 'done', '17 Nov 2026, 02:45 PM', '17 Nov 2026, 05:00 PM'), rfid: null, guard: null,
      history: [{ t: 'Gate pass requested', n: 'Kabir Shah', at: '17 Nov 2026, 02:00 PM' }, { t: 'Approved (supervisor + security)', n: 'Demo Admin / Aarav Mehta', at: '17 Nov 2026, 05:00 PM' }] },
    { ...base('MR-2026-0110'), no: 'GP-2026-0450', type: 'Non-returnable', by: 'Neha Kulkarni', validFrom: '19 Nov 2026, 09:00 AM', validTo: '19 Nov 2026, 05:00 PM', returnBy: '', approver: 'Demo Admin (Supervisor)', status: 'Draft', exitAt: '', entryAt: '', reason: 'IT equipment for new Central Warehouse office staff.',
      chain: chain('Neha Kulkarni', '', 'waiting', 'waiting').map((s, i) => (i === 0 ? { ...s, state: 'pending' as StepState } : s)), rfid: null, guard: null,
      history: [{ t: 'Draft created', n: 'Neha Kulkarni', at: '18 Nov 2026, 11:05 AM' }] },
    { ...base('MR-2026-0109'), no: 'GP-2026-0449', type: 'Returnable', by: 'Meera Iyer', validFrom: '15 Nov 2026, 08:00 AM', validTo: '15 Nov 2026, 06:00 PM', returnBy: '15 Mar 2027, 05:00 PM', approver: 'Aarav Mehta (Security)', status: 'Rejected', exitAt: '', entryAt: '', reason: 'Diesel Generator 250 kVA to Central Warehouse › Zone D.',
      chain: chain('Meera Iyer', '14 Nov 2026, 01:00 PM', 'done', 'rejected', '14 Nov 2026, 03:00 PM', '15 Nov 2026, 07:50 AM'), rfid: null, guard: null,
      history: [{ t: 'Gate pass requested', n: 'Meera Iyer', at: '14 Nov 2026, 01:00 PM' }, { t: 'Approved by supervisor', n: 'Demo Admin', at: '14 Nov 2026, 03:00 PM' }, { t: 'Rejected by security – return period exceeds 90-day policy', n: 'Aarav Mehta', at: '15 Nov 2026, 07:50 AM' }] },
    { ...base('MR-2026-0108'), no: 'GP-2026-0447', type: 'Non-returnable', by: 'Sanjay Patil', validFrom: '12 Nov 2026, 09:00 AM', validTo: '12 Nov 2026, 04:00 PM', returnBy: '', approver: 'Rohan Desai (Operations Head)', status: 'Closed', exitAt: '12 Nov 2026, 01:20 PM', entryAt: '', reason: 'E-waste disposal – approved write-off batch WO-0016.',
      chain: chain('Sanjay Patil', '10 Nov 2026, 10:00 AM', 'done', 'done', '10 Nov 2026, 02:00 PM', '11 Nov 2026, 09:00 AM'), rfid: { at: '12 Nov 2026, 01:19 PM', portal: 'Riverside Plant › Store › Gate – RFID Portal', tags: ['AST-0050', 'AST-0049', 'AST-0019'] }, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '12 Nov 2026, 01:18 PM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Sanjay Patil', at: '10 Nov 2026, 10:00 AM' }, { t: 'Approved', n: 'Demo Admin / Aarav Mehta', at: '11 Nov 2026, 09:00 AM' }, { t: 'Exit confirmed', n: 'Guard: Salim A.', at: '12 Nov 2026, 01:20 PM' }, { t: 'Closed – disposal certificate received', n: 'Sanjay Patil', at: '14 Nov 2026, 10:00 AM' }] },
    { ...base('MR-2026-0105'), no: 'GP-2026-0444', type: 'Returnable', by: 'Vikram Joshi', validFrom: '05 Nov 2026, 08:00 AM', validTo: '05 Nov 2026, 06:00 PM', returnBy: '16 Nov 2026, 05:00 PM', approver: 'Rohan Desai (Operations Head)', status: 'Returned', exitAt: '05 Nov 2026, 10:10 AM', entryAt: '15 Nov 2026, 03:40 PM', reason: 'Standby generator for Central Warehouse › Zone D.',
      chain: chain('Vikram Joshi', '04 Nov 2026, 09:00 AM', 'done', 'done', '04 Nov 2026, 11:00 AM', '04 Nov 2026, 04:00 PM'), rfid: { at: '15 Nov 2026, 03:39 PM', portal: 'Central Warehouse › Store › Exit Gate – RFID Portal', tags: ['AST-0002'] }, guard: { ok: true, reason: 'Returnable pass – entry within return date.', at: '15 Nov 2026, 03:38 PM', dir: 'Entry' },
      history: [{ t: 'Gate pass requested', n: 'Vikram Joshi', at: '04 Nov 2026, 09:00 AM' }, { t: 'Approved', n: 'Demo Admin / Aarav Mehta', at: '04 Nov 2026, 04:00 PM' }, { t: 'Exit confirmed', n: 'Guard: Salim A.', at: '05 Nov 2026, 10:10 AM' }, { t: 'Entry confirmed – returned', n: 'Guard: Salim A.', at: '15 Nov 2026, 03:40 PM' }] },
    { ...base('MR-2026-0102'), no: 'GP-2026-0441', type: 'Returnable', by: 'Neha Kulkarni', validFrom: '02 Nov 2026, 09:00 AM', validTo: '02 Nov 2026, 05:00 PM', returnBy: '12 Nov 2026, 05:00 PM', approver: 'Demo Admin (Supervisor)', status: 'Exited', exitAt: '02 Nov 2026, 11:30 AM', entryAt: '', reason: 'Warranty repair – keyboard and battery replacement.',
      chain: chain('Neha Kulkarni', '01 Nov 2026, 10:00 AM', 'done', 'done', '01 Nov 2026, 12:00 PM', '01 Nov 2026, 03:00 PM'), rfid: { at: '02 Nov 2026, 11:29 AM', portal: 'Tech Park Office › Loading Bay – RFID Portal', tags: ['AST-0052', 'AST-0049'] }, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '02 Nov 2026, 11:28 AM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Neha Kulkarni', at: '01 Nov 2026, 10:00 AM' }, { t: 'Approved', n: 'Demo Admin / Aarav Mehta', at: '01 Nov 2026, 03:00 PM' }, { t: 'Exit confirmed', n: 'Guard: Sanjay Patil', at: '02 Nov 2026, 11:30 AM' }, { t: 'Return reminder sent', n: 'System', at: '12 Nov 2026, 09:00 AM' }] },
    { ...base('MR-2026-0099'), no: 'GP-2026-0438', type: 'Returnable', by: 'Meera Iyer', validFrom: '30 Oct 2026, 08:00 AM', validTo: '30 Oct 2026, 06:00 PM', returnBy: '14 Nov 2026, 05:00 PM', approver: 'Demo Admin (Supervisor)', status: 'Exited', exitAt: '30 Oct 2026, 09:45 AM', entryAt: '', reason: 'Annual calibration of QC instruments (ISO 17025 lab).',
      chain: chain('Meera Iyer', '29 Oct 2026, 09:00 AM', 'done', 'done', '29 Oct 2026, 10:30 AM', '29 Oct 2026, 02:00 PM'), rfid: { at: '30 Oct 2026, 09:44 AM', portal: 'Central Warehouse › Store – RFID Portal P1', tags: ['AST-0030', 'AST-0012', 'AST-0013'] }, guard: { ok: true, reason: 'Pass approved and within validity window.', at: '30 Oct 2026, 09:43 AM', dir: 'Exit' },
      history: [{ t: 'Gate pass requested', n: 'Meera Iyer', at: '29 Oct 2026, 09:00 AM' }, { t: 'Approved', n: 'Demo Admin / Aarav Mehta', at: '29 Oct 2026, 02:00 PM' }, { t: 'Exit confirmed', n: 'Guard: Joseph M.', at: '30 Oct 2026, 09:45 AM' }, { t: 'Return reminder sent', n: 'System', at: '14 Nov 2026, 09:00 AM' }] }
  ], '2026-11-18'), []));

  d = signal({ type: '', gate: '', req: '' });
  applied = signal({ type: '', gate: '', req: '' });
  tab = signal<Tab>('all'); search = signal(''); pageSize = signal(10); page = signal(1); toast = signal('');
  openNo = signal<string | null>(null);
  scanCode = signal('');
  newOpen = signal(false);
  nf = signal({ type: 'Returnable' as GpType, req: '', assets: [] as string[], validFrom: '', validTo: '', returnBy: '', reason: '', approver: 'Demo Admin (Supervisor)' });

  readonly siteRows = computed(() => this.rows().filter((r) => this.dateScope.matches(r.validFrom) && (!siteIdOf(r.gate) || this.siteScope.matches(r.gate))));
  readonly gates = computed(() => [...new Set(this.rows().map((r) => r.gate))]);
  readonly reqs = computed(() => [...new Set(this.rows().map((r) => r.req))]);

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  /** Effective status: an exited returnable pass past its return date is Overdue. */
  eff(r: Gp): GpStatus { return r.status === 'Exited' && r.type === 'Returnable' && r.returnBy && t(r.returnBy) < GATE_NOW ? 'Overdue' : r.status; }
  readonly kpis = computed(() => {
    const l = this.siteRows(), s = (r: Gp) => this.eff(r);
    const mism = l.filter((r) => { const x = this.rfidOf(r); return !!x && (x.missing.length > 0 || x.extra.length > 0); }).length;
    return [
      { label: 'Active Passes', value: l.filter((r) => ['Approved', 'Exited', 'Overdue'].includes(s(r))).length, tone: 'purple', src: 'BE' },
      { label: 'Pending Approval', value: l.filter((r) => s(r) === 'Pending Approval').length, tone: 'amber', src: 'BE' },
      { label: 'Exited Today', value: l.filter((r) => this.isToday(r.exitAt)).length, tone: 'blue', src: 'FD' },
      { label: 'Returnable Overdue', value: l.filter((r) => s(r) === 'Overdue').length, tone: 'red', src: 'BE' },
      { label: 'RFID Mismatches', value: mism, tone: 'lilac', src: 'FD' }
    ];
  });
  readonly tabs = computed(() => [{ k: 'all' as Tab, n: this.siteRows().length }, ...this.statuses.map((s) => ({ k: s as Tab, n: this.siteRows().filter((r) => this.eff(r) === s).length }))]);
  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), tb = this.tab();
    return this.siteRows().filter((r) => (tb === 'all' || this.eff(r) === tb) && (!f.type || r.type === f.type) && (!f.gate || r.gate === f.gate) && (!f.req || r.req === f.req) &&
      (!q || [r.no, r.req, r.dis, r.by, ...r.assets.map((a) => a.id)].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });

  readonly sel = computed(() => { const n = this.openNo(); return n ? this.rows().find((r) => r.no === n) ?? null : null; });
  readonly selRfid = computed(() => { const r = this.sel(); return r ? this.rfidOf(r) : null; });
  /** QR placeholder: 25×25 module grid seeded by the pass no., with the three finder squares. */
  readonly qrPath = computed(() => {
    const r = this.sel();
    if (!r) return '';
    const n = 25, fs = [[0, 0], [n - 7, 0], [0, n - 7]];
    let h = 7, p = '';
    for (const ch of r.no) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
      const f = fs.find(([fx, fy]) => x >= fx && x < fx + 7 && y >= fy && y < fy + 7);
      let on: boolean;
      if (f) { const dx = x - f[0], dy = y - f[1]; on = dx === 0 || dx === 6 || dy === 0 || dy === 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4); }
      else { h = (h * 1103515245 + 12345) >>> 0; on = ((h >>> 16) & 1) === 1; }
      if (on) p += `M${x} ${y}h1v1h-1z`;
    }
    return p;
  });
  /** What the next gate action for the selected pass is. */
  readonly dir = computed<'Exit' | 'Entry' | null>(() => {
    const r = this.sel();
    if (!r) return null;
    const s = this.eff(r);
    return s === 'Approved' ? 'Exit' : (s === 'Exited' || s === 'Overdue') && r.type === 'Returnable' ? 'Entry' : null;
  });
  readonly nfMr = computed(() => MRS.find((m) => m.req === this.nf().req) ?? null);

  rfidOf(r: Gp): { matched: string[]; missing: string[]; extra: string[]; at: string; portal: string } | null {
    if (!r.rfid) return null;
    const ids = r.assets.map((a) => a.id), tags = r.rfid.tags;
    return { matched: ids.filter((i) => tags.includes(i)), missing: ids.filter((i) => !tags.includes(i)), extra: tags.filter((x) => !ids.includes(x)), at: r.rfid.at, portal: r.rfid.portal };
  }
  isToday(s: string): boolean { return !!s && (s.startsWith(TODAY) || s.startsWith(this.now().split(',')[0])); }
  statusClass(s: GpStatus): string { return { Draft: 'un', 'Pending Approval': 'pa', Approved: 'ap', Exited: 'ip', Returned: 'cp', Closed: 'cl', Overdue: 'od', Rejected: 'rj' }[s]; }
  initials(n: string): string { return n.split(/\s+/).filter((w) => /^[A-Za-z]/.test(w)).slice(0, 2).map((w) => w[0]).join('').toUpperCase(); }
  pad(n: number): string { return String(n).padStart(2, '0'); }
  approverName(a: string): string { return a.replace(/\s*\(.*\)$/, ''); }

  upd(k: 'type' | 'gate' | 'req', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { type: '', gate: '', req: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.tab.set('all'); this.page.set(1); }
  setTab(k: Tab): void { this.tab.set(k); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  open(no: string): void { this.openNo.set(no); this.scanCode.set(''); }
  close(): void { this.openNo.set(null); }
  flashPrint(no: string): void { this.flash(`Sending ${no} to printer…`); }

  /** Supervisor → security approval chain. */
  approve(): void {
    const r = this.sel();
    if (!r || r.status !== 'Pending Approval') return;
    const i = r.chain.findIndex((s) => s.state === 'pending'), now = this.now();
    if (i < 0) return;
    const ch = r.chain.map((s, k) => (k === i ? { ...s, state: 'done' as StepState, at: now } : k === i + 1 ? { ...s, state: 'pending' as StepState } : s));
    const done = ch.every((s) => s.state === 'done');
    this.patch(r.no, { chain: ch, status: done ? 'Approved' : 'Pending Approval' }, `${r.chain[i].role} – approved`, r.chain[i].who);
    this.flash(done ? `${r.no} approved – QR pass is now valid at the gate.` : `${r.chain[i].role} recorded for ${r.no}.`);
  }
  reject(): void {
    const r = this.sel();
    if (!r || r.status !== 'Pending Approval') return;
    const i = r.chain.findIndex((s) => s.state === 'pending');
    this.patch(r.no, { chain: r.chain.map((s, k) => (k === i ? { ...s, state: 'rejected' as StepState, at: this.now() } : s)), status: 'Rejected' }, `${r.chain[i]?.role ?? 'Approval'} – rejected`, r.chain[i]?.who ?? '');
    this.flash(`${r.no} rejected.`);
  }
  submit(): void {
    const r = this.sel();
    if (!r || r.status !== 'Draft') return;
    const now = this.now();
    this.patch(r.no, { status: 'Pending Approval', chain: r.chain.map((s, k) => (k === 0 ? { ...s, state: 'done' as StepState, at: now } : k === 1 ? { ...s, state: 'pending' as StepState } : s)) }, 'Submitted for approval', r.by);
    this.flash(`${r.no} submitted for approval.`);
  }

  /** Guard scans the QR at the gate; the pass is validated against status, direction and validity window. */
  verify(): void {
    const r = this.sel();
    if (!r) return;
    const code = this.scanCode().trim().toUpperCase(), s = this.eff(r), dir = this.dir() ?? 'Exit';
    let ok = false, reason: string;
    if (!code) { this.flash('Scan or enter the QR / pass number first.'); return; }
    if (code !== r.no) reason = `QR code "${code}" does not match this gate pass.`;
    else if (s === 'Draft' || s === 'Pending Approval') reason = `Pass not approved – status is ${s}.`;
    else if (s === 'Rejected') reason = 'Pass was rejected – movement not authorised.';
    else if (s === 'Closed' || s === 'Returned') reason = 'Pass already used and closed.';
    else if (s === 'Exited' && r.type === 'Non-returnable') reason = 'Non-returnable pass has already exited – re-use not permitted.';
    else if (s === 'Approved' && GATE_NOW < t(r.validFrom)) reason = `Not yet valid – exit window starts ${r.validFrom}.`;
    else if (s === 'Approved' && GATE_NOW > t(r.validTo)) reason = `Expired – exit window ended ${r.validTo}.`;
    else { ok = true; reason = s === 'Overdue' ? `Valid for entry – return overdue (due ${r.returnBy}).` : dir === 'Entry' ? 'Returnable pass – entry within return date.' : 'Pass approved and within validity window.'; }
    this.patch(r.no, { guard: { ok, reason, at: this.now(), dir } }, `Guard scan – ${ok ? 'valid' : 'invalid'}`, 'Guard: Sanjay Patil');
  }
  simulateScan(): void { const r = this.sel(); if (r) this.scanCode.set(r.no); }

  /** Simulated (re-)read at the gate RFID portal once the vehicle is at the gate (FD – RFID portal). */
  readPortal(): void {
    const r = this.sel();
    if (!r) return;
    const tags = r.assets.map((a) => a.id);
    const res = { at: this.now(), portal: r.gate + ' – RFID Portal', tags };
    const x = this.rfidOf({ ...r, rfid: res });
    this.patch(r.no, { rfid: res }, `RFID portal – ${x?.matched.length}/${r.assets.length} matched`, r.gate);
    this.flash('RFID portal read complete.');
  }

  confirmExit(): void {
    const r = this.sel();
    if (!r || this.dir() !== 'Exit') return;
    if (!r.guard?.ok || r.guard.dir !== 'Exit') { this.flash('Guard verification (valid) is required before exit.'); return; }
    const x = this.selRfid(), mism = !!x && (x.missing.length > 0 || x.extra.length > 0);
    this.patch(r.no, { status: 'Exited', exitAt: this.now() }, mism ? 'Exit confirmed – RFID mismatch overridden by guard' : 'Exit confirmed', 'Guard: Sanjay Patil');
    this.flash(`${r.no}: exit recorded.`);
  }
  confirmEntry(): void {
    const r = this.sel();
    if (!r || this.dir() !== 'Entry') return;
    if (!r.guard?.ok || r.guard.dir !== 'Entry') { this.flash('Guard verification (valid) is required before entry.'); return; }
    this.patch(r.no, { status: 'Returned', entryAt: this.now() }, 'Entry confirmed – returned', 'Guard: Sanjay Patil');
    this.flash(`${r.no}: return recorded.`);
  }
  closePass(): void {
    const r = this.sel();
    if (!r) return;
    this.patch(r.no, { status: 'Closed' }, 'Gate pass closed', 'Operations Head');
    this.flash(`${r.no} closed.`);
  }

  /* ---- New Gate Pass dialog ---- */
  openNew(): void {
    this.nf.set({ type: 'Returnable', req: '', assets: [], validFrom: shellDateText('2026-11-18T13:00', '2026-11-18'), validTo: shellDateText('2026-11-18T18:00', '2026-11-18'), returnBy: shellDateText('2026-11-25T17:00', '2026-11-18'), reason: '', approver: 'Demo Admin (Supervisor)' });
    this.newOpen.set(true);
  }
  setNf<K extends 'type' | 'validFrom' | 'validTo' | 'returnBy' | 'reason' | 'approver'>(k: K, v: string): void { this.nf.update((f) => ({ ...f, [k]: v })); }
  setReq(req: string): void { const m = MRS.find((x) => x.req === req); this.nf.update((f) => ({ ...f, req, assets: m ? m.assets.map((a) => a.id) : [] })); }
  toggleAsset(id: string, on: boolean): void { this.nf.update((f) => ({ ...f, assets: on ? [...f.assets, id] : f.assets.filter((x) => x !== id) })); }
  createPass(submit: boolean): void {
    const f = this.nf(), m = this.nfMr();
    if (!m || !f.assets.length || !f.validFrom || !f.validTo || !f.reason.trim()) { this.flash('Linked request, at least one asset, validity and reason are required.'); return; }
    if (f.validTo <= f.validFrom) { this.flash('Validity "to" must be after "from".'); return; }
    if (f.type === 'Returnable' && (!f.returnBy || f.returnBy <= f.validFrom)) { this.flash('Returnable pass needs a return date after exit.'); return; }
    const max = Math.max(...this.rows().map((r) => +r.no.slice(-4))), no = 'GP-2026-' + String(max + 1).padStart(4, '0'), now = this.now(), by = 'Rohan Desai';
    const st: Step[] = chain(by, submit ? now : '', submit ? 'pending' : 'waiting', 'waiting').map((s, i) => (i === 0 && !submit ? { ...s, state: 'pending' as StepState } : s));
    const row: Gp = {
      no, type: f.type, req: m.req, dis: m.dis, purpose: m.purpose, from: m.from, to: m.to, gate: m.gate, vehicle: m.vehicle, assets: m.assets.filter((a) => f.assets.includes(a.id)), by,
      validFrom: this.fmt(f.validFrom), validTo: this.fmt(f.validTo), returnBy: f.type === 'Returnable' ? this.fmt(f.returnBy) : '', approver: f.approver,
      status: submit ? 'Pending Approval' : 'Draft', exitAt: '', entryAt: '', reason: f.reason.trim(), chain: st, rfid: null, guard: null,
      history: [{ t: submit ? 'Gate pass requested' : 'Draft created', n: by, at: now }]
    };
    this.rows.update((l) => [row, ...l]);
    this.newOpen.set(false); this.tab.set('all'); this.page.set(1);
    this.flash(`${no} ${submit ? 'submitted for approval' : 'saved as draft'}.`);
  }

  private patch(no: string, p: Partial<Gp>, ev: string, who: string): void {
    const at = this.now();
    this.rows.update((l) => l.map((r) => (r.no === no ? { ...r, ...p, history: [...r.history, { t: ev, n: who, at }] } : r)));
  }
  /** datetime-local value → "18 Nov 2026, 01:00 PM". */
  private fmt(local: string): string { const d = new Date(local); return isNaN(d.getTime()) ? local : this.fmtD(d); }
  private fmtD(d: Date): string { return d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true }).replace(/am|pm/i, (x) => x.toUpperCase()); }
  private now(): string { return this.fmtD(new Date()); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
}
