import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf } from 'shared-ui';

type LocStatus = 'Located' | 'In Movement' | 'Last Seen > 24h' | 'Not Located';
type LocSource = 'BLE' | 'RFID' | 'GPS' | 'Wi-Fi' | 'Manual';
type DeviceHealth = 'Good' | 'Low Battery' | 'Weak Signal' | 'No Recent Reads' | 'Offline';
type ReconResult = 'Matched' | 'Mismatch' | 'Resolved (Verified)' | 'Mismatch Confirmed' | 'Not Located';

interface TrackedAsset {
  id: string;
  name: string;
  category: string;
  /** Observed (device-reported) location = site › area. Never changes the organisational assignment. */
  site: string;
  area: string;
  custodian: string;
  lastSeen: string;
  status: LocStatus;
  model: string;
  serial: string;
  tagId: string;
  source: string;
  condition: string;
  movement: string;
  /** Organisational (business) location the asset is assigned to. */
  assignedLocation: string;
  /** Where the asset should be right now (assigned, or destination of an approved movement). */
  expectedLocation: string;
  expectedReason: string;
  /** Last location with a valid device fix. */
  lastKnownLocation: string;
  assignedTo: string;
  locSource: LocSource;
  /** Location confidence, 0–100 %. */
  confidence: number;
  accuracy: string;
  deviceHealth: DeviceHealth;
  /** Tag battery %, null for passive tags (RFID). */
  battery: number | null;
  freshness: string;
}

interface Verification {
  location: string;
  by: string;
  at: string;
  note: string;
}

type TrackingTech = 'BLE' | 'BLE AoA' | 'RFID' | 'GPS' | 'UWB' | 'Wi-Fi' | 'Barcode' | 'Manual';
type Freshness = 'Fresh' | 'Aging' | 'Stale';
type LedState = 'Sent' | 'Acknowledged';

/** Tracking-device telemetry per asset (FD – from Tracking & IoT). */
interface TrackingInfo {
  tech: TrackingTech;
  /** Minutes since the last valid observation. */
  ageMin: number;
  online: boolean;
  lastComm: string;
  /** Tag has an LED that can be flashed by the device command service. */
  led: boolean;
}

/** Configurable Location Freshness Policy row (thresholds in minutes). */
interface FreshnessPolicy {
  key: string;
  tech: TrackingTech;
  assetType: string;
  freshMin: number;
  staleMin: number;
}

interface ManualUpdate {
  location: string;
  reason: string;
  note: string;
  by: string;
  at: string;
}

const TRACKING: Record<string, TrackingInfo> = {
  'CNC-00123': { tech: 'BLE AoA', ageMin: 1, online: true, lastComm: '18 Nov 2026, 05:28 PM', led: true },
  'AST-0012': { tech: 'GPS', ageMin: 1, online: true, lastComm: '05:27 PM', led: false },
  'LAP-03211': { tech: 'Wi-Fi', ageMin: 2, online: true, lastComm: '05:26 PM', led: false },
  'AST-0017': { tech: 'BLE', ageMin: 3, online: true, lastComm: '05:25 PM', led: true },
  'PMP-00211': { tech: 'BLE', ageMin: 36, online: true, lastComm: '04:52 PM', led: true },
  'MON-07710': { tech: 'RFID', ageMin: 2999, online: false, lastComm: '16 Nov 2026, 03:11 PM', led: false },
  'TB-00992': { tech: 'RFID', ageMin: 168, online: true, lastComm: '02:40 PM', led: false },
  'GSE-00567': { tech: 'GPS', ageMin: 176, online: true, lastComm: '02:32 PM', led: false },
  'MED-00118': { tech: 'BLE', ageMin: 250, online: true, lastComm: '01:18 PM', led: true },
  'RCK-00045': { tech: 'RFID', ageMin: 263, online: true, lastComm: '01:05 PM', led: false },
  'PRJ-00310': { tech: 'BLE', ageMin: 23040, online: false, lastComm: '02 Nov 2026, 10:42 AM', led: true }
};

@Component({
  selector: 'app-current-location',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './current-location.html',
  styleUrls: ['./current-location.css', './current-location-ext.css']
})
export class CurrentLocation {
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.timers.forEach((t) => clearTimeout(t)));
  }

  readonly assets: TrackedAsset[] = [
    { id: 'CNC-00123', name: 'CNC Machine', category: 'Production Equipment', site: 'Plant A', area: 'Shop Floor › Line-02', custodian: 'Rohan Desai', lastSeen: '18 Nov 2026, 05:28 PM', status: 'Located', model: 'VF-3SS', serial: 'VF3SS-784521', tagId: 'BLE-9F3A21', source: 'BLE (±0.8 m)', condition: 'In Use', movement: 'Stationary (Since 2h 14m)',
      assignedLocation: 'Plant A › Shop Floor › Line-02', expectedLocation: 'Plant A › Shop Floor › Line-02', expectedReason: 'Assigned location', lastKnownLocation: 'Plant A › Shop Floor › Line-02', assignedTo: 'Production', locSource: 'BLE', confidence: 96, accuracy: '±0.8 m', deviceHealth: 'Good', battery: 82, freshness: 'Live (< 1 min)' },
    { id: 'AST-0012', name: 'Forklift', category: 'Material Handling', site: 'Yard', area: 'Gate B', custodian: 'Vikram J.', lastSeen: '05:27 PM', status: 'Located', model: 'FL-25', serial: 'FL25-110442', tagId: 'GPS-1A22B0', source: 'GPS (±3 m)', condition: 'In Use', movement: 'Stationary (Since 40m)',
      assignedLocation: 'Yard › Parking Bay P2', expectedLocation: 'Yard › Parking Bay P2', expectedReason: 'Assigned location (no open movement)', lastKnownLocation: 'Yard › Gate B', assignedTo: 'Logistics', locSource: 'GPS', confidence: 88, accuracy: '±3 m', deviceHealth: 'Good', battery: 64, freshness: 'Live (1 min)' },
    { id: 'LAP-03211', name: 'Laptop', category: 'IT Equipment', site: 'HQ', area: 'Floor 16 › Workspace-1624', custodian: 'Neha K.', lastSeen: '05:26 PM', status: 'Located', model: 'ThinkPad T14', serial: 'PF3K9921', tagId: 'WIFI-77C1', source: 'Wi-Fi (±5 m)', condition: 'In Use', movement: 'Stationary (Since 6h)',
      assignedLocation: 'HQ › Floor 16 › Workspace-1624', expectedLocation: 'HQ › Floor 16 › Workspace-1624', expectedReason: 'Assigned location', lastKnownLocation: 'HQ › Floor 16 › Workspace-1624', assignedTo: 'IT – End User', locSource: 'Wi-Fi', confidence: 72, accuracy: '±5 m', deviceHealth: 'Good', battery: 47, freshness: 'Fresh (2 min)' },
    { id: 'AST-0017', name: 'Trolley', category: 'Operations Trolley', site: 'Plant A', area: 'Assembly Station-S3', custodian: 'Sanjay P.', lastSeen: '05:25 PM', status: 'In Movement', model: 'TR-200', serial: 'TR200-3381', tagId: 'BLE-5D90E4', source: 'BLE (±1.2 m)', condition: 'In Use', movement: 'Moving',
      assignedLocation: 'Plant A › Assembly Station-S1', expectedLocation: 'Plant A › Assembly Station-S3', expectedReason: 'Approved movement MR-2026-01482 (S1 → S3)', lastKnownLocation: 'Plant A › Assembly Station-S3', assignedTo: 'Operations', locSource: 'BLE', confidence: 81, accuracy: '±1.2 m', deviceHealth: 'Good', battery: 58, freshness: 'Live (3 min)' },
    { id: 'PMP-00211', name: 'Water Pump', category: 'Utility', site: 'Plant B', area: 'Utility Room', custodian: 'Meera I.', lastSeen: '04:52 PM', status: 'Located', model: 'WP-90', serial: 'WP90-5521', tagId: 'BLE-2B71C8', source: 'BLE (±1 m)', condition: 'In Use', movement: 'Stationary (Since 3d)',
      assignedLocation: 'Plant B › Utility Room', expectedLocation: 'Plant B › Utility Room', expectedReason: 'Assigned location', lastKnownLocation: 'Plant B › Utility Room', assignedTo: 'Facilities', locSource: 'BLE', confidence: 93, accuracy: '±1 m', deviceHealth: 'Low Battery', battery: 14, freshness: 'Fresh (36 min)' },
    { id: 'MON-07710', name: 'Monitor', category: 'IT Accessory', site: 'HQ', area: 'Floor 16 › IT Store', custodian: '—', lastSeen: '16 Nov 2026, 03:11 PM', status: 'Last Seen > 24h', model: 'U2723QE', serial: 'CN0W9921', tagId: 'RFID-8812', source: 'RFID', condition: 'In Store', movement: 'Stationary (Since 5d)',
      assignedLocation: 'HQ › Floor 12 › IT Store', expectedLocation: 'HQ › Floor 12 › IT Store', expectedReason: 'Assigned location', lastKnownLocation: 'HQ › Floor 16 › IT Store', assignedTo: 'IT Stores', locSource: 'RFID', confidence: 55, accuracy: 'Zone level', deviceHealth: 'No Recent Reads', battery: null, freshness: 'Stale (2d 2h)' },
    { id: 'TB-00992', name: 'Tool Box', category: 'Tools & Spares', site: 'Plant A', area: 'Maintenance Store', custodian: '—', lastSeen: '02:40 PM', status: 'Located', model: 'TB-12', serial: 'TB12-0092', tagId: 'RFID-4410', source: 'RFID', condition: 'In Store', movement: 'Stationary (Since 2d)',
      assignedLocation: 'Plant A › Maintenance Store', expectedLocation: 'Plant A › Maintenance Store', expectedReason: 'Assigned location', lastKnownLocation: 'Plant A › Maintenance Store', assignedTo: 'Maintenance', locSource: 'RFID', confidence: 90, accuracy: 'Zone level', deviceHealth: 'Good', battery: null, freshness: 'Fresh (2h 48m)' },
    { id: 'GSE-00567', name: 'Baggage Tug (GSE)', category: 'GSE', site: 'Airport', area: 'GSE Yard Zone-A', custodian: 'Kabir S.', lastSeen: '02:32 PM', status: 'Located', model: 'BT-50', serial: 'BT50-7712', tagId: 'GPS-9C03D1', source: 'GPS (±2 m)', condition: 'In Use', movement: 'Stationary (Since 1h)',
      assignedLocation: 'Airport › GSE Yard Zone-B', expectedLocation: 'Airport › GSE Yard Zone-B', expectedReason: 'Assigned location (no open movement)', lastKnownLocation: 'Airport › GSE Yard Zone-A', assignedTo: 'Ground Operations', locSource: 'GPS', confidence: 91, accuracy: '±2 m', deviceHealth: 'Good', battery: 76, freshness: 'Fresh (2h 56m)' },
    { id: 'MED-00118', name: 'Medical Cart', category: 'Healthcare Equipment', site: 'Hospital', area: 'OT Block OT-03', custodian: 'Dr. Reem', lastSeen: '01:18 PM', status: 'Located', model: 'MC-40', serial: 'MC40-9921', tagId: 'BLE-7E10A9', source: 'BLE (±1 m)', condition: 'In Use', movement: 'Stationary (Since 4h)',
      assignedLocation: 'Hospital › OT Block OT-03', expectedLocation: 'Hospital › OT Block OT-03', expectedReason: 'Assigned location', lastKnownLocation: 'Hospital › OT Block OT-03', assignedTo: 'Surgery', locSource: 'BLE', confidence: 89, accuracy: '±1 m', deviceHealth: 'Weak Signal', battery: 69, freshness: 'Fresh (4h 10m)' },
    { id: 'RCK-00045', name: 'Server Rack', category: 'IT Infrastructure', site: 'DC-01', area: 'Row-B Rack-12', custodian: '—', lastSeen: '01:05 PM', status: 'Located', model: 'RK-42U', serial: 'RK42-0045', tagId: 'RFID-1190', source: 'RFID', condition: 'In Use', movement: 'Stationary (Since 30d)',
      assignedLocation: 'DC-01 › Row-B Rack-12', expectedLocation: 'DC-01 › Row-B Rack-12', expectedReason: 'Assigned location', lastKnownLocation: 'DC-01 › Row-B Rack-12', assignedTo: 'IT Infrastructure', locSource: 'RFID', confidence: 98, accuracy: 'Zone level', deviceHealth: 'Good', battery: null, freshness: 'Fresh (4h 23m)' },
    { id: 'PRJ-00310', name: 'Projector', category: 'IT Equipment', site: 'HQ', area: 'Floor 14 › Meeting Room 1402', custodian: '—', lastSeen: '02 Nov 2026, 10:42 AM', status: 'Not Located', model: 'EB-L520U', serial: 'X7JK001234', tagId: 'BLE-3C44F2', source: 'BLE (no signal)', condition: 'Unknown', movement: 'Unknown',
      assignedLocation: 'HQ › Floor 14 › Meeting Room 1402', expectedLocation: 'HQ › Floor 14 › Meeting Room 1402', expectedReason: 'Assigned location', lastKnownLocation: 'HQ › Floor 14 › Meeting Room 1402', assignedTo: 'Facilities – AV', locSource: 'BLE', confidence: 0, accuracy: '—', deviceHealth: 'Offline', battery: 0, freshness: 'No signal (16d)' }
  ];

  /**
   * Location-state buckets. Every asset is in exactly one bucket, so
   * Total Assets is computed as their sum and always reconciles.
   */
  readonly buckets = [
    { label: 'Located', count: 42760, tone: 'green' },
    { label: 'Last Seen > 24h', count: 4210, tone: 'amber' },
    { label: 'Not Located', count: 2710, tone: 'red' },
    { label: 'In Movement', count: 320, tone: 'blue' }
  ];
  readonly totalAssets = this.buckets.reduce((s, b) => s + b.count, 0);
  readonly totalLabel = this.totalAssets.toLocaleString('en-US');
  /** Shared figure – the same value is shown on Custody Management. */
  readonly underCustody = 18450;

  readonly kpis = [
    { label: 'Total Assets', value: this.totalLabel, tone: 'purple' },
    ...this.buckets.map((b) => ({
      label: b.label === 'Located' ? `Located (${this.pct(b.count)})` : b.label,
      value: b.count.toLocaleString('en-US'),
      tone: b.tone
    })),
    { label: 'Under Custody', value: this.underCustody.toLocaleString('en-US'), tone: 'violet' }
  ];
  readonly breakdown =
    'Total ' + this.totalLabel + ' = ' + this.buckets.map((b) => b.label + ' ' + b.count.toLocaleString('en-US')).join(' + ') +
    '. Under Custody is an independent dimension (assets with a named custodian) and is not part of the total.';

  readonly sites = ['Plant A', 'Plant B', 'HQ', 'Yard', 'Airport', 'Hospital', 'DC-01'];
  readonly categories = [...new Set(this.assets.map((a) => a.category))];
  readonly statuses: LocStatus[] = ['Located', 'In Movement', 'Last Seen > 24h', 'Not Located'];
  readonly reconResults: ReconResult[] = ['Matched', 'Mismatch', 'Resolved (Verified)', 'Mismatch Confirmed', 'Not Located'];

  search = signal('');
  category = signal('');
  site = signal('');
  status = signal('');
  recon = signal('');
  live = signal(true);
  view = signal<'map' | 'floor'>('map');
  tab = signal<'details' | 'history'>('details');
  listTab = signal<'list' | 'recon'>('list');
  selectedId = signal('CNC-00123');

  /** Manual location verifications, keyed by asset id (local only). */
  verifications = signal<Record<string, Verification>>({
    'RCK-00045': { location: 'DC-01 › Row-B Rack-12', by: 'Faisal A.', at: '15 Nov 2026, 10:04 AM', note: 'Quarterly DC audit' }
  });
  verifying = signal(false);
  verifyLocation = signal('');
  verifyNote = signal('');

  /** Location Freshness Policy – thresholds are configurable per tracking technology / asset type (BE). */
  policies = signal<FreshnessPolicy[]>([
    { key: 'gps', tech: 'GPS', assetType: 'Vehicles / GSE', freshMin: 15, staleMin: 60 },
    { key: 'aoa', tech: 'BLE AoA', assetType: 'Production equipment', freshMin: 15, staleMin: 120 },
    { key: 'ble', tech: 'BLE', assetType: 'Trolleys / carts / pumps', freshMin: 120, staleMin: 480 },
    { key: 'uwb', tech: 'UWB', assetType: 'High-value tools', freshMin: 5, staleMin: 30 },
    { key: 'wifi', tech: 'Wi-Fi', assetType: 'IT end-user devices', freshMin: 60, staleMin: 1440 },
    { key: 'rfid', tech: 'RFID', assetType: 'Checkpoint / store items', freshMin: 1440, staleMin: 2880 },
    { key: 'bar', tech: 'Barcode', assetType: 'Scanned inventory', freshMin: 10080, staleMin: 43200 },
    { key: 'man', tech: 'Manual', assetType: 'Manual scan / audit', freshMin: 43200, staleMin: 86400 }
  ]);
  showPolicy = signal(false);

  /** Tracking enabled / disabled per asset (FE toggle; default enabled). */
  trackingOff = signal<Record<string, boolean>>({ 'PRJ-00310': true });

  /** Manual location updates (FE) with reason and audit note, keyed by asset id. */
  manualUpdates = signal<Record<string, ManualUpdate>>({});
  manualOpen = signal(false);
  manualLocation = signal('');
  manualReason = signal('');
  manualNote = signal('');
  readonly manualReasons = ['Tag not reporting', 'Device battery dead', 'Physical audit / cycle count', 'Asset moved without tag', 'Correction of wrong reading', 'Other'];
  readonly manualLocations = ['Plant A › Shop Floor › Line-01', 'Plant A › Shop Floor › Line-02', 'Plant A › Maintenance Store', 'Plant B › Utility Room', 'HQ › Floor 12 › IT Store', 'HQ › Floor 16 › IT Store', 'Yard › Parking Bay P2', 'Airport › GSE Yard Zone-B', 'DC-01 › Row-B Rack-12'];

  /** Locate Asset / Flash LED command state (device command service). */
  ledState = signal<Record<string, LedState>>({});
  private readonly timers: ReturnType<typeof setTimeout>[] = [];

  /** Multi-status example (section 8): independent status dimensions, each owned by its module. */
  readonly multiStatus = [
    { dim: 'Lifecycle', value: 'Active', owner: 'Assets', src: 'LM' },
    { dim: 'Current Location', value: 'Warehouse B – Zone 03', owner: 'Location service', src: 'FD' },
    { dim: 'Assigned Location', value: 'Warehouse A', owner: 'Assignment', src: 'FE' },
    { dim: 'Motion', value: 'Moving', owner: 'Tracking & IoT', src: 'FD' },
    { dim: 'Tracking', value: 'Online', owner: 'Tracking & IoT', src: 'FD' },
    { dim: 'Assignment', value: 'Operations Department', owner: 'Assignment', src: 'FE' },
    { dim: 'Custody', value: 'Operator A', owner: 'Custody', src: 'FE' },
    { dim: 'Usage', value: 'Checked Out', owner: 'Check-Out', src: 'FE' },
    { dim: 'Movement Authorization', value: 'Not Authorized', owner: 'Movement', src: 'BE' },
    { dim: 'Reservation', value: 'None', owner: 'Reservation', src: 'FE' },
    { dim: 'Maintenance', value: 'Operational', owner: 'Maintenance', src: 'LM' },
    { dim: 'Inspection', value: 'Passed', owner: 'Inspection', src: 'LM' },
    { dim: 'Availability', value: 'Unavailable', owner: 'Availability engine', src: 'BE' }
  ];

  readonly siteAssets = computed(() => this.assets.filter((a) => !siteIdOf(a.site) || this.siteScope.matches(a.site)));

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    this.verifications();
    return this.siteAssets().filter(
      (a) =>
        (!this.category() || a.category === this.category()) &&
        (!this.site() || a.site === this.site()) &&
        (!this.status() || a.status === this.status()) &&
        (!this.recon() || this.reconOf(a) === this.recon()) &&
        (!q || [a.id, a.name, a.serial, a.tagId, a.custodian].some((v) => v.toLowerCase().includes(q)))
    );
  });
  readonly selected = computed(() => this.siteAssets().find((a) => a.id === this.selectedId()) ?? this.siteAssets()[0] ?? this.assets[0]);

  readonly reconSummary = computed(() => {
    this.verifications();
    const rows = this.siteAssets();
    const count = (r: ReconResult) => rows.filter((a) => this.reconOf(a) === r).length;
    return [
      { label: 'Matched', value: count('Matched'), tone: 'green' },
      { label: 'Open Mismatch', value: count('Mismatch'), tone: 'red' },
      { label: 'Verified', value: count('Resolved (Verified)') + count('Mismatch Confirmed'), tone: 'blue' },
      { label: 'Not Located', value: count('Not Located'), tone: 'amber' }
    ];
  });

  /** Locations offered in the manual verification form for the selected asset. */
  readonly verifyOptions = computed(() => {
    const a = this.selected();
    return [...new Set([this.observed(a), a.expectedLocation, a.assignedLocation, a.lastKnownLocation].filter(Boolean))];
  });

  initials(name: string): string {
    return name === '—' ? '' : name.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase();
  }
  statusClass(s: LocStatus): string {
    return s === 'Located' ? 'ok' : s === 'In Movement' ? 'move' : s === 'Not Located' ? 'bad' : 'warn';
  }

  /** Observed location reported by the tracking device; empty when the asset is not located. */
  observed(a: TrackedAsset): string {
    const m = this.manualUpdates()[a.id];
    if (m) return m.location;
    return a.status === 'Not Located' ? '' : `${a.site} › ${a.area}`;
  }

  trackingOf(a: TrackedAsset): TrackingInfo {
    return TRACKING[a.id] ?? { tech: a.locSource, ageMin: 0, online: true, lastComm: a.lastSeen, led: false };
  }
  policyOf(a: TrackedAsset): FreshnessPolicy | null {
    const tech = this.manualUpdates()[a.id] ? 'Manual' : this.trackingOf(a).tech;
    return this.policies().find((p) => p.tech === tech) ?? null;
  }
  /** Fresh / Aging / Stale, evaluated against the configurable policy (BE). */
  freshnessOf(a: TrackedAsset): Freshness {
    const p = this.policyOf(a);
    const age = this.manualUpdates()[a.id] ? 0 : this.trackingOf(a).ageMin;
    if (!p) return age <= 1440 ? 'Fresh' : 'Stale';
    return age <= p.freshMin ? 'Fresh' : age <= p.staleMin ? 'Aging' : 'Stale';
  }
  freshClass(f: Freshness): string {
    return f === 'Fresh' ? 'ok' : f === 'Aging' ? 'warn' : 'bad';
  }
  fmtMin(m: number): string {
    if (m >= 1440 && m % 1440 === 0) return m / 1440 + ' d';
    if (m >= 60 && m % 60 === 0) return m / 60 + ' h';
    return m + ' min';
  }
  setPolicy(key: string, field: 'freshMin' | 'staleMin', v: number | string): void {
    const n = Math.max(1, Math.round(+v || 0));
    this.policies.update((list) => list.map((p) => (p.key === key ? { ...p, [field]: n } : p)));
  }
  isTracking(a: TrackedAsset): boolean {
    return !this.trackingOff()[a.id];
  }
  toggleTracking(a: TrackedAsset): void {
    this.trackingOff.update((t) => ({ ...t, [a.id]: this.isTracking(a) }));
  }
  /** Last verified by / date – latest of manual verification or manual location update. */
  lastVerified(a: TrackedAsset): string {
    const m = this.manualUpdates()[a.id];
    if (m) return `${m.by} · ${m.at} (manual update)`;
    const v = this.verificationOf(a);
    return v ? `${v.by} · ${v.at}` : 'Not verified';
  }

  canFlash(a: TrackedAsset): boolean {
    const t = this.trackingOf(a);
    return (t.tech === 'BLE' || t.tech === 'BLE AoA') && t.led && t.online && this.isTracking(a);
  }
  flashLed(a: TrackedAsset): void {
    if (!this.canFlash(a) || this.ledState()[a.id] === 'Sent') return;
    const id = a.id;
    this.ledState.update((s) => ({ ...s, [id]: 'Sent' }));
    this.timers.push(setTimeout(() => this.ledState.update((s) => ({ ...s, [id]: 'Acknowledged' })), 1800));
  }

  openManual(): void {
    const a = this.selected();
    this.manualLocation.set(this.observed(a) || a.lastKnownLocation);
    this.manualReason.set('');
    this.manualNote.set('');
    this.manualOpen.set(true);
  }
  saveManual(): void {
    const a = this.selected();
    if (!this.manualLocation() || !this.manualReason()) return;
    const at = new Date().toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true });
    this.manualUpdates.update((m) => ({ ...m, [a.id]: { location: this.manualLocation(), reason: this.manualReason(), note: this.manualNote().trim(), by: 'You', at } }));
    this.manualOpen.set(false);
  }
  selectExample(): void {
    this.select('AST-0012');
    this.tab.set('details');
  }
  verificationOf(a: TrackedAsset): Verification | null {
    return this.verifications()[a.id] ?? null;
  }
  isMismatch(a: TrackedAsset): boolean {
    const obs = this.observed(a);
    return !!obs && obs !== a.expectedLocation;
  }
  reconOf(a: TrackedAsset): ReconResult {
    const v = this.verificationOf(a);
    if (!this.observed(a) && !v) return 'Not Located';
    if (!this.isMismatch(a) && !v) return 'Matched';
    if (!v) return 'Mismatch';
    return v.location === a.expectedLocation ? (this.isMismatch(a) ? 'Resolved (Verified)' : 'Matched') : 'Mismatch Confirmed';
  }
  reconClass(r: ReconResult): string {
    return r === 'Matched' || r === 'Resolved (Verified)' ? 'ok' : r === 'Mismatch' ? 'bad' : r === 'Mismatch Confirmed' ? 'warn' : 'muted';
  }
  custodyOf(a: TrackedAsset): string {
    return a.custodian === '—' ? 'Not in Custody' : 'In Custody';
  }
  motionOf(a: TrackedAsset): string {
    return a.status === 'In Movement' ? 'Moving' : a.status === 'Not Located' ? 'Unknown' : 'Stationary';
  }
  confClass(c: number): string {
    return c >= 85 ? 'ok' : c >= 60 ? 'warn' : 'bad';
  }
  batteryLabel(a: TrackedAsset): string {
    return a.battery === null ? 'N/A (passive tag)' : a.battery + '%';
  }
  healthClass(h: DeviceHealth): string {
    return h === 'Good' ? 'ok' : h === 'Offline' ? 'bad' : 'warn';
  }

  select(id: string): void {
    if (id !== this.selectedId()) this.verifying.set(false);
    this.selectedId.set(id);
  }
  openReconciliation(a: TrackedAsset): void {
    this.select(a.id);
    this.tab.set('details');
    this.startVerify();
  }
  startVerify(): void {
    const a = this.selected();
    this.verifyLocation.set(this.observed(a) || a.lastKnownLocation);
    this.verifyNote.set('');
    this.verifying.set(true);
  }
  confirmVerify(): void {
    const a = this.selected();
    const location = this.verifyLocation();
    if (!location) return;
    const now = new Date();
    const at = now.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true });
    // Verification records where the asset physically is; it does NOT change the assigned location.
    this.verifications.update((v) => ({ ...v, [a.id]: { location, by: 'You', at, note: this.verifyNote().trim() } }));
    this.verifying.set(false);
  }

  private pct(n: number): string {
    return ((n / this.totalAssets) * 100).toFixed(1) + '%';
  }
}
