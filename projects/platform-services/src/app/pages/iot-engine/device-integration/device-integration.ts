import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Activity, ArrowRight, ArrowUpDown, BatteryCharging, Bluetooth, Cable, Camera, Cctv, ChevronLeft, ChevronRight, CircleCheck, Cpu, DoorOpen, Download,
  Droplets, EllipsisVertical, Fan, FileText, Flame, Gauge, Layers, Lock, LucideAngularModule, LucideIconData, Pencil, Play, Plus, RadioTower, RefreshCw,
  Router, ScanFace, ScanLine, Search, Settings, Smartphone, SquareParking, Thermometer, TriangleAlert, Truck, UserPlus, Users, WifiOff, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, nextId, num } from '../../../kit';
import { EngineTab, IOT_CRUMBS, SITES, SpsEngineTabs } from '../iot-common';
import {
  ApiDevice, ApiIntegration, ApiIntegrationSummary, ApiKey, ApiLog, ApiMapping, ApiPage, ApiSite, ApiTest, IotStore, rangeParams, when
} from '../iot-store';
import {
  DEVICE_TYPES, DeviceIcon, HEADLINE, INTEGRATIONS, Integration, IntegrationLog, LOGS, MAPPINGS, Mapping, PROTOCOLS, REGISTRY, RegistryDevice, SUPPORTED,
  SYNC_MODES, TRANSFORMS, TYPE_PILL
} from './device-integration.data';

interface IntegrationForm { name: string; deviceType: string; protocol: string; manufacturer: string; devices: number | null; syncMode: string; site: string; }
interface OnboardForm { serial: string; name: string; integration: string; site: string; firmware: string; }
/** GET onboarding/recent: one device */
interface ApiRecentDevice {
  id: string; number: string; deviceId: string; name: string; deviceType: string | null; connectionCode: string | null; siteName: string | null;
  firmwareVersion: string | null; status: string; connectivity: string; registeredVia: string | null; createdAt: string; createdBy: string | null;
}
/** POST data-mappings/{integration}/preview: what one sample payload becomes */
interface ApiMappingPreview {
  deviceKey: string | null; messageId: string | null; timestamp: string | null;
  values: { metric: string; value: unknown; unit: string | null }[];
  device: { id: string; number: string; name: string; status: string } | null;
  warnings: string[];
}
interface SettingsForm { heartbeat: number | null; offlineAfter: number | null; autoRetry: boolean; tls: boolean; logLevel: string; }

const PAGE_SIZE = 6;
const DEVICE_ICONS: Record<DeviceIcon, LucideIconData> = {
  face: ScanFace, ble: Bluetooth, lora: RadioTower, cctv: Cctv, door: DoorOpen, thermo: Thermometer, meter: Gauge, fire: Flame, truck: Truck,
  vibration: Activity, lift: ArrowUpDown, hvac: Fan, water: Droplets, lock: Lock, parking: SquareParking, rfid: ScanLine, ups: BatteryCharging, people: Users
};
const REGISTRY_SIZE = 20;
const LOG_SIZE = 25;
const EXPORT_SIZE = 200;
const STATUS_OF: Record<string, [Integration['status'], Integration['health']]> = {
  Healthy: ['Connected', 'Healthy'], Degraded: ['Degraded', 'Warning'], Down: ['Disconnected', 'Critical'], Inactive: ['Disconnected', 'Critical'], 'No traffic': ['No Data', 'No Data']
};
const TYPE_ICONS: Record<string, DeviceIcon> = {
  'Access / Biometric': 'face', 'Tracking (BLE)': 'ble', 'IoT Gateway': 'lora', Video: 'cctv', 'Physical Access': 'door', Environment: 'thermo', Energy: 'meter',
  Safety: 'fire', 'Tracking (GPS)': 'truck', 'Condition Monitoring': 'vibration', 'Building Systems': 'hvac', 'Tracking (RFID)': 'rfid'
};

function toIntegration(row: ApiIntegration): Integration {
  const [status, health] = STATUS_OF[row.health] ?? STATUS_OF['No traffic'];
  return {
    id: row.id, name: row.name, icon: TYPE_ICONS[row.deviceType ?? ''] ?? 'thermo', deviceType: row.deviceType ?? '—', protocol: row.protocol, status, health,
    devices: row.devices, offline: row.offline, online: row.online, issues: row.devicesWithIssues, manufacturer: row.manufacturer ?? '—', syncMode: row.syncMode ?? '—',
    lastData: when(row.lastMessageAt), site: row.siteName ?? '—', row
  };
}
const toMapping = (m: ApiMapping): Mapping => ({ id: m.id, source: m.sourceField, target: m.platformField, transform: m.transform, options: m.options });

const blankSettings = (): SettingsForm => ({ heartbeat: 60, offlineAfter: 5, autoRetry: true, tls: true, logLevel: 'Info' });

@Component({
  selector: 'sps-iot-device-integration',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs],
  templateUrl: './device-integration.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './device-integration.css']
})
export class DeviceIntegrationPage {
  protected readonly store = inject(IotStore);
  protected readonly api = this.store.api;
  private readonly toast = inject(Toast);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (integration logs, by log time) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly icons = {
    Plus, Search, EllipsisVertical, Pencil, Play, ChevronLeft, ChevronRight, CircleCheck, Smartphone, Camera, Router, Gauge, Cpu, Layers, ArrowRight, X,
    Download, Cable, Settings, FileText, UserPlus, RefreshCw, Activity, Lock
  };
  protected readonly pageIcon = Cpu;
  protected readonly crumbs = [...IOT_CRUMBS, { label: 'Device Integration' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'integration', label: 'Device Integration', icon: Activity },
    { key: 'protocols', label: 'Protocol & Connector', icon: Cable },
    { key: 'registry', label: 'Device Registry', icon: Cpu },
    { key: 'onboarding', label: 'Onboarding', icon: UserPlus },
    { key: 'mapping', label: 'Data Mapping', icon: Layers },
    { key: 'logs', label: 'Integration Logs', icon: RefreshCw },
    { key: 'settings', label: 'Settings', icon: Settings }
  ];
  protected readonly deviceIcons = DEVICE_ICONS;
  protected readonly typePill = TYPE_PILL;
  protected readonly deviceTypes = signal<string[]>(DEVICE_TYPES);
  protected readonly protocols = signal<string[]>(this.api ? [] : PROTOCOLS);
  protected readonly supported = computed(() => (this.api ? this.protocols().filter((p) => p !== 'Other') : SUPPORTED));
  protected readonly syncModes = signal<string[]>(SYNC_MODES);
  protected readonly sites = signal<{ id: string; name: string }[]>(this.api ? [] : SITES.map((s) => ({ id: s, name: s })));
  protected readonly transforms = signal<{ name: string; help: string }[]>(TRANSFORMS.map((t) => ({ name: t, help: '' })));
  protected readonly platformFields = signal<{ field: string; description: string }[]>([]);
  protected readonly connectors = signal<{ key: string; name: string; protocol: string }[]>([]);
  /** Onboarding tab (api mode): recently onboarded devices and those waiting for approval */
  readonly recentOnboarded = signal<ApiRecentDevice[]>([]);
  readonly pendingApproval = signal<ApiRecentDevice[]>([]);
  /** Data Mapping (api mode): connector template to apply, and the sample-payload preview */
  connectorKey = '';
  connectorReplace = true;
  previewText = '';
  readonly previewRows = signal<ApiMappingPreview[] | null>(null);
  protected readonly num = num;

  readonly tab = signal('integration');

  // ===== Integrations table =====
  readonly integrations = signal<Integration[]>(this.api ? [] : INTEGRATIONS.map((i) => ({ ...i })));
  private readonly summary = signal<ApiIntegrationSummary | null>(null);
  readonly search = signal('');
  readonly filter = signal('');
  readonly page = signal(1);
  readonly selectedId = signal('INT-001');
  readonly menuFor = signal<string | null>(null);
  /** Integrations at the header site */
  readonly siteIntegrations = computed(() => (this.api ? this.integrations() : this.siteScope.filter(this.integrations(), (i) => i.site)));

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const f = this.filter();
    return this.siteIntegrations().filter((i) =>
      (!q || `${i.name} ${i.deviceType} ${i.site} ${i.protocol} ${i.manufacturer}`.toLowerCase().includes(q)) &&
      (!f || i.status === f || i.deviceType === f));
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  readonly pageRows = computed(() => this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  readonly showingFrom = computed(() => (this.filtered().length ? (this.page() - 1) * PAGE_SIZE + 1 : 0));
  readonly showingTo = computed(() => Math.min(this.page() * PAGE_SIZE, this.filtered().length));
  readonly selected = computed<Integration | null>(() => this.siteIntegrations().find((i) => i.id === this.selectedId()) ?? this.siteIntegrations()[0] ?? null);

  readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const card = (label: string, value: string | undefined, icon: LucideIconData, suffix?: string): Kpi => ({ label, value: value ?? '—', icon, tone: 'white', ...(suffix && value ? { suffix } : {}) });
      return [
        card('Total Integrations', s ? num(s.totalIntegrations) : undefined, Router), card('Connected Devices', s ? num(s.connectedDevices) : undefined, CircleCheck),
        card('Offline Devices', s ? num(s.offlineDevices) : undefined, WifiOff), card('Devices with Issues', s ? num(s.devicesWithIssues) : undefined, TriangleAlert),
        card('Data Ingestion (24h)', s?.dataIngestion24hDisplay, RefreshCw, 'records'), card('Integration Health', s?.integrationHealthPercent == null ? undefined : `${s.integrationHealthPercent}%`, Activity)
      ];
    }
    const list = this.siteIntegrations();
    const total = list.reduce((s, i) => s + i.devices, 0);
    const offline = list.reduce((s, i) => s + i.offline, 0);
    return [
      { label: 'Total Integrations', value: num(list.length), icon: Router, tone: 'white' },
      { label: 'Connected Devices', value: num(total - offline), icon: CircleCheck, tone: 'white' },
      { label: 'Offline Devices', value: num(offline), icon: WifiOff, tone: 'white' },
      { label: 'Devices with Issues', value: num(list.reduce((s, i) => s + i.issues, 0)), icon: TriangleAlert, tone: 'white' },
      { label: 'Data Ingestion (24h)', value: HEADLINE.ingestion, suffix: HEADLINE.ingestionUnit, icon: RefreshCw, tone: 'white' },
      { label: 'Integration Health', value: HEADLINE.health, icon: Activity, tone: 'white' }
    ];
  });

  // Add / edit drawer
  readonly drawerOpen = signal(false);
  readonly editingId = signal<string | null>(null);
  readonly submitted = signal(false);
  form: IntegrationForm = this.blankForm();
  readonly testing = signal(false);
  /** api: what Test Connection found, and the key of a new integration (shown once) */
  readonly tested = signal<{ id: string; result: ApiTest } | null>(null);
  readonly newKey = signal<ApiKey | null>(null);
  /** api: asked before it is done */
  readonly confirming = signal<{ kind: 'delete' | 'key' | 'device'; id: string; name: string } | null>(null);

  // ===== Other tabs =====
  readonly protocolRows = computed(() =>
    (this.api ? this.protocols() : PROTOCOLS).map((p) => {
      const using = this.siteIntegrations().filter((i) => i.protocol === p);
      return { protocol: p, integrations: using.length, devices: using.reduce((s, i) => s + i.devices, 0), connected: using.every((i) => i.status !== 'Disconnected') };
    }).filter((r) => r.integrations > 0));

  readonly registry = signal<RegistryDevice[]>(this.api ? [] : REGISTRY.map((d) => ({ ...d })));
  readonly regSearch = signal('');
  readonly regPage = signal(1);
  readonly regTotal = signal(0);
  readonly regPages = signal(1);
  readonly regRows = computed(() => {
    if (this.api) return this.registry();
    const q = this.regSearch().trim().toLowerCase();
    return this.siteScope.filter(this.registry(), (d) => d.site).filter((d) => !q || `${d.id} ${d.name} ${d.integration} ${d.site}`.toLowerCase().includes(q));
  });

  onboard: OnboardForm = this.blankOnboard();
  readonly onboardSubmitted = signal(false);
  readonly onboarded = signal('');
  /** api: integrations that take devices */
  readonly onboardChoices = computed(() => this.integrations().filter((i) => !i.row || i.row.status === 'Active').map((i) => ({ value: i.row?.id ?? i.name, name: i.name })));

  /** api: the integration whose mapping is shown */
  readonly mappingFor = signal('');
  mappings: Mapping[] = this.api ? [] : MAPPINGS.map((m) => ({ ...m }));
  private savedMappings: Mapping[] = this.mappings.map((m) => ({ ...m }));

  readonly logs = signal<IntegrationLog[]>(this.api ? [] : LOGS.map((l) => ({ ...l })));
  readonly logPage = signal(1);
  readonly logTotal = signal(0);
  readonly logPages = signal(1);
  readonly logLevel = signal('');
  readonly logRows = computed(() => (this.api ? this.logs() : this.logs().filter((l) => (!this.logLevel() || l.level === this.logLevel()) && this.dateScope.matches(l.time))));

  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  constructor() {
    if (this.api) {
      this.load();
      this.store.read<{ protocols: string[]; syncModes: string[] }>('options', 'connections/options', (o) => { this.protocols.set(o.protocols); this.syncModes.set(o.syncModes); });
      this.store.read<{ sites: ApiSite[]; deviceTypes: string[]; defaults: { defaultSiteId: string | null } }>('places', 'onboarding/options', (o) => {
        this.sites.set(o.sites.map((s) => ({ id: s.id, name: s.name })));
        this.deviceTypes.set([...new Set([...DEVICE_TYPES, ...o.deviceTypes])]);
      });
      this.store.read<{ platformFields: { field: string; description: string }[]; transforms: { transform: string; description: string }[]; connectors?: { key: string; name: string; protocol: string }[] }>('fields', 'data-mappings/options', (o) => {
        this.platformFields.set(o.platformFields);
        this.connectors.set(o.connectors ?? []);
        this.transforms.set(o.transforms.map((t) => ({ name: t.transform, help: t.description })));
      });
      this.readSettings();
      effect(() => {
        const [tab, search, page] = [this.tab(), this.regSearch().trim(), this.regPage()];
        if (tab === 'registry') untracked(() => this.readRegistry(search, page));
      });
      effect(() => {
        if (this.tab() === 'onboarding') untracked(() => this.readRecent());
      });
      effect(() => {
        const [tab, level, page, range] = [this.tab(), this.logLevel(), this.logPage(), rangeParams(this.dateScope)];
        if (tab === 'logs') untracked(() => this.readLogs(level, page, range));
      });
      effect(() => {
        this.dateScope.value();
        untracked(() => this.logPage.set(1));
      });
    }
    // A new header site starts the table on page 1
    effect(() => {
      this.siteScope.selected();
      untracked(() => this.page.set(1));
    });
  }

  // ----- api: reading -----
  none(key: string, text: string): string {
    return this.api ? this.store.emptyText(key, text) : text;
  }

  load(): void {
    this.store.read<{ detail: ApiIntegrationSummary }>('summary', 'integration/summary', (s) => this.summary.set(s.detail));
    this.store.read<ApiIntegration[]>('integrations', 'integrations', (rows) => {
      this.integrations.set(rows.map(toIntegration));
      this.goPage(this.page());
      if (!rows.some((r) => r.id === this.mappingFor())) this.pickMapping(rows[0]?.id ?? '');
    });
  }

  private readRegistry(search = this.regSearch().trim(), page = this.regPage()): void {
    this.store.read<ApiPage<ApiDevice>>('registry', 'devices/registry', (r) => {
      this.regTotal.set(r.total);
      this.regPages.set(Math.max(1, r.pages));
      if (page > 1 && !r.items.length) { this.regPage.set(Math.max(1, r.pages)); return; }
      this.registry.set(r.items.map((d) => ({
        key: d.id, id: d.deviceId, name: d.name, integration: d.integration ?? '—', site: d.siteName ?? '—', firmware: d.firmwareVersion ?? '—',
        lastSeen: d.lastSeenAt ? when(d.lastSeenAt) : 'Never', online: d.status === 'Active' && d.connectivity === 'Online', state: d.status === 'Active' ? d.connectivity : d.status
      })));
    }, { page, pageSize: REGISTRY_SIZE, ...(search ? { search } : {}) });
  }

  private readRecent(): void {
    this.store.read<{ recent: ApiRecentDevice[]; pendingApproval: ApiRecentDevice[] }>('recent', 'onboarding/recent', (r) => {
      this.recentOnboarded.set(r.recent);
      this.pendingApproval.set(r.pendingApproval);
    }, { limit: 10 });
  }

  protected readonly when = when;

  approveRecent(d: ApiRecentDevice): void {
    this.store.save(this.store.post(`devices/${d.id}/approve`), () => this.toast.show(`${d.name} approved`), () => { this.load(); this.readRecent(); });
  }

  private toLog(l: ApiLog): IntegrationLog {
    const name = this.integrations().find((i) => i.id === l.connectionId)?.name ?? l.connectionCode ?? '—';
    return { time: when(l.at), integration: name, level: l.level as IntegrationLog['level'], message: l.message, detail: l.detail ?? '' };
  }

  private readLogs(level = this.logLevel(), page = this.logPage(), range = rangeParams(this.dateScope)): void {
    this.store.read<ApiPage<ApiLog>>('logs', 'integration-logs', (r) => {
      this.logs.set(r.items.map((l) => this.toLog(l)));
      this.logTotal.set(r.total);
      this.logPages.set(Math.max(1, r.pages));
    }, { page, pageSize: LOG_SIZE, ...(level ? { level } : {}), ...range });
  }

  setLogLevel(v: string): void {
    this.logLevel.set(v);
    this.logPage.set(1);
  }

  setRegSearch(v: string): void {
    this.regSearch.set(v);
    this.regPage.set(1);
  }

  pickMapping(id: string): void {
    this.mappingFor.set(id);
    this.mappings = [];
    this.savedMappings = [];
    this.mappingSubmitted.set(false);
    if (id) this.store.read<{ mappings: ApiMapping[] }>('mapping', `data-mappings/${id}`, (m) => { this.savedMappings = m.mappings.map(toMapping); this.cancelMappings(); });
  }

  private readSettings(): void {
    this.store.read<{ heartbeatSeconds: number; missedHeartbeats: number; autoRetry: boolean; requireTls: boolean; logLevel: string }>('settings', 'settings', (s) => {
      this.savedSettings = { heartbeat: s.heartbeatSeconds, offlineAfter: s.missedHeartbeats, autoRetry: s.autoRetry, tls: s.requireTls, logLevel: s.logLevel };
      this.cancelSettings();
    });
  }

  /** The confirmed action */
  confirm(): void {
    const c = this.confirming();
    if (!c) return;
    this.confirming.set(null);
    if (c.kind === 'key') {
      this.store.save(this.store.post<ApiKey>(`connections/${c.id}/rotate-key`), (k) => this.newKey.set(k));
      return;
    }
    const path = c.kind === 'device' ? `devices/${c.id}` : `connections/${c.id}`;
    this.store.save(this.store.remove(path), () => this.toast.show(`${c.name} removed`), () => { this.load(); if (c.kind === 'device') this.readRegistry(); });
  }

  askKey(i: Integration): void {
    this.menuFor.set(null);
    this.confirming.set({ kind: 'key', id: i.id, name: i.name });
  }

  askRemoveDevice(d: RegistryDevice): void {
    this.confirming.set({ kind: 'device', id: d.key!, name: d.name });
  }

  approve(d: RegistryDevice): void {
    this.store.save(this.store.post(`devices/${d.key}/approve`), () => this.toast.show(`${d.name} approved`), () => { this.load(); this.readRegistry(); });
  }

  copyKey(key: string): void {
    void navigator.clipboard?.writeText(key).then(() => this.toast.show('Key copied'), () => this.toast.show('Copying was blocked – select the key and copy it'));
  }

  // ----- table -----
  setSearch(v: string): void {
    this.search.set(v);
    this.page.set(1);
  }

  setFilter(v: string): void {
    this.filter.set(v);
    this.page.set(1);
  }

  goPage(p: number): void {
    this.page.set(Math.min(this.pageCount(), Math.max(1, p)));
  }

  select(i: Integration): void {
    this.selectedId.set(i.id);
  }

  /** Clicking a supported protocol chip filters the table by it */
  filterProtocol(p: string): void {
    this.setSearch(p.split(/[ /(]/)[0]);
  }

  // ----- add / edit -----
  private blankForm(): IntegrationForm {
    return { name: '', deviceType: '', protocol: '', manufacturer: '', devices: null, syncMode: SYNC_MODES[0], site: this.api ? '' : SITES[0] };
  }

  openAdd(): void {
    this.form = this.blankForm();
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  openEdit(i: Integration | null): void {
    if (!i) return;
    this.menuFor.set(null);
    this.form = { name: i.name, deviceType: i.deviceType, protocol: i.protocol, manufacturer: i.manufacturer, devices: i.devices, syncMode: i.syncMode, site: i.site };
    if (i.row) Object.assign(this.form, { deviceType: i.row.deviceType ?? '', manufacturer: i.row.manufacturer ?? '', devices: i.row.plannedDevices, syncMode: i.row.syncMode ?? '', site: i.row.siteId ?? '' });
    this.editingId.set(i.id);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  get formInvalid(): boolean {
    const f = this.form;
    return !f.name.trim() || !f.deviceType || !f.protocol || this.devicesInvalid;
  }

  /** api: the number of devices planned, which may be left out */
  get devicesInvalid(): boolean {
    const n = this.form.devices;
    return this.api && (n === null || n === undefined) ? false : !n || n < 1;
  }

  save(): void {
    this.submitted.set(true);
    if (this.formInvalid) return;
    const f = this.form;
    const id = this.editingId();
    if (this.api) {
      const row = this.integrations().find((i) => i.id === id)?.row;
      const body = {
        name: f.name.trim(), protocol: f.protocol, defaultDeviceType: f.deviceType, manufacturer: f.manufacturer.trim(), plannedDevices: f.devices, syncMode: f.syncMode || null,
        site: f.site, description: row?.description ?? null
      };
      const done = (text: string) => { this.drawerOpen.set(false); this.toast.show(`${text}: ${body.name}`); this.load(); };
      if (id) this.store.save(this.store.put(`connections/${id}`, body), () => done('Integration updated'));
      else this.store.save(this.store.post<ApiKey>('connections', body), (k) => { this.selectedId.set(k.connection.id); this.newKey.set(k); done('Integration added'); });
      return;
    }
    if (id) {
      this.integrations.update((list) => list.map((i) => (i.id === id
        ? { ...i, name: f.name.trim(), deviceType: f.deviceType, protocol: f.protocol, manufacturer: f.manufacturer.trim() || '—', devices: f.devices ?? 0, offline: Math.min(i.offline, f.devices ?? 0), syncMode: f.syncMode, site: f.site }
        : i)));
      this.toast.show(`Integration updated: ${f.name.trim()}`);
    } else {
      const newId = nextId(this.integrations().map((i) => i.id), 'INT-', 3);
      const icon: DeviceIcon = f.protocol.includes('BLE') ? 'ble' : f.protocol.includes('LoRa') ? 'lora' : f.protocol.includes('ONVIF') ? 'cctv' : 'thermo';
      this.integrations.update((list) => [{
        id: newId, name: f.name.trim(), icon, deviceType: f.deviceType, protocol: f.protocol, status: 'Connected', devices: f.devices ?? 0, offline: 0, issues: 0,
        manufacturer: f.manufacturer.trim() || '—', syncMode: f.syncMode, lastData: '—', health: 'Healthy', site: f.site
      }, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.toast.show(`Integration added: ${f.name.trim()}`);
    }
    this.drawerOpen.set(false);
  }

  cancel(): void {
    this.form = this.blankForm();
    this.submitted.set(false);
    this.drawerOpen.set(false);
  }

  remove(i: Integration): void {
    this.menuFor.set(null);
    if (this.api) { this.confirming.set({ kind: 'delete', id: i.id, name: i.name }); return; }
    this.integrations.update((list) => list.filter((x) => x.id !== i.id));
    if (this.selectedId() === i.id) this.selectedId.set(this.integrations()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${i.name} removed`);
  }

  toggleEnabled(i: Integration): void {
    this.menuFor.set(null);
    if (i.row) {
      const on = i.row.status !== 'Active';
      this.store.save(this.store.post(`connections/${i.id}/status`, { status: on ? 'Active' : 'Inactive' }), () => this.toast.show(`${i.name} ${on ? 'enabled' : 'disabled'}`), () => this.load());
      return;
    }
    const next: Integration['status'] = i.status === 'Disconnected' ? 'Connected' : 'Disconnected';
    this.integrations.update((list) => list.map((x) => (x.id === i.id ? { ...x, status: next, health: next === 'Disconnected' ? 'Critical' : 'Healthy' } : x)));
    this.toast.show(`${i.name} ${next === 'Disconnected' ? 'disabled' : 'enabled'}`);
  }

  testConnection(i: Integration | null): void {
    if (!i) return;
    this.menuFor.set(null);
    if (this.api) {
      this.selectedId.set(i.id);
      this.store.save(this.store.post<ApiTest>(`connections/${i.id}/test`), (result) => { this.tested.set({ id: i.id, result }); this.toast.show(result.message); });
      return;
    }
    this.testing.set(true);
    setTimeout(() => {
      this.testing.set(false);
      if (i.status === 'Disconnected') {
        this.toast.show(`Connection test failed: ${i.name} is disabled`);
        return;
      }
      const latency = 40 + Math.round(Math.random() * 120);
      this.logs.update((list) => [{ time: '01 Dec 2026 ' + new Date().toTimeString().slice(0, 5), integration: i.name, level: 'Info', message: `Connection test OK (${i.protocol}, ${latency} ms)` }, ...list]);
      this.toast.show(`Connection to ${i.name} successful – ${i.protocol}, ${latency} ms`);
    }, 700);
  }

  exportTable(): void {
    downloadCsv('iot-integrations', ['ID', 'Integration', 'Device Type', 'Protocol', 'Status', 'Devices', 'Offline', 'Issues', 'Manufacturer', 'Site'],
      this.filtered().map((i) => [i.id, i.name, i.deviceType, i.protocol, i.status, i.devices, i.offline, i.issues, i.manufacturer, i.site]));
  }

  // ----- registry / onboarding -----
  private blankOnboard(): OnboardForm {
    return { serial: '', name: '', integration: '', site: this.api ? '' : SITES[0], firmware: '' };
  }

  submitOnboard(): void {
    this.onboardSubmitted.set(true);
    const f = this.onboard;
    if (!f.serial.trim() || !f.name.trim() || !f.integration) return;
    if (this.api) {
      const body = { deviceId: f.serial.trim(), deviceName: f.name.trim(), integration: f.integration, site: f.site || null, firmwareVersion: f.firmware.trim() || null };
      this.store.save(this.store.post<{ sendData: { path: string; header: string }; nextSteps: string }>('onboarding', body), (r) => {
        this.toast.show(`${body.deviceName} onboarded`);
        this.onboarded.set(`${body.deviceName}: ${r.nextSteps} It sends to ${r.sendData.path} with its integration's key in the ${r.sendData.header} header.`);
        this.resetOnboard();
        this.load();
        this.readRecent();
      });
      return;
    }
    this.registry.update((list) => [{ id: f.serial.trim().toUpperCase(), name: f.name.trim(), integration: f.integration, site: f.site, firmware: f.firmware.trim() || '—', lastSeen: 'Pending first message', online: false }, ...list]);
    this.integrations.update((list) => list.map((i) => (i.name === f.integration ? { ...i, devices: i.devices + 1, offline: i.offline + 1 } : i)));
    this.toast.show(`${f.name.trim()} onboarded to ${f.integration}`);
    this.resetOnboard();
  }

  resetOnboard(): void {
    this.onboard = this.blankOnboard();
    this.onboardSubmitted.set(false);
  }

  // ----- mapping -----
  addMapping(): void {
    this.mappings = [...this.mappings, { source: '', target: '', transform: 'None' }];
  }

  removeMapping(i: number): void {
    this.mappings = this.mappings.filter((_, k) => k !== i);
  }

  get mappingInvalid(): boolean {
    return this.mappings.some((m) => !m.source.trim() || !m.target.trim());
  }

  readonly mappingSubmitted = signal(false);

  saveMappings(): void {
    this.mappingSubmitted.set(true);
    if (this.mappingInvalid) return;
    if (this.api) {
      const mappings = this.mappings.map((m) => ({ ...(m.id ? { id: m.id } : {}), sourceField: m.source.trim(), platformField: m.target.trim(), transform: m.transform, options: m.options ?? null }));
      this.store.save(this.store.put<{ mappings: ApiMapping[] }>(`data-mappings/${this.mappingFor()}`, { mappings }), (r) => {
        this.savedMappings = r.mappings.map(toMapping);
        this.cancelMappings();
        this.toast.show(`${r.mappings.length} field mappings saved`);
      });
      return;
    }
    this.savedMappings = this.mappings.map((m) => ({ ...m }));
    this.mappingSubmitted.set(false);
    this.toast.show(`${this.mappings.length} field mappings saved`);
  }

  /** Replaces (or, with "keep my rows", adds to) the mapping with a connector's template; saved straight away */
  applyConnector(): void {
    const [id, key] = [this.mappingFor(), this.connectorKey];
    if (!this.api || !id || !key) return;
    const name = this.connectors().find((c) => c.key === key)?.name ?? key;
    this.store.save(this.store.post<{ mappings: ApiMapping[] }>(`data-mappings/${id}/apply-connector/${encodeURIComponent(key)}?replace=${this.connectorReplace}`), (r) => {
      this.savedMappings = r.mappings.map(toMapping);
      this.cancelMappings();
      this.previewRows.set(null);
      this.toast.show(`${name} mapping applied – ${r.mappings.length} fields`);
    });
  }

  /** What the sample payload becomes with the rows on screen (saved or not) */
  previewMapping(): void {
    const id = this.mappingFor();
    if (!this.api || !id) return;
    let payload: unknown;
    try { payload = JSON.parse(this.previewText); } catch { this.toast.show('The sample payload is not valid JSON'); return; }
    this.mappingSubmitted.set(true);
    if (this.mappingInvalid) return;
    const mappings = this.mappings.map((m) => ({ ...(m.id ? { id: m.id } : {}), sourceField: m.source.trim(), platformField: m.target.trim(), transform: m.transform, options: m.options ?? null }));
    this.store.save(this.store.post<ApiMappingPreview[]>(`data-mappings/${id}/preview`, { payload, mappings: mappings.length ? mappings : null }), (rows) => this.previewRows.set(rows));
  }

  previewValue(v: unknown): string {
    return v === null || v === undefined ? '—' : typeof v === 'object' ? JSON.stringify(v) : String(v);
  }

  cancelMappings(): void {
    this.mappings = this.savedMappings.map((m) => ({ ...m }));
    this.mappingSubmitted.set(false);
  }

  exportLogs(): void {
    if (this.api) {
      const level = this.logLevel();
      this.store.read<ApiPage<ApiLog>>('log-export', 'integration-logs', (r) => {
        this.saveLogs(r.items.map((l) => this.toLog(l)));
        if (r.total > r.items.length) this.toast.show(`The latest ${r.items.length} of ${num(r.total)} entries were exported`);
      }, { page: 1, pageSize: EXPORT_SIZE, ...(level ? { level } : {}), ...rangeParams(this.dateScope) });
      return;
    }
    this.saveLogs(this.logRows());
  }

  private saveLogs(rows: IntegrationLog[]): void {
    downloadCsv('integration-logs', ['Time', 'Integration', 'Level', 'Message'], rows.map((l) => [l.time, l.integration, l.level, l.message]));
  }

  // ----- settings -----
  saveSettings(): void {
    this.settingsSubmitted.set(true);
    const s = this.settings;
    if (!s.heartbeat || s.heartbeat < 1 || !s.offlineAfter || s.offlineAfter < 1) return;
    if (this.api) {
      const body = { heartbeatSeconds: s.heartbeat, missedHeartbeats: s.offlineAfter, autoRetry: s.autoRetry, requireTls: s.tls, logLevel: s.logLevel };
      this.store.save(this.store.put('settings', body), () => { this.savedSettings = { ...s }; this.settingsSubmitted.set(false); this.toast.show('Device integration settings saved'); });
      return;
    }
    this.savedSettings = { ...s };
    this.toast.show('Device integration settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
