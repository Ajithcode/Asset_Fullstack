import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FD field device, BE backend generated, FE user entered, LM linked module. */
type PlanType = 'Site Relocation' | 'Project Mobilization' | 'Project Demobilization' | 'Rebalancing' | 'Maintenance Shipment';
type Mode = 'Truck' | 'Van' | 'Courier' | 'Forklift' | 'Hand-carry';
type Status = 'Draft' | 'Planned' | 'Resources Confirmed' | 'Converted to Request' | 'Completed' | 'Cancelled';
type View = 'calendar' | 'list' | 'board';
type CheckKey = 'permits' | 'packing' | 'gatePass' | 'handling';
type ConflictKind = 'Asset under maintenance' | 'Active reservation overlap' | 'Custody not accepted' | 'Vehicle double-booked';

interface Asset {
  id: string; name: string; cat: string; site: string; custodian: string; cond: 'Good' | 'Fair';
  /** Open maintenance work order (Maintenance module). */
  maint?: string;
  /** Active reservation overlapping upcoming windows (Reservation module). */
  resv?: string;
  /** Custody handover not yet accepted (Custody module). */
  custody?: string;
}
interface Plan {
  id: string; title: string; type: PlanType;
  fromSite: string; from: string; toSite: string; to: string;
  /** Planned window, 'YYYY-MM-DD'. */
  start: string; end: string;
  assets: string[]; mode: Mode; vehicle: string; driver: string; crew: string[]; equipment: string[];
  via: string[]; cost: number; status: Status; mr: string; owner: string; notes: string;
  check: Record<CheckKey, boolean>;
}
interface Conflict { key: string; kind: ConflictKind; assetId: string; ref: string; detail: string; }
interface Day { iso: string; day: number; inMonth: boolean; today: boolean; weekend: boolean; plans: Plan[]; }
interface Draft {
  title: string; type: PlanType; fromSite: string; from: string; toSite: string; to: string;
  start: string; end: string; mode: Mode; vehicle: string; driver: string; crew: string; cost: number; notes: string; assets: string[];
}

const AS_OF = shellDateText('2026-12-10', '2026-12-10');
const ME = 'You (Movement Planner)';
const TYPES: PlanType[] = ['Site Relocation', 'Project Mobilization', 'Project Demobilization', 'Rebalancing', 'Maintenance Shipment'];
const MODES: Mode[] = ['Truck', 'Van', 'Courier', 'Forklift', 'Hand-carry'];
const STATUSES: Status[] = ['Draft', 'Planned', 'Resources Confirmed', 'Converted to Request', 'Completed', 'Cancelled'];
const BOARD: Status[] = ['Draft', 'Planned', 'Resources Confirmed', 'Converted to Request', 'Completed'];
const SITES = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office', 'Tech Park Office', 'Tech Park Office', 'Central Warehouse', 'Central Warehouse › Zone D'];
const VEHICLES = ['—', 'Truck 07 (10 t Flatbed)', 'Truck 11 (Flatbed)', 'Truck 14 (Flatbed)', 'Fleet Van 03 (Panel van)', 'Fleet Van 05 (Panel van)', 'Forklift 04 (Electric)', 'Courier – Northwind Equipment Co. Equipment', 'Courier – Northwind Equipment Co. Express'];
const DRIVERS = ['—', 'Aarav Mehta', 'Isha Verma', 'Rohan Desai', 'Kabir Shah', 'Vikram Joshi'];
const CHECKS: { k: CheckKey; label: string }[] = [
  { k: 'permits', label: 'Permits / work permit obtained' },
  { k: 'packing', label: 'Packing, labelling & tagging done' },
  { k: 'gatePass', label: 'Gate pass raised' },
  { k: 'handling', label: 'Handling equipment booked' }
];
const HINT: Record<ConflictKind, string> = {
  'Asset under maintenance': 'Close or defer the work order in Maintenance, or remove the asset from this plan.',
  'Active reservation overlap': 'Shift the plan window, release the reservation, or offer an alternative asset.',
  'Custody not accepted': 'Ask the receiver to accept the pending handover in Custody Management first.',
  'Vehicle double-booked': 'Assign another vehicle or move one of the plans to a non-overlapping window.'
};
const KIND_ICON: Record<ConflictKind, string> = {
  'Asset under maintenance': '🔧', 'Active reservation overlap': '📅', 'Custody not accepted': '🤝', 'Vehicle double-booked': '🚚'
};

const ASSETS: Asset[] = mockOnly(() => [
  { id: 'AST-0001', name: 'Diesel Generator 250 kVA', cat: 'Machinery', site: 'Riverside Plant', custodian: 'Rohan Desai', cond: 'Good' },
  { id: 'AST-0028', name: 'CCTV Camera - Dome', cat: 'Machinery', site: 'Riverside Plant', custodian: 'Rohan Desai', cond: 'Good' },
  { id: 'AST-0012', name: 'Electric Forklift 2 Ton', cat: 'Vehicles', site: 'Riverside Plant', custodian: 'Neha Kulkarni', cond: 'Fair', maint: 'WO-0019' },
  { id: 'AST-0007', name: 'Air Handling Unit', cat: 'Power', site: 'Central Warehouse', custodian: 'Kabir Shah', cond: 'Good', resv: 'RV-2026-0152' },
  { id: 'AST-0001', name: 'Diesel Generator 250 kVA', cat: 'Tools', site: 'Central Warehouse', custodian: 'Kabir Shah', cond: 'Good' },
  { id: 'AST-0020', name: 'Cage Trolley', cat: 'Site Equipment', site: 'Central Warehouse', custodian: 'Kabir Shah', cond: 'Fair' },
  { id: 'AST-0028', name: 'CCTV Camera - Dome', cat: 'Power', site: 'Central Warehouse', custodian: 'Kabir Shah', cond: 'Good' },
  { id: 'AST-0049', name: 'Business Laptop', cat: 'IT', site: 'Tech Park Office', custodian: 'IT Asset Desk', cond: 'Good' },
  { id: 'AST-0050', name: 'Business Laptop', cat: 'IT', site: 'Tech Park Office', custodian: 'IT Asset Desk', cond: 'Good' },
  { id: 'AST-0053', name: 'UPS 60 kVA', cat: 'IT', site: 'Tech Park Office', custodian: 'IT Asset Desk', cond: 'Good' },
  { id: 'AST-0011', name: 'UPS 100 kVA', cat: 'IT', site: 'Tech Park Office', custodian: 'DC Operations', cond: 'Good', custody: 'CT-2026-01522' },
  { id: 'AST-0056', name: 'Split AC 2 Ton', cat: 'IT', site: 'Tech Park Office', custodian: 'DC Operations', cond: 'Good' },
  { id: 'AST-0025', name: 'Fire Pump', cat: 'Equipment', site: 'Tech Park Office', custodian: 'Ananya Rao', cond: 'Good', custody: 'CT-2026-01528' },
  { id: 'AST-0054', name: 'UPS 60 kVA', cat: 'Equipment', site: 'Tech Park Office', custodian: 'Maintenance', cond: 'Fair' },
  { id: 'AST-0022', name: 'Tugger Trolley', cat: 'Vehicles', site: 'Central Warehouse', custodian: 'MHE Control', cond: 'Good' },
  { id: 'AST-0052', name: 'Business Laptop', cat: 'Power', site: 'Central Warehouse', custodian: 'MHE Control', cond: 'Good', resv: 'RV-2026-0158' },
  { id: 'AST-0017', name: 'Platform Trolley', cat: 'Furniture', site: 'Tech Park Office', custodian: 'Facilities', cond: 'Good' },
  { id: 'AST-0021', name: 'Cage Trolley', cat: 'IT', site: 'Tech Park Office', custodian: 'Facilities', cond: 'Good' },
  { id: 'AST-0017', name: 'Platform Trolley', cat: 'AV', site: 'Tech Park Office', custodian: 'Meera Iyer', cond: 'Good', custody: 'CT-2026-01530' },
  { id: 'AST-0015', name: 'Electric Pallet Jack', cat: 'Handling', site: 'Riverside Plant', custodian: 'Store Keeper – Riverside Plant', cond: 'Good' },
  { id: 'AST-0028', name: 'CCTV Camera - Dome', cat: 'Instruments', site: 'Tech Park Office', custodian: 'Store', cond: 'Good', resv: 'RV-2026-0160' },
  { id: 'AST-0038', name: 'Platform Trolley', cat: 'Instruments', site: 'Tech Park Office', custodian: 'Store', cond: 'Good' },
  { id: 'AST-0026', name: 'Fire Pump', cat: 'Pumps', site: 'Central Warehouse', custodian: 'Meera Iyer', cond: 'Fair' },
  { id: 'AST-0023', name: 'Tugger Trolley', cat: 'Tools', site: 'Central Warehouse', custodian: 'Sanjay Patil', cond: 'Good' },
  { id: 'AST-0044', name: 'CCTV Camera - Bullet', cat: 'Instruments', site: 'Central Warehouse', custodian: 'Meera Iyer', cond: 'Good' }
], []);
const ASSET_MAP = new Map(ASSETS.map((a) => [a.id, a]));

const ck = (permits: boolean, packing: boolean, gatePass: boolean, handling: boolean): Record<CheckKey, boolean> => ({ permits, packing, gatePass, handling });

const SEED: Plan[] = mockOnly(() => shellDates<Plan[]>([
  { id: 'MP-2026-031', title: 'Zone B pallet jack relocation to Central Warehouse', type: 'Site Relocation', fromSite: 'Riverside Plant', from: 'Riverside Plant › Zone A', toSite: 'Central Warehouse', to: 'Central Warehouse › Zone B', start: '2026-12-14', end: '2026-12-15', assets: ['AST-0013', 'AST-0012', 'AST-0031'], mode: 'Truck', vehicle: 'Truck 07 (10 t Flatbed)', driver: 'Aarav Mehta', crew: ['Sanjay Patil', 'Neha Kulkarni', 'Riggers ×3'], equipment: ['Electric Forklift 2 Ton', 'Lifting beam', 'Machine skates'], via: ['Riverside Plant › Zone D (exit)', 'Central Warehouse › Store (entry)'], cost: 18500, status: 'Resources Confirmed', mr: '', owner: 'Aarav Mehta', notes: 'Line shutdown approved 14–15 Dec. Re-levelling by OEM on arrival.', check: ck(true, true, false, true) },
  { id: 'MP-2026-032', title: 'Zone D mobilization', type: 'Project Mobilization', fromSite: 'Central Warehouse', from: 'Central Warehouse › Loading Bay', toSite: 'Central Warehouse › Zone D', to: 'Central Warehouse › Zone D– Zone D.', start: '2026-12-16', end: '2026-12-18', assets: ['AST-0032', 'AST-0013', 'AST-0012', 'AST-0031', 'AST-0014'], mode: 'Truck', vehicle: 'Truck 11 (Flatbed)', driver: 'Yousef H.', crew: ['Kabir Shah', 'Site crew ×4'], equipment: ['Mobile crane 25 t', 'Electric Forklift 2 Ton'], via: ['Central Warehouse › Store (exit)', 'RTA checkpoint – Al Khail Rd'], cost: 32400, status: 'Planned', mr: '', owner: 'Kabir Shah', notes: 'Project PRJ-METRO-EXT. Abnormal load permit required for generator.', check: ck(false, true, false, true) },
  { id: 'MP-2026-033', title: 'Tech Park Office Floor 1 → Floor 2 IT refresh move', type: 'Rebalancing', fromSite: 'Tech Park Office', from: 'Tech Park Office › Floor 2', toSite: 'Tech Park Office', to: 'Tech Park Office › Floor 1', start: '2026-12-11', end: '2026-12-11', assets: ['AST-0035', 'AST-0015', 'AST-0012', 'AST-0059'], mode: 'Hand-carry', vehicle: '—', driver: '—', crew: ['IT Asset Desk ×2'], equipment: ['Trolley'], via: ['Tech Park Office › Loading Bay'], cost: 600, status: 'Converted to Request', mr: 'MR-2026-0124', owner: 'IT Asset Desk', notes: 'After-hours move, 6 PM onward.', check: ck(true, true, true, true) },
  { id: 'MP-2026-034', title: 'Fire Pump & UPS calibration shipment', type: 'Maintenance Shipment', fromSite: 'Tech Park Office', from: 'Tech Park Office › Floor 2', toSite: 'Vendor', to: 'Vendor – Summit Service Partners', start: '2026-12-17', end: '2026-12-17', assets: ['AST-0038', 'AST-0003'], mode: 'Courier', vehicle: 'Courier – Northwind Equipment Co. Equipment', driver: '—', crew: ['Maintenance'], equipment: ['Shock-proof crates'], via: [], cost: 1450, status: 'Draft', mr: '', owner: 'Maintenance', notes: 'Annual calibration; loaners to be arranged for Floor 2.', check: ck(false, false, false, false) },
  { id: 'MP-2026-035', title: 'Tech Park Office rack consolidation Floor 1 → Row-D', type: 'Rebalancing', fromSite: 'Tech Park Office', from: 'Tech Park Office › Hall 1 › Floor 1', toSite: 'Tech Park Office', to: 'Tech Park Office › Hall 2 › Row-D Rack-03', start: '2026-12-19', end: '2026-12-20', assets: ['AST-0049', 'AST-0056'], mode: 'Forklift', vehicle: 'Forklift 04 (Electric)', driver: 'Vikram Joshi', crew: ['DC Operations ×3'], equipment: ['Server lift', 'Anti-static wrap'], via: [], cost: 2200, status: 'Planned', mr: '', owner: 'DC Operations', notes: 'Change window CHG-2026-0412, Sat 02:00–06:00.', check: ck(true, false, false, true) },
  { id: 'MP-2026-036', title: 'Central Warehouse MHE rebalancing Zone-A → T3', type: 'Rebalancing', fromSite: 'Central Warehouse', from: 'Central Warehouse › Zone A', toSite: 'Central Warehouse', to: 'Central Warehouse › Zone D', start: '2026-12-22', end: '2026-12-22', assets: ['AST-0010', 'AST-0052'], mode: 'Truck', vehicle: 'Truck 14 (Flatbed)', driver: 'Kabir Shah', crew: ['MHE crew ×2'], equipment: ['Tow bar'], via: ['Airside checkpoint AC-2'], cost: 3100, status: 'Draft', mr: '', owner: 'MHE Control', notes: 'Peak season demand at T3.', check: ck(false, false, false, false) },
  { id: 'MP-2026-037', title: 'Fire Pump & thermal camera to Riverside Plant workshop', type: 'Maintenance Shipment', fromSite: 'Central Warehouse', from: 'Central Warehouse › Loading Bay', toSite: 'Riverside Plant', to: 'Riverside Plant › Store', start: '2026-12-15', end: '2026-12-16', assets: ['AST-0045', 'AST-0052'], mode: 'Truck', vehicle: 'Truck 07 (10 t Flatbed)', driver: 'Aarav Mehta', crew: ['Meera Iyer'], equipment: ['Pallet jack'], via: ['Central Warehouse › Store (exit)', 'Riverside Plant › Zone D (entry)'], cost: 2650, status: 'Planned', mr: '', owner: 'Maintenance Planner', notes: 'Linked to WO-0022 (pump overhaul).', check: ck(true, true, false, false) },
  { id: 'MP-2026-038', title: 'Survey kit to Expo City project', type: 'Project Mobilization', fromSite: 'Tech Park Office', from: 'Tech Park Office › Store', toSite: 'Central Warehouse › Zone D', to: 'Central Warehouse › Zone D– Expo City (Plot 7)', start: '2026-12-23', end: '2026-12-23', assets: ['AST-0020', 'AST-0038'], mode: 'Van', vehicle: 'Fleet Van 03 (Panel van)', driver: 'Ali R.', crew: ['Survey team'], equipment: [], via: [], cost: 900, status: 'Draft', mr: '', owner: 'Store', notes: 'Kick-off survey 24 Dec.', check: ck(false, false, false, true) },
  { id: 'MP-2026-039', title: 'Zone D phase-1 demobilization', type: 'Project Demobilization', fromSite: 'Central Warehouse › Zone D', from: 'Central Warehouse › Zone D– Zone D Ph-1', toSite: 'Central Warehouse', to: 'Central Warehouse › Loading Bay', start: '2026-12-02', end: '2026-12-04', assets: ['AST-0031', 'AST-0012', 'AST-0033'], mode: 'Truck', vehicle: 'Truck 11 (Flatbed)', driver: 'Yousef H.', crew: ['Kabir Shah', 'Site crew ×3'], equipment: ['Electric Forklift 2 Ton'], via: ['RTA checkpoint – Al Khail Rd', 'Central Warehouse › Store (entry)'], cost: 21800, status: 'Completed', mr: 'MR-2026-0119', owner: 'Kabir Shah', notes: 'All assets received and inspected.', check: ck(true, true, true, true) },
  { id: 'MP-2026-040', title: 'Tech Park Office Admin relocation to Floor 1', type: 'Site Relocation', fromSite: 'Tech Park Office', from: 'Tech Park Office › Floor 9 › Admin', toSite: 'Tech Park Office', to: 'Tech Park Office › Floor 1 › Admin Wing', start: '2027-01-05', end: '2027-01-07', assets: ['AST-0017', 'AST-0018', 'AST-0012'], mode: 'Van', vehicle: 'Fleet Van 05 (Panel van)', driver: 'Ali R.', crew: ['Facilities ×4'], equipment: ['Dollies', 'Crates'], via: ['Tech Park Office › Loading bay', 'Tech Park Office › Loading Bay'], cost: 4800, status: 'Draft', mr: '', owner: 'Facilities', notes: 'Phased over 3 days, one zone per day.', check: ck(false, false, false, false) },
  { id: 'MP-2026-041', title: 'Electric Forklift 2 Ton rebalancing Riverside Plant → Central Warehouse', type: 'Rebalancing', fromSite: 'Riverside Plant', from: 'Riverside Plant › Zone C', toSite: 'Central Warehouse', to: 'Central Warehouse › Zone A', start: '2026-12-28', end: '2026-12-28', assets: ['AST-0035', 'AST-0031'], mode: 'Truck', vehicle: 'Truck 11 (Flatbed)', driver: 'Yousef H.', crew: ['Neha Kulkarni'], equipment: ['Loading ramp'], via: ['Riverside Plant › Zone D (exit)'], cost: 1900, status: 'Planned', mr: '', owner: 'Aarav Mehta', notes: 'Central Warehouse year-end stock count support.', check: ck(true, false, false, true) },
  { id: 'MP-2026-042', title: 'Tech Park Office OT equipment swap', type: 'Rebalancing', fromSite: 'Tech Park Office', from: 'Tech Park Office › Floor 2', toSite: 'Tech Park Office', to: 'Tech Park Office › Floor 2 OT-05', start: '2026-11-30', end: '2026-11-30', assets: ['AST-0003'], mode: 'Hand-carry', vehicle: '—', driver: '—', crew: ['Maintenance'], equipment: [], via: [], cost: 0, status: 'Completed', mr: 'MR-2026-0116', owner: 'Maintenance', notes: '', check: ck(true, true, true, true) }
], '2026-12-10'), []);

const pad = (n: number): string => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const MONTH = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const toIso = (d: Date): string => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const parse = (iso: string): Date => new Date(`${iso}T00:00`);
const addDays = (iso: string, n: number): string => { const d = parse(iso); d.setDate(d.getDate() + n); return toIso(d); };
const short = (iso: string): string => { const d = parse(iso); return `${pad(d.getDate())} ${MON[d.getMonth()]}`; };
const mondayOf = (iso: string): string => { const d = parse(iso); return addDays(iso, -((d.getDay() + 6) % 7)); };
const ACTIVE = (s: Status): boolean => s !== 'Completed' && s !== 'Cancelled';

const emptyDraft = (): Draft => ({
  title: '', type: 'Site Relocation', fromSite: 'Riverside Plant', from: '', toSite: 'Central Warehouse', to: '',
  start: addDays(AS_OF, 7), end: addDays(AS_OF, 7), mode: 'Truck', vehicle: '—', driver: '—', crew: '', cost: 0, notes: '', assets: []
});

@Component({
  selector: 'app-movement-planning',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './movement-planning.html',
  styleUrls: ['../mc-shared.css', './movement-planning.css']
})
export class MovementPlanning {
  /** Site chosen in the header; plans touching a non-scoped site (project site, vendor) stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly types = TYPES;
  readonly modes = MODES;
  readonly statuses = STATUSES;
  readonly sites = SITES;
  readonly vehicles = VEHICLES;
  readonly drivers = DRIVERS;
  readonly checks = CHECKS;
  readonly catalog = ASSETS;
  readonly hint = HINT;
  readonly kindIcon = KIND_ICON;
  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  readonly asOfLabel = short(AS_OF) + ' ' + AS_OF.slice(0, 4);
  readonly mrLink = '/movement-custody/asset-movement/movement-request';

  readonly rows = signal<Plan[]>(SEED);
  /** Conflict keys the planner has marked as resolved. */
  readonly resolved = signal<string[]>([]);
  /** Last conflict check time per plan id. */
  readonly checked = signal<Record<string, string>>({});

  view = signal<View>('calendar'); calMode = signal<'month' | 'week'>('month'); anchor = signal(AS_OF);
  siteF = signal(''); typeF = signal(''); statusF = signal(''); dateFrom = signal(''); dateTo = signal(''); q = signal('');
  selectedId = signal(''); toast = signal('');
  dialog = signal(false); draft = signal<Draft>(emptyDraft()); assetQ = signal(''); formErr = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) =>
    [r.fromSite, r.toSite].some((s) => !siteIdOf(s) || this.siteScope.matches(s))));

  readonly filtered = computed(() => {
    const site = this.siteF(), t = this.typeF(), st = this.statusF(), df = this.dateFrom(), dt = this.dateTo(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!site || r.fromSite === site || r.toSite === site) && (!t || r.type === t) &&
      (!st || (st === 'active' ? ACTIVE(r.status) : r.status === st)) &&
      (!df || r.end >= df) && (!dt || r.start <= dt) &&
      (!q || [r.id, r.title, r.from, r.to, r.mr, r.owner, ...r.assets, ...r.crew].some((v) => v.toLowerCase().includes(q))))
      .sort((a, b) => a.start.localeCompare(b.start) || a.id.localeCompare(b.id));
  });

  /** Conflict engine: maintenance, reservation and custody flags from linked modules + vehicle overlap between active plans. */
  readonly conflictMap = computed(() => {
    const all = this.rows(), done = new Set(this.resolved()), out = new Map<string, Conflict[]>();
    for (const p of all) {
      const list: Conflict[] = [];
      if (ACTIVE(p.status)) {
        for (const id of p.assets) {
          const a = ASSET_MAP.get(id);
          if (!a) continue;
          if (a.maint && p.type !== 'Maintenance Shipment') list.push({ key: `${p.id}|M|${id}`, kind: 'Asset under maintenance', assetId: id, ref: a.maint, detail: `${a.name} is locked out under open work order ${a.maint}.` });
          if (a.resv) list.push({ key: `${p.id}|R|${id}`, kind: 'Active reservation overlap', assetId: id, ref: a.resv, detail: `${a.name} is reserved on ${a.resv} during ${short(p.start)} – ${short(p.end)}.` });
          if (a.custody) list.push({ key: `${p.id}|C|${id}`, kind: 'Custody not accepted', assetId: id, ref: a.custody, detail: `Handover ${a.custody} to the current custodian is still pending acceptance.` });
        }
        if (p.vehicle !== '—' && !p.vehicle.startsWith('Courier')) {
          for (const o of all) {
            if (o.id !== p.id && ACTIVE(o.status) && o.vehicle === p.vehicle && o.start <= p.end && p.start <= o.end) {
              list.push({ key: `${p.id}|V|${o.id}`, kind: 'Vehicle double-booked', assetId: '—', ref: o.id, detail: `${p.vehicle} is also allocated to ${o.id} (${short(o.start)} – ${short(o.end)}).` });
            }
          }
        }
      }
      out.set(p.id, list.filter((c) => !done.has(c.key)));
    }
    return out;
  });

  readonly kpis = computed(() => {
    const rows = this.siteRows(), active = rows.filter((r) => ACTIVE(r.status)), horizon = addDays(AS_OF, 30);
    const next30 = active.filter((r) => r.start >= AS_OF && r.start <= horizon && r.status !== 'Converted to Request');
    const transport = active.filter((r) => (r.status === 'Draft' || r.status === 'Planned') && r.mode !== 'Hand-carry' && (r.vehicle === '—' || !r.check.handling));
    const conflicts = active.reduce((s, r) => s + this.conf(r).length, 0);
    const cost = active.reduce((s, r) => s + r.cost, 0);
    return [
      { label: 'Planned Moves (next 30 days)', value: String(next30.length), tone: 'purple' },
      { label: 'Assets Scheduled', value: String(active.reduce((s, r) => s + r.assets.length, 0)), tone: 'blue' },
      { label: 'Open Conflicts', value: String(conflicts), tone: 'red' },
      { label: 'Awaiting Transport', value: String(transport.length), tone: 'amber' },
      { label: 'Est. Cost (active plans)', value: this.money(cost), tone: 'lilac' },
      { label: 'Converted to Requests', value: String(rows.filter((r) => r.mr !== '').length), tone: 'green' }
    ];
  });

  readonly board = computed(() => BOARD.map((s) => ({ status: s, items: this.filtered().filter((r) => r.status === s) })));
  readonly cancelledCount = computed(() => this.filtered().filter((r) => r.status === 'Cancelled').length);

  readonly calTitle = computed(() => {
    const a = parse(this.anchor());
    if (this.calMode() === 'month') return `${MONTH[a.getMonth()]} ${a.getFullYear()}`;
    const m = mondayOf(this.anchor());
    return `Week of ${short(m)} – ${short(addDays(m, 6))} ${parse(addDays(m, 6)).getFullYear()}`;
  });
  readonly days = computed<Day[]>(() => {
    const a = parse(this.anchor()), month = this.calMode() === 'month';
    const first = month ? mondayOf(toIso(new Date(a.getFullYear(), a.getMonth(), 1))) : mondayOf(this.anchor());
    const plans = this.filtered().filter((r) => r.status !== 'Cancelled');
    return Array.from({ length: month ? 42 : 7 }, (_, i) => {
      const iso = addDays(first, i), d = parse(iso);
      return {
        iso, day: d.getDate(), inMonth: !month || d.getMonth() === a.getMonth(), today: iso === AS_OF,
        weekend: d.getDay() === 0 || d.getDay() === 6, plans: plans.filter((p) => p.start <= iso && iso <= p.end)
      };
    });
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly pickable = computed(() => {
    const q = this.assetQ().trim().toLowerCase();
    return ASSETS.filter((a) => !q || [a.id, a.name, a.cat, a.site].some((v) => v.toLowerCase().includes(q)));
  });

  // ---- derived per-plan values ----
  conf(p: Plan): Conflict[] { return this.conflictMap().get(p.id) ?? []; }
  asset(id: string): Asset { return ASSET_MAP.get(id) ?? { id, name: 'Unregistered asset', cat: '—', site: '—', custodian: '—', cond: 'Good' }; }
  money(n: number): string { return 'INR ' + n.toLocaleString('en-US'); }
  window(p: Plan): string { return p.start === p.end ? short(p.start) : `${short(p.start)} – ${short(p.end)}`; }
  stClass(s: Status): string { return ['dr', 'pl', 'rc', 'cv', 'cp', 'cx'][STATUSES.indexOf(s)]; }
  typeClass(t: PlanType): string { return ['reloc', 'mob', 'demob', 'rebal', 'mnt'][TYPES.indexOf(t)]; }
  modeIcon(m: Mode): string { return { Truck: '🚛', Van: '🚐', Courier: '📦', Forklift: '🏗', 'Hand-carry': '🧳' }[m]; }
  checkDone(p: Plan): number { return CHECKS.filter((c) => p.check[c.k]).length; }
  stops(p: Plan): { place: string; act: string; at: string }[] {
    const pts = [{ place: p.from, act: 'Pick-up & load' }, ...p.via.map((v) => ({ place: v, act: /Gate|checkpoint/i.test(v) ? 'Gate / checkpoint scan' : 'Via' })), { place: p.to, act: 'Drop-off & receipt' }];
    return pts.map((s, i) => { const m = 8 * 60 + i * 50; return { ...s, at: `${pad(Math.floor(m / 60))}:${pad(m % 60)}` }; });
  }
  stageIdx(s: Status): number { return BOARD.indexOf(s); }
  readonly boardStages = BOARD;

  // ---- view / calendar ----
  shift(dir: number): void {
    if (this.calMode() === 'week') { this.anchor.set(addDays(this.anchor(), dir * 7)); return; }
    const a = parse(this.anchor());
    this.anchor.set(toIso(new Date(a.getFullYear(), a.getMonth() + dir, 1)));
  }
  goToday(): void { this.anchor.set(AS_OF); }
  openDay(iso: string): void { this.anchor.set(iso); this.calMode.set('week'); }
  resetFilters(): void { this.siteF.set(''); this.typeF.set(''); this.statusF.set(''); this.dateFrom.set(''); this.dateTo.set(''); this.q.set(''); }
  open(id: string): void { this.selectedId.set(id); }
  close(): void { this.selectedId.set(''); }

  // ---- actions ----
  checkAll(): void {
    const now = this.stamp(), active = this.siteRows().filter((r) => ACTIVE(r.status));
    this.checked.update((m) => { const n = { ...m }; for (const r of active) n[r.id] = now; return n; });
    const total = active.reduce((s, r) => s + this.conf(r).length, 0);
    const affected = active.filter((r) => this.conf(r).length).length;
    this.flash(total ? `Conflict check: ${total} conflict(s) across ${affected} plan(s).` : 'Conflict check: no conflicts found.');
  }
  checkOne(p: Plan): void {
    this.checked.update((m) => ({ ...m, [p.id]: this.stamp() }));
    const n = this.conf(p).length;
    this.flash(n ? `${p.id}: ${n} conflict(s) found.` : `${p.id}: no conflicts – ready to convert.`);
  }
  resolve(c: Conflict): void { this.resolved.update((l) => [...l, c.key]); this.flash(`${c.kind} (${c.ref}) marked resolved.`); }

  toggleCheck(p: Plan, k: CheckKey): void { this.patch(p.id, { check: { ...p.check, [k]: !p.check[k] } }); }
  setVehicle(p: Plan, v: string): void { this.patch(p.id, { vehicle: v }); }
  setDriver(p: Plan, v: string): void { this.patch(p.id, { driver: v }); }

  advance(p: Plan): void {
    if (p.status === 'Draft') {
      if (!p.assets.length) { this.flash('Add at least one asset before planning.'); return; }
      this.patch(p.id, { status: 'Planned' }); this.flash(`${p.id} → Planned`);
    } else if (p.status === 'Planned') {
      const needsVehicle = p.mode === 'Truck' || p.mode === 'Van' || p.mode === 'Forklift';
      if (needsVehicle && (p.vehicle === '—' || p.driver === '—')) { this.flash('Allocate a vehicle and driver to confirm resources.'); return; }
      this.patch(p.id, { status: 'Resources Confirmed' }); this.flash(`${p.id} → Resources Confirmed`);
    } else if (p.status === 'Converted to Request') {
      this.patch(p.id, { status: 'Completed' }); this.flash(`${p.id} marked completed.`);
    }
  }
  convert(p: Plan): void {
    if (p.status !== 'Planned' && p.status !== 'Resources Confirmed') { this.flash('Only Planned or Resources Confirmed plans can be converted.'); return; }
    const n = this.conf(p).length;
    if (n) { this.flash(`Resolve ${n} conflict(s) before converting to a movement request.`); return; }
    const max = Math.max(124, ...this.rows().map((r) => Number(r.mr.slice(8)) || 0));
    const mr = `MR-2026-${String(max + 1).padStart(4, '0')}`;
    const pending = CHECKS.length - this.checkDone(p);
    this.patch(p.id, { status: 'Converted to Request', mr });
    this.flash(`${p.id} converted to ${mr}${pending ? ` – ${pending} checklist item(s) still open` : ''}.`);
  }
  duplicate(p: Plan): void {
    const id = this.nextId();
    this.rows.update((l) => [...l, { ...p, id, title: `${p.title} (copy)`, status: 'Draft', mr: '', owner: ME, check: ck(false, false, false, false), assets: [...p.assets], crew: [...p.crew], equipment: [...p.equipment], via: [...p.via] }]);
    this.selectedId.set(id);
    this.flash(`Duplicated ${p.id} as ${id} (Draft).`);
  }
  cancel(p: Plan): void {
    if (!this.canCancel(p)) return;
    this.patch(p.id, { status: 'Cancelled' });
    this.flash(`${p.id} cancelled.`);
  }
  canCancel(p: Plan): boolean { return p.status === 'Draft' || p.status === 'Planned' || p.status === 'Resources Confirmed'; }

  // ---- new plan dialog ----
  newPlan(): void { this.draft.set(emptyDraft()); this.assetQ.set(''); this.formErr.set(''); this.dialog.set(true); }
  closeDialog(): void { this.dialog.set(false); }
  setD<K extends keyof Draft>(k: K, v: Draft[K]): void { this.draft.update((d) => ({ ...d, [k]: v })); }
  toggleAsset(id: string): void {
    this.draft.update((d) => ({ ...d, assets: d.assets.includes(id) ? d.assets.filter((x) => x !== id) : [...d.assets, id] }));
  }
  saveDraft(asPlanned: boolean): void {
    const d = this.draft();
    if (!d.title.trim() || !d.from.trim() || !d.to.trim()) { this.formErr.set('Title, from and to locations are required.'); return; }
    if (!d.start || !d.end || d.end < d.start) { this.formErr.set('Enter a valid planned window (end on or after start).'); return; }
    if (!d.assets.length) { this.formErr.set('Select at least one asset.'); return; }
    const id = this.nextId();
    const plan: Plan = {
      id, title: d.title.trim(), type: d.type, fromSite: d.fromSite, from: d.from.trim(), toSite: d.toSite, to: d.to.trim(),
      start: d.start, end: d.end, assets: d.assets, mode: d.mode, vehicle: d.vehicle, driver: d.driver,
      crew: d.crew.split(',').map((c) => c.trim()).filter((c) => c), equipment: [], via: [], cost: Number(d.cost) || 0,
      status: asPlanned ? 'Planned' : 'Draft', mr: '', owner: ME, notes: d.notes.trim(), check: ck(false, false, false, false)
    };
    this.rows.update((l) => [...l, plan]);
    this.dialog.set(false);
    this.selectedId.set(id);
    const n = this.conf(plan).length;
    this.flash(`${id} created as ${plan.status}${n ? ` – ${n} conflict(s) detected` : ''}.`);
  }

  private nextId(): string {
    const max = Math.max(...this.rows().map((r) => Number(r.id.slice(8)) || 0));
    return `MP-2026-${String(max + 1).padStart(3, '0')}`;
  }
  private stamp(): string { const d = new Date(); return `${pad(d.getHours())}:${pad(d.getMinutes())}`; }
  private patch(id: string, p: Partial<Plan>): void { this.rows.update((l) => l.map((r) => (r.id === id ? { ...r, ...p } : r))); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2800); }
}
