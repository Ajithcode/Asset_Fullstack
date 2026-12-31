import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  Activity, ArrowLeft, ArrowLeftRight, ArrowRight, CalendarDays, CircleCheck, Database, EllipsisVertical, Layers, LucideAngularModule, Network, Pencil,
  Play, Plus, RefreshCw, Settings, TriangleAlert, Waypoints, Workflow, X
} from 'lucide-angular';
import { DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, num, sumBy } from '../../../kit';
import { rangeParams } from '../../iot-engine/iot-store';
import { IeJobSetup } from '../ie-job-setup';
import { ErpPostings } from './erp-postings';
import { ApiMapping, ApiPage, ApiRunRow, ApiSystemSync, IntegrationApi, logoOf, percent, runTone, syncText, timeZone, transformLabel, when } from '../integration-api';
import { IeLogo, IeSectionKey, IeTabs, hms, ieCrumbs, randomInt, stampNow, stampValue } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  ApiErpRow, ApiFlowRow, CONNECTIONS, CONNECTION_TYPES, DATA_OBJECTS, DIRECTIONS, Direction, ERP_FLOWS, ERP_JOBS, ERP_MAPPINGS, ErpConnection, ErpFlow, ErpJob, ErpMapping,
  ErpVendor, HEADLINE, NEXT_SCHEDULED_SYNC, OPEN_ISSUES, TRANSFORMATIONS, VENDORS
} from './erp-integration.data';

interface ErpForm { vendor: string; name: string; connectionType: string; endpoint: string }
interface FlowForm { name: string; direction: Direction; dataObject: string; vendor: string; schedule: string }

const EMPTY_ERP: ErpForm = { vendor: 'SAP', name: '', connectionType: CONNECTION_TYPES[0], endpoint: 'https://' };
const EMPTY_FLOW: FlowForm = { name: '', direction: 'Outbound', dataObject: DATA_OBJECTS[0], vendor: 'SAP', schedule: 'Hourly' };

interface Overview {
  connections: number; connected: number; disconnected: number; notTested: number; activeFlows: number; syncJobs24Hours: number; nextScheduledSync: string | null; lastSync: string | null;
  openIssues: number; issues: string[]; flowsNeedingSetup: number;
  health: { syncSuccessRate: number | null; succeededRuns: number; partialRuns: number; failedRuns: number; records30Days: number; failedRecords30Days: number };
}
interface ErpOptions { vendors: string[]; connectionTypes: string[]; pushOnlyTypes: string[]; defaultConnectionType: Record<string, string> }
interface FlowOptions { directions: string[]; dataObjects: string[]; schedules: string[]; erps: { id: string; name: string }[] }

@Component({
  selector: 'sps-integration-erp-integration',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, IeTabs, IeSection, IeLogo, IeJobSetup, ErpPostings],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './erp-integration.css'],
  templateUrl: './erp-integration.html',
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class ErpIntegrationPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);
  private readonly dateScope = inject(DateScopeService);
  protected readonly live = inject(IntegrationApi);
  protected readonly api = this.live.api;

  protected readonly crumbs = ieCrumbs('ERP Integration');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    Database, Plus, EllipsisVertical, Network, Settings, Layers, ArrowLeftRight, ArrowRight, ArrowLeft, Workflow, Waypoints, Pencil, CalendarDays,
    Activity, CircleCheck, Play, X, RefreshCw
  };
  protected readonly num = num;
  protected readonly hms = hms;
  protected readonly vendors = VENDORS;
  protected readonly erpOptions = signal<ErpOptions>({ vendors: [], connectionTypes: this.api ? [] : CONNECTION_TYPES, pushOnlyTypes: [], defaultConnectionType: {} });
  protected readonly flowOptions = signal<FlowOptions>({ directions: DIRECTIONS, dataObjects: this.api ? [] : DATA_OBJECTS, schedules: [], erps: [] });
  protected readonly overview = signal<Overview | null>(null);
  protected readonly runTone = runTone;
  protected readonly directions = DIRECTIONS;
  protected readonly transformations = TRANSFORMATIONS;
  protected readonly nextSync = computed(() => (this.api ? when(this.overview()?.nextScheduledSync) : NEXT_SCHEDULED_SYNC));
  protected readonly openIssues = computed(() => (this.api ? this.overview()?.openIssues ?? 0 : OPEN_ISSUES));

  protected readonly connections = signal<ErpConnection[]>(CONNECTIONS.map((c) => ({ ...c })));
  protected readonly flows = signal<ErpFlow[]>(this.api ? [] : ERP_FLOWS.map((f) => ({ ...f })));
  protected readonly mappings = signal<ErpMapping[]>(this.api ? [] : ERP_MAPPINGS.map((m) => ({ ...m })));
  /** The flow whose mapping is shown, and the one being set up (api mode) */
  protected readonly mapFlow = signal('');
  protected readonly setupFor = signal<string | null>(null);
  /** The ERP a second click removes */
  protected readonly confirmRemove = signal<string | null>(null);
  protected readonly jobs = signal<ErpJob[]>(ERP_JOBS.map((j) => ({ ...j })));
  protected readonly selectedErp = signal(this.api ? '' : 'ERP-01');
  protected readonly checkedFlows = signal<Set<string>>(new Set());
  protected readonly menuFor = signal<string | null>(null);
  protected runFlowId = this.api ? '' : ERP_FLOWS[0].id;

  constructor() {
    effect(() => { if (!this.section()) untracked(() => { this.refresh(false); this.readOptions(); }); });
    effect(() => { if (!this.section()) { this.dateScope.range(); untracked(() => this.readRuns()); } });
    effect(() => { const id = this.mapFlow(); if (!this.section()) untracked(() => this.readMapping(id)); });
  }

  /** Reads everything a sync, a new flow or a changed connection touches */
  protected refresh(all = true): void {
    this.live.read<ApiErpRow[]>('erp-connections', 'erp/connections', (rows) => {
      this.connections.set(rows.map((r) => ({
        id: r.id, vendor: logoOf(r.vendor, r.vendor) as ErpVendor, name: r.systemName, connectionType: r.connectionType, endpoint: r.endpointUrl ?? '', connected: r.status !== 'Inactive',
        lastSync: when(r.lastSyncAt), row: r
      })));
      if (!rows.some((r) => r.id === this.selectedErp())) this.selectedErp.set(rows[0]?.id ?? '');
    });
    this.live.read<ApiPage<ApiFlowRow>>('erp-flows', 'erp/flows', ({ items: rows }) => {
      this.flows.set(rows.map((r) => ({ id: r.id, name: r.flowName, direction: r.direction, dataObject: r.dataObject, vendor: logoOf(r.erpVendor, r.erpName) as ErpVendor, active: r.status !== 'Disabled', row: r })));
      const has = (id: string) => rows.some((r) => r.id === id);
      if (!has(this.runFlowId)) this.runFlowId = rows[0]?.id ?? '';
      if (!has(this.mapFlow())) this.mapFlow.set(rows[0]?.id ?? '');
      this.checkedFlows.update((ids) => new Set([...ids].filter(has)));
    }, { pageSize: 200 });
    this.live.read<Overview>('erp-overview', 'erp/overview', (o) => this.overview.set(o));
    if (all) { this.readRuns(); this.readMapping(this.mapFlow()); this.readOptions(); }
  }

  private readOptions(): void {
    this.live.read<ErpOptions>('erp-options', 'erp/connections/options', (o) => this.erpOptions.set(o));
    this.live.read<FlowOptions>('erp-flow-options', 'erp/flows/options', (o) => this.flowOptions.set(o));
  }

  private readRuns(): void {
    this.live.read<ApiRunRow[]>('erp-runs', 'erp/sync-jobs', (rows) => this.jobs.set(rows.map((r) => ({
      name: r.jobName, type: r.type as ErpJob['type'], start: when(r.startTime), seconds: r.durationSeconds ?? 0, records: r.records, success: r.status === 'Success', status: r.status, message: r.message
    }))), { ...rangeParams(this.dateScope), limit: 20 });
  }

  private readMapping(flowId: string): void {
    if (!flowId) { this.mappings.set(this.api ? [] : this.mappings()); return; }
    this.live.read<ApiMapping>('erp-mapping', 'erp/data-mapping', (v) => this.mappings.set(v.rows.map((r) => ({
      field: r.asset360Label ?? r.asset360Field ?? '–', erpField: r.externalField ?? '–', transformation: transformLabel(r.transform) + (r.value ? ` (${r.value})` : '')
    }))), { flowId });
  }

  // Seed rows are part of the design's headline figures; anything added on the page is counted on top.
  private readonly base = {
    active: HEADLINE.activeIntegrations - ERP_FLOWS.filter((f) => f.active).length,
    jobs: HEADLINE.syncJobs24h - ERP_JOBS.length,
    records: HEADLINE.recordsProcessed - sumBy(ERP_JOBS, (j) => j.records)
  };

  protected readonly connectedCount = computed(() => this.connections().filter((c) => c.connected).length);
  protected readonly kpis = computed<Kpi[]>(() => {
    if (!this.api) return this.sampleKpis();
    const o = this.overview();
    const n = (v: number | undefined) => (v === undefined ? '–' : num(v));
    return [
      { label: 'Connected ERPs', value: n(o?.connected), icon: Database, tone: 'white', ...(o && o.connected < o.connections ? { sub: `of ${num(o.connections)}` } : {}) },
      { label: 'Active Integrations', value: n(o?.activeFlows), icon: CircleCheck, tone: 'white', ...(o?.flowsNeedingSetup ? { sub: `${num(o.flowsNeedingSetup)} still to set up` } : {}) },
      { label: 'Sync Jobs (24 Hrs)', value: n(o?.syncJobs24Hours), icon: RefreshCw, tone: 'white' },
      { label: 'Records Processed (30 Days)', value: n(o?.health.records30Days), icon: ArrowLeftRight, tone: 'white' },
      { label: 'Success Rate', value: percent(o?.health.syncSuccessRate), icon: CircleCheck, tone: 'white' },
      { label: 'Failed Records', value: n(o?.health.failedRecords30Days), icon: TriangleAlert, tone: 'white' }
    ];
  });
  private readonly sampleKpis = computed<Kpi[]>(() => [
    { label: 'Connected ERPs', value: String(this.connectedCount()), icon: Database, tone: 'white' },
    { label: 'Active Integrations', value: String(this.base.active + this.flows().filter((f) => f.active).length), icon: CircleCheck, tone: 'white' },
    { label: 'Sync Jobs (24 Hrs)', value: String(this.base.jobs + this.jobs().length), icon: RefreshCw, tone: 'white' },
    { label: 'Records Processed', value: num(this.base.records + sumBy(this.jobs(), (j) => j.records)), icon: ArrowLeftRight, tone: 'white' },
    { label: 'Success Rate', value: `${HEADLINE.successRate}%`, icon: CircleCheck, tone: 'white' },
    { label: 'Failed Records', value: num(HEADLINE.failedRecords), icon: TriangleAlert, tone: 'white' }
  ]);

  protected readonly healthSlices = computed(() => {
    if (!this.api) return this.sampleSlices;
    const h = this.overview()?.health;
    return [
      { name: 'Success', value: h?.succeededRuns ?? 0, color: '#16a34a' }, { name: 'Partial', value: h?.partialRuns ?? 0, color: '#f59e0b' }, { name: 'Failed', value: h?.failedRuns ?? 0, color: RA_COLORS.orange }
    ];
  });
  protected readonly healthText = computed(() => (this.api ? percent(this.overview()?.health.syncSuccessRate) : '99.78%'));
  private readonly sampleSlices = [
    { name: 'Success', value: HEADLINE.successRate, color: '#16a34a' },
    { name: 'Failed', value: Math.round((100 - HEADLINE.successRate) * 100) / 100, color: RA_COLORS.orange }
  ];
  protected readonly lastSync = computed(() => {
    if (this.api) return when(this.overview()?.lastSync);
    const stamps = this.connections().filter((c) => c.connected).map((c) => c.lastSync);
    return stamps.sort((a, b) => stampValue(b) - stampValue(a))[0] ?? '—';
  });
  protected readonly unhealthy = computed(() => (this.api ? !!this.overview()?.disconnected : this.connectedCount() < this.connections().length));
  protected readonly connectivity = computed(() => {
    const o = this.overview();
    if (this.api) return !o?.connections ? 'No ERPs yet' : o.disconnected ? `Degraded (${o.disconnected} disconnected)` : o.connected ? 'Healthy' : 'Not tested yet';
    const down = this.connections().length - this.connectedCount();
    return down ? `Degraded (${down} disconnected)` : 'Healthy';
  });
  protected readonly selectedVendor = computed(() => this.connections().find((c) => c.id === this.selectedErp())?.vendor ?? null);
  protected readonly allFlowsChecked = computed(() => this.flows().length > 0 && this.flows().every((f) => this.checkedFlows().has(f.id)));

  /** Status badge of a connection */
  protected statusOf(c: ErpConnection): { text: string; tone: string } {
    if (!c.row) return c.connected ? { text: 'Connected', tone: 'green' } : { text: 'Disconnected', tone: 'red' };
    return { text: c.row.status, tone: { Connected: 'green', Disconnected: 'red', 'Push Only': 'blue' }[c.row.status] ?? 'grey' };
  }

  protected flowStatus(f: ErpFlow): string {
    return f.row && f.row.status === 'Setup Needed' ? 'Setup Needed' : f.active ? 'Active' : 'Paused';
  }

  protected vendorName(v: string): string {
    return VENDORS.find((x) => x.key === v)?.system ?? v;
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.confirmRemove.set(null);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  // ===== ERP connection actions =====
  protected syncNow(c: ErpConnection): void {
    if (!c.connected) {
      this.toast.show(`${c.name} is disconnected — connect it before syncing`);
      return;
    }
    if (this.api) {
      this.live.save(this.live.post<ApiSystemSync>(`erp/connections/${c.id}/sync`), (r) => this.toast.show(syncText(c.name, r)), () => this.refresh());
      return;
    }
    const records = randomInt(800, 15_000);
    const seconds = randomInt(40, 240);
    const now = stampNow();
    this.connections.update((list) => list.map((x) => (x.id === c.id ? { ...x, lastSync: now } : x)));
    this.jobs.update((list) => [{ name: `${c.name} Sync`, type: 'Manual', start: now, seconds, records, success: true }, ...list]);
    this.store.log('INFO', `${c.name} Sync`, `Completed: ${num(records)} records`, seconds * 1000);
    this.toast.show(`${c.name} synced: ${num(records)} records in ${hms(seconds)}`);
  }

  protected testConnection(c: ErpConnection): void {
    if (this.api) {
      this.live.save(this.live.post<{ connected: boolean; statusCode: number | null; durationMs: number; error: string | null }>(`erp/connections/${c.id}/test`),
        (r) => this.toast.show(r.connected ? `${c.name}: connection OK (${num(r.durationMs)} ms)` : `${c.name}: ${r.error ?? `answered ${r.statusCode}`}`), () => this.refresh());
      return;
    }
    const ms = randomInt(110, 480);
    this.toast.show(c.connected ? `${c.name}: connection OK (${ms} ms)` : `${c.name}: connection refused — ERP is disconnected`);
  }

  protected toggleConnected(c: ErpConnection): void {
    if (this.api) {
      this.live.save(this.live.put(`erp/connections/${c.id}/status`, { status: c.connected ? 'Inactive' : 'Active' }), () => this.toast.show(`${c.name} ${c.connected ? 'disconnected' : 'connected'}`), () => this.refresh());
      return;
    }
    this.connections.update((list) => list.map((x) => (x.id === c.id ? { ...x, connected: !x.connected } : x)));
    this.toast.show(`${c.name} ${c.connected ? 'disconnected' : 'connected'}`);
  }

  protected removeErp(c: ErpConnection): void {
    if (this.api) {
      if (this.confirmRemove() !== c.id) { this.confirmRemove.set(c.id); return; }
      this.menuFor.set(null);
      this.live.save(this.live.remove(`erp/connections/${c.id}`), () => this.toast.show(`${c.name} removed`), () => this.refresh());
      return;
    }
    this.menuFor.set(null);
    this.connections.update((list) => list.filter((x) => x.id !== c.id));
    if (this.selectedErp() === c.id) this.selectedErp.set(this.connections()[0]?.id ?? '');
    this.toast.show(`${c.name} removed`);
  }

  // ===== Flows =====
  protected toggleFlowCheck(f: ErpFlow): void {
    if (this.api) this.mapFlow.set(f.id);
    const next = new Set(this.checkedFlows());
    if (next.has(f.id)) next.delete(f.id);
    else next.add(f.id);
    this.checkedFlows.set(next);
  }

  protected toggleAllFlows(): void {
    this.checkedFlows.set(this.allFlowsChecked() ? new Set() : new Set(this.flows().map((f) => f.id)));
  }

  protected toggleFlow(f: ErpFlow): void {
    if (this.api) {
      this.live.save(this.live.put(`sync/jobs/${f.id}/enabled`, { enabled: !f.active }), () => this.toast.show(`${f.name} ${f.active ? 'paused' : 'activated'}`), () => this.refresh());
      return;
    }
    this.flows.update((list) => list.map((x) => (x.id === f.id ? { ...x, active: !x.active } : x)));
    this.toast.show(`${f.name} ${f.active ? 'paused' : 'activated'}`);
  }

  /** Runs the checked flows (or the flow picked in Sync Jobs) and appends a job per run */
  protected runFlows(ids: string[]): void {
    const flows = this.flows().filter((f) => ids.includes(f.id));
    if (this.api) {
      const ready = flows.filter((f) => f.active && f.row?.ready);
      if (!ready.length) {
        this.toast.show(flows.length === 1 && flows[0].active ? `${flows[0].name} needs ${flows[0].row?.missing.join(', ')} first` : 'Nothing to run – choose a flow that is active and set up');
        return;
      }
      this.checkedFlows.set(new Set());
      this.toast.show(`${ready.length === 1 ? ready[0].name : `${ready.length} flows`} started${flows.length > ready.length ? `, ${flows.length - ready.length} skipped` : ''}`);
      this.live.runAll(ready, () => this.refresh());
      return;
    }
    const runnable = flows.filter((f) => f.active && this.connections().some((c) => c.vendor === f.vendor && c.connected));
    if (!runnable.length) {
      this.toast.show('Nothing to run — the flow is paused or its ERP is disconnected');
      return;
    }
    const now = stampNow();
    const runs: ErpJob[] = runnable.map((f) => ({ name: f.name.replace(/^Sync /, '') + ' Sync', type: 'Manual', start: now, seconds: randomInt(30, 220), records: randomInt(300, 12_000), success: true }));
    this.jobs.update((list) => [...runs, ...list]);
    this.connections.update((list) => list.map((c) => (runnable.some((f) => f.vendor === c.vendor) ? { ...c, lastSync: now } : c)));
    runs.forEach((r) => this.store.log('INFO', r.name, `Completed: ${num(r.records)} records`, r.seconds * 1000));
    this.checkedFlows.set(new Set());
    const skipped = flows.length - runnable.length;
    this.toast.show(`${runs.length} sync job(s) completed${skipped ? `, ${skipped} skipped` : ''}`);
  }

  protected checkedIds(): string[] {
    return [...this.checkedFlows()];
  }

  // ===== Mapping edit =====
  protected readonly editingMap = signal(false);
  protected mapDraft: ErpMapping[] = [];
  protected readonly mapErrors = signal<Set<number>>(new Set());

  protected editMapping(): void {
    if (this.api) { this.setupFor.set(this.mapFlow() || null); return; }
    this.mapDraft = this.mappings().map((m) => ({ ...m }));
    this.mapErrors.set(new Set());
    this.editingMap.set(true);
  }

  protected addMapRow(): void {
    this.mapDraft = [...this.mapDraft, { field: '', erpField: '', transformation: 'Direct' }];
  }

  protected removeMapRow(index: number): void {
    this.mapDraft = this.mapDraft.filter((_, k) => k !== index);
  }

  protected saveMapping(): void {
    const bad = new Set(this.mapDraft.map((m, k) => (!m.field.trim() || !m.erpField.trim() ? k : -1)).filter((k) => k >= 0));
    this.mapErrors.set(bad);
    if (bad.size) return;
    this.mappings.set(this.mapDraft.map((m) => ({ ...m, field: m.field.trim(), erpField: m.erpField.trim().toUpperCase() })));
    this.editingMap.set(false);
    this.toast.show('Data mapping saved');
  }

  protected cancelMapping(): void {
    this.editingMap.set(false);
    this.mapErrors.set(new Set());
  }

  // ===== Drawers =====
  protected readonly drawer = signal<'erp' | 'flow' | null>(null);
  protected erpForm: ErpForm = { ...EMPTY_ERP };
  protected flowForm: FlowForm = { ...EMPTY_FLOW };
  protected readonly errors = signal<Record<string, string>>({});

  protected openDrawer(kind: 'erp' | 'flow'): void {
    this.erpForm = { ...EMPTY_ERP };
    this.flowForm = { ...EMPTY_FLOW };
    if (this.api) {
      this.erpForm = { ...EMPTY_ERP, vendor: this.erpOptions().vendors[0] ?? 'SAP', connectionType: this.erpOptions().defaultConnectionType[this.erpOptions().vendors[0]] ?? this.erpOptions().connectionTypes[0] ?? '' };
      this.flowForm = { ...EMPTY_FLOW, dataObject: this.flowOptions().dataObjects[0] ?? '', vendor: this.selectedErp() };
    }
    this.errors.set({});
    this.drawer.set(kind);
  }

  protected onVendorChange(v: string): void {
    this.erpForm.vendor = v;
    this.erpForm.connectionType = this.erpOptions().defaultConnectionType[v] ?? this.erpForm.connectionType;
    if (!this.erpForm.name.trim()) this.erpForm.name = this.vendorName(v);
  }

  /** Database and file connections: an agent there pushes the records in, so the address (sftp://…, jdbc:…) is only noted */
  protected pushOnly(): boolean {
    return this.erpOptions().pushOnlyTypes.includes(this.erpForm.connectionType);
  }

  private saveLive(): void {
    const errors: Record<string, string> = {};
    if (this.drawer() === 'erp') {
      const f = this.erpForm;
      const endpoint = f.endpoint.trim() === 'https://' ? '' : f.endpoint.trim();
      if (!f.name.trim()) errors['name'] = 'ERP system name is required';
      if (!endpoint) errors['endpoint'] = 'Endpoint URL is required';
      else if (!this.pushOnly() && !/^https?:\/\/[^\s/]+/i.test(endpoint)) errors['endpoint'] = 'Enter a valid https:// endpoint URL';
      this.errors.set(errors);
      if (Object.keys(errors).length) return;
      this.live.save(this.live.post<{ id: string }>('erp/connections', { vendor: f.vendor, systemName: f.name.trim(), connectionType: f.connectionType, endpointUrl: endpoint }), (saved) => {
        this.drawer.set(null);
        this.selectedErp.set(saved.id);
        this.toast.show(`${f.name.trim()} added – set its sign-in on the Connectors tab`);
        this.refresh();
      });
      return;
    }
    const f = this.flowForm;
    if (!f.name.trim()) errors['flowName'] = 'Flow name is required';
    if (!f.vendor) errors['erp'] = 'Choose the ERP';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const body = { flowName: f.name.trim(), direction: f.direction, dataObject: f.dataObject, erpId: f.vendor, schedule: f.schedule, scheduleTimeZone: timeZone(), enabled: true };
    this.live.save(this.live.post<{ id: string }>('erp/flows', body), (saved) => {
      this.drawer.set(null);
      this.toast.show(`Flow "${body.flowName}" created – now map its fields`);
      this.mapFlow.set(saved.id);
      this.setupFor.set(saved.id);
      this.refresh();
    });
  }

  protected saveDrawer(): void {
    if (this.api) { this.saveLive(); return; }
    const errors: Record<string, string> = {};
    if (this.drawer() === 'erp') {
      const f = this.erpForm;
      if (!f.name.trim()) errors['name'] = 'ERP system name is required';
      if (!/^https:\/\/[^\s/]+\.[^\s]+/.test(f.endpoint.trim())) errors['endpoint'] = 'Enter a valid https:// endpoint URL';
      this.errors.set(errors);
      if (Object.keys(errors).length) return;
      const id = `ERP-${String(this.connections().length + 1).padStart(2, '0')}-${Date.now() % 1000}`;
      this.connections.update((list) => [...list, { id, vendor: f.vendor as ErpVendor, name: f.name.trim(), connectionType: f.connectionType, endpoint: f.endpoint.trim(), connected: true, lastSync: '—' }]);
      this.selectedErp.set(id);
      this.toast.show(`${f.name.trim()} connected`);
    } else {
      const f = this.flowForm;
      if (!f.name.trim()) errors['flowName'] = 'Flow name is required';
      else if (this.flows().some((x) => x.name.toLowerCase() === f.name.trim().toLowerCase())) errors['flowName'] = 'A flow with this name already exists';
      this.errors.set(errors);
      if (Object.keys(errors).length) return;
      const id = `EF-${Date.now()}`;
      this.flows.update((list) => [...list, { id, name: f.name.trim(), direction: f.direction, dataObject: f.dataObject, vendor: f.vendor as ErpVendor, active: true }]);
      this.toast.show(`Flow "${f.name.trim()}" created`);
    }
    this.drawer.set(null);
  }
}
