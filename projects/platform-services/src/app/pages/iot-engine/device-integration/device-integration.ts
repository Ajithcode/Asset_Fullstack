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
  DEVICE_TYPES, DeviceIcon, HEADLINE, INTEGRATIONS, Integration, IntegrationLog, LOGS, MAPPINGS, Mapping, PROTOCOLS, REGISTRY, RegistryDevice, SUPPORTED,
  SYNC_MODES, TRANSFORMS, TYPE_PILL
} from './device-integration.data';

interface IntegrationForm { name: string; deviceType: string; protocol: string; manufacturer: string; devices: number | null; syncMode: string; site: string; }
interface OnboardForm { serial: string; name: string; integration: string; site: string; firmware: string; }
interface SettingsForm { heartbeat: number | null; offlineAfter: number | null; autoRetry: boolean; tls: boolean; logLevel: string; }

const PAGE_SIZE = 6;
const DEVICE_ICONS: Record<DeviceIcon, LucideIconData> = {
  face: ScanFace, ble: Bluetooth, lora: RadioTower, cctv: Cctv, door: DoorOpen, thermo: Thermometer, meter: Gauge, fire: Flame, truck: Truck,
  vibration: Activity, lift: ArrowUpDown, hvac: Fan, water: Droplets, lock: Lock, parking: SquareParking, rfid: ScanLine, ups: BatteryCharging, people: Users
};
const blankSettings = (): SettingsForm => ({ heartbeat: 60, offlineAfter: 5, autoRetry: true, tls: true, logLevel: 'Info' });

@Component({
  selector: 'sps-iot-device-integration',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs],
  templateUrl: './device-integration.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './device-integration.css']
})
export class DeviceIntegrationPage {
  private readonly toast = inject(Toast);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (integration logs, by log time) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly icons = {
    Plus, Search, EllipsisVertical, Pencil, Play, ChevronLeft, ChevronRight, CircleCheck, Smartphone, Camera, Router, Gauge, Cpu, Layers, ArrowRight, X,
    Download, Cable, Settings, FileText, UserPlus, RefreshCw, Activity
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
  protected readonly deviceTypes = DEVICE_TYPES;
  protected readonly protocols = PROTOCOLS;
  protected readonly supported = SUPPORTED;
  protected readonly syncModes = SYNC_MODES;
  protected readonly sites = SITES;
  protected readonly transforms = TRANSFORMS;
  protected readonly num = num;

  readonly tab = signal('integration');

  // ===== Integrations table =====
  readonly integrations = signal<Integration[]>(INTEGRATIONS.map((i) => ({ ...i })));
  readonly search = signal('');
  readonly filter = signal('');
  readonly page = signal(1);
  readonly selectedId = signal('INT-001');
  readonly menuFor = signal<string | null>(null);
  /** Integrations at the header site */
  readonly siteIntegrations = computed(() => this.siteScope.filter(this.integrations(), (i) => i.site));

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

  // ===== Other tabs =====
  readonly protocolRows = computed(() =>
    PROTOCOLS.map((p) => {
      const using = this.siteIntegrations().filter((i) => i.protocol === p);
      return { protocol: p, integrations: using.length, devices: using.reduce((s, i) => s + i.devices, 0), connected: using.every((i) => i.status !== 'Disconnected') };
    }).filter((r) => r.integrations > 0));

  readonly registry = signal<RegistryDevice[]>(REGISTRY.map((d) => ({ ...d })));
  readonly regSearch = signal('');
  readonly regRows = computed(() => {
    const q = this.regSearch().trim().toLowerCase();
    return this.siteScope.filter(this.registry(), (d) => d.site).filter((d) => !q || `${d.id} ${d.name} ${d.integration} ${d.site}`.toLowerCase().includes(q));
  });

  onboard: OnboardForm = this.blankOnboard();
  readonly onboardSubmitted = signal(false);

  mappings: Mapping[] = MAPPINGS.map((m) => ({ ...m }));
  private savedMappings: Mapping[] = MAPPINGS.map((m) => ({ ...m }));

  readonly logs = signal<IntegrationLog[]>(LOGS.map((l) => ({ ...l })));
  readonly logLevel = signal('');
  readonly logRows = computed(() => this.logs().filter((l) => (!this.logLevel() || l.level === this.logLevel()) && this.dateScope.matches(l.time)));

  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  constructor() {
    // A new header site starts the table on page 1
    effect(() => {
      this.siteScope.selected();
      untracked(() => this.page.set(1));
    });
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
    return { name: '', deviceType: '', protocol: '', manufacturer: '', devices: null, syncMode: SYNC_MODES[0], site: SITES[0] };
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
    this.editingId.set(i.id);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  get formInvalid(): boolean {
    const f = this.form;
    return !f.name.trim() || !f.deviceType || !f.protocol || !f.devices || f.devices < 1;
  }

  save(): void {
    this.submitted.set(true);
    if (this.formInvalid) return;
    const f = this.form;
    const id = this.editingId();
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
    this.integrations.update((list) => list.filter((x) => x.id !== i.id));
    if (this.selectedId() === i.id) this.selectedId.set(this.integrations()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${i.name} removed`);
  }

  toggleEnabled(i: Integration): void {
    this.menuFor.set(null);
    const next: Integration['status'] = i.status === 'Disconnected' ? 'Connected' : 'Disconnected';
    this.integrations.update((list) => list.map((x) => (x.id === i.id ? { ...x, status: next, health: next === 'Disconnected' ? 'Critical' : 'Healthy' } : x)));
    this.toast.show(`${i.name} ${next === 'Disconnected' ? 'disabled' : 'enabled'}`);
  }

  testConnection(i: Integration | null): void {
    if (!i) return;
    this.menuFor.set(null);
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
    return { serial: '', name: '', integration: '', site: SITES[0], firmware: '' };
  }

  submitOnboard(): void {
    this.onboardSubmitted.set(true);
    const f = this.onboard;
    if (!f.serial.trim() || !f.name.trim() || !f.integration) return;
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
    this.savedMappings = this.mappings.map((m) => ({ ...m }));
    this.mappingSubmitted.set(false);
    this.toast.show(`${this.mappings.length} field mappings saved`);
  }

  cancelMappings(): void {
    this.mappings = this.savedMappings.map((m) => ({ ...m }));
    this.mappingSubmitted.set(false);
  }

  exportLogs(): void {
    downloadCsv('integration-logs', ['Time', 'Integration', 'Level', 'Message'], this.logRows().map((l) => [l.time, l.integration, l.level, l.message]));
  }

  // ----- settings -----
  saveSettings(): void {
    this.settingsSubmitted.set(true);
    const s = this.settings;
    if (!s.heartbeat || s.heartbeat < 1 || !s.offlineAfter || s.offlineAfter < 1) return;
    this.savedSettings = { ...s };
    this.toast.show('Device integration settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
