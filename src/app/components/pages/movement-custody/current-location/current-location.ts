import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SAMPLE_ASSETS, SiteScopeService, siteIdOf, mockOnly, shellStamp } from 'shared-ui';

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

/** Tracking technology by asset type (forklifts GPS, trolleys and pallet jacks BLE, laptops Wi-Fi, fixed plant by barcode). */
const TECH: Record<string, TrackingTech> = { flt: 'GPS', pjk: 'BLE', trl: 'BLE', lap: 'Wi-Fi' };

interface Built { assets: TrackedAsset[]; tracking: Record<string, TrackingInfo> }

/** One row per live (not disposed) sample asset; status follows the register and the IoT tag's network state. */
function build(): Built {
  const assets: TrackedAsset[] = [];
  const tracking: Record<string, TrackingInfo> = {};
  for (const a of SAMPLE_ASSETS.filter((x) => x.status !== 'Disposed')) {
    const tech: TrackingTech = a.device ? (TECH[a.typeKey] ?? 'BLE') : TECH[a.typeKey] ?? 'Barcode';
    const net = a.device?.network ?? 'Online';
    const ageMin = a.status === 'Checked Out' ? 15 : a.device ? (net === 'Online' ? 2 + (a.id % 7) * 5 : net === 'Idle' ? 140 + a.id * 3 : 2900 + a.id * 40) : 600 + a.id * 20;
    const status: LocStatus = a.status === 'Checked Out' ? 'In Movement' : net === 'Offline' ? (a.id % 2 ? 'Not Located' : 'Last Seen > 24h') : a.device && net === 'Idle' && a.status === 'Active' ? 'Located' : 'Located';
    const loc = `${a.siteName} › ${a.zone}`;
    const stamp = shellStamp(-Math.floor(ageMin / 1440), `${String(8 + (a.id % 9)).padStart(2, '0')}:${String((a.id * 7) % 60).padStart(2, '0')}`);
    tracking[a.tag] = { tech, ageMin, online: net !== 'Offline', lastComm: stamp, led: tech === 'BLE' };
    assets.push({
      id: a.tag, name: a.name.replace(/ 14"$/, ''), category: a.category, site: a.siteName, area: a.zone, custodian: a.custodian || '—', lastSeen: stamp, status,
      model: a.model, serial: a.serial, tagId: a.device?.tagId ?? '—', source: a.device ? 'IoT tag' : 'Register', condition: a.condition, movement: status === 'In Movement' ? 'Checked out' : 'Stationary',
      assignedLocation: loc, expectedLocation: loc, expectedReason: status === 'In Movement' ? 'Open check-out' : 'Assigned location', lastKnownLocation: loc, assignedTo: a.department,
      locSource: (tech === 'Barcode' ? 'Manual' : tech) as LocSource, confidence: net === 'Online' ? 96 - (a.id % 5) : net === 'Idle' ? 80 : 40, accuracy: tech === 'GPS' ? '± 5 m' : '± 3 m',
      deviceHealth: !a.device ? 'Good' : net === 'Offline' ? 'Offline' : a.device.battery < 40 ? 'Low Battery' : 'Good', battery: a.device ? a.device.battery : null,
      freshness: ageMin <= 60 ? 'Fresh' : ageMin <= 1440 ? 'Aging' : 'Stale'
    });
  }
  return { assets, tracking };
}
const BUILT: Built = mockOnly(() => build(), { assets: [], tracking: {} });
const TRACKING: Record<string, TrackingInfo> = BUILT.tracking;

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

  readonly assets: TrackedAsset[] = BUILT.assets;

  /**
   * Location-state buckets. Every asset is in exactly one bucket, so
   * Total Assets is computed as their sum and always reconciles.
   */
  readonly buckets = (['Located', 'Last Seen > 24h', 'Not Located', 'In Movement'] as LocStatus[]).map((label) => ({
    label, count: this.assets.filter((x) => x.status === label).length,
    tone: label === 'Located' ? 'green' : label === 'Last Seen > 24h' ? 'amber' : label === 'Not Located' ? 'red' : 'blue'
  }));
  readonly totalAssets = this.buckets.reduce((s, b) => s + b.count, 0);
  readonly totalLabel = this.totalAssets.toLocaleString('en-US');
  /** Assets with a named custodian. */
  readonly underCustody = this.assets.filter((x) => x.custodian !== '—').length;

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

  readonly sites = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'];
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
  selectedId = signal('AST-0012');

  /** Manual location verifications, keyed by asset id (local only). */
  verifications = signal<Record<string, Verification>>({});
  verifying = signal(false);
  verifyLocation = signal('');
  verifyNote = signal('');

  /** Location Freshness Policy – thresholds are configurable per tracking technology / asset type (BE). */
  policies = signal<FreshnessPolicy[]>([
    { key: 'gps', tech: 'GPS', assetType: 'Vehicles / MHE', freshMin: 15, staleMin: 60 },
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
  trackingOff = signal<Record<string, boolean>>({ 'AST-0022': true });

  /** Manual location updates (FE) with reason and audit note, keyed by asset id. */
  manualUpdates = signal<Record<string, ManualUpdate>>({});
  manualOpen = signal(false);
  manualLocation = signal('');
  manualReason = signal('');
  manualNote = signal('');
  readonly manualReasons = ['Tag not reporting', 'Device battery dead', 'Physical audit / cycle count', 'Asset moved without tag', 'Correction of wrong reading', 'Other'];
  readonly manualLocations = ['Riverside Plant › Zone A', 'Riverside Plant › Zone A', 'Riverside Plant › Store', 'Central Warehouse › Store', 'Tech Park Office › Floor 1 › Store', 'Tech Park Office › Floor 1', 'Loading Bay › Parking Bay P2', 'Central Warehouse › Zone B', 'Tech Park Office › Floor 1'];

  /** Locate Asset / Flash LED command state (device command service). */
  ledState = signal<Record<string, LedState>>({});
  private readonly timers: ReturnType<typeof setTimeout>[] = [];

  /** Multi-status example (section 8): independent status dimensions, each owned by its module. */
  readonly multiStatus = [
    { dim: 'Lifecycle', value: 'Active', owner: 'Assets', src: 'LM' },
    { dim: 'Current Location', value: 'Central Warehouse › Zone B', owner: 'Location service', src: 'FD' },
    { dim: 'Assigned Location', value: 'Central Warehouse', owner: 'Assignment', src: 'FE' },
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
