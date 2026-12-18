import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Activity, ArrowLeft, ArrowLeftRight, ArrowRight, CalendarDays, CircleCheck, Database, EllipsisVertical, Layers, LucideAngularModule, Network, Pencil,
  Play, Plus, RefreshCw, Settings, TriangleAlert, Waypoints, Workflow, X
} from 'lucide-angular';
import { DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, num, sumBy } from '../../../kit';
import { IeLogo, IeSectionKey, IeTabs, hms, ieCrumbs, randomInt, stampNow, stampValue } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  CONNECTIONS, CONNECTION_TYPES, DATA_OBJECTS, DIRECTIONS, Direction, ERP_FLOWS, ERP_JOBS, ERP_MAPPINGS, ErpConnection, ErpFlow, ErpJob, ErpMapping,
  ErpVendor, HEADLINE, NEXT_SCHEDULED_SYNC, OPEN_ISSUES, TRANSFORMATIONS, VENDORS
} from './erp-integration.data';

interface ErpForm { vendor: ErpVendor; name: string; connectionType: string; endpoint: string }
interface FlowForm { name: string; direction: Direction; dataObject: string; vendor: ErpVendor }

const EMPTY_ERP: ErpForm = { vendor: 'SAP', name: '', connectionType: CONNECTION_TYPES[0], endpoint: 'https://' };
const EMPTY_FLOW: FlowForm = { name: '', direction: 'Outbound', dataObject: DATA_OBJECTS[0], vendor: 'SAP' };

@Component({
  selector: 'sps-integration-erp-integration',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, IeTabs, IeSection, IeLogo],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './erp-integration.css'],
  templateUrl: './erp-integration.html',
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class ErpIntegrationPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);

  protected readonly crumbs = ieCrumbs('ERP Integration');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    Database, Plus, EllipsisVertical, Network, Settings, Layers, ArrowLeftRight, ArrowRight, ArrowLeft, Workflow, Waypoints, Pencil, CalendarDays,
    Activity, CircleCheck, Play, X, RefreshCw
  };
  protected readonly num = num;
  protected readonly hms = hms;
  protected readonly vendors = VENDORS;
  protected readonly connectionTypes = CONNECTION_TYPES;
  protected readonly directions = DIRECTIONS;
  protected readonly dataObjects = DATA_OBJECTS;
  protected readonly transformations = TRANSFORMATIONS;
  protected readonly nextSync = NEXT_SCHEDULED_SYNC;
  protected readonly openIssues = OPEN_ISSUES;

  protected readonly connections = signal<ErpConnection[]>(CONNECTIONS.map((c) => ({ ...c })));
  protected readonly flows = signal<ErpFlow[]>(ERP_FLOWS.map((f) => ({ ...f })));
  protected readonly mappings = signal<ErpMapping[]>(ERP_MAPPINGS.map((m) => ({ ...m })));
  protected readonly jobs = signal<ErpJob[]>(ERP_JOBS.map((j) => ({ ...j })));
  protected readonly selectedErp = signal('ERP-01');
  protected readonly checkedFlows = signal<Set<string>>(new Set());
  protected readonly menuFor = signal<string | null>(null);
  protected runFlowId = ERP_FLOWS[0].id;

  // Seed rows are part of the design's headline figures; anything added on the page is counted on top.
  private readonly base = {
    active: HEADLINE.activeIntegrations - ERP_FLOWS.filter((f) => f.active).length,
    jobs: HEADLINE.syncJobs24h - ERP_JOBS.length,
    records: HEADLINE.recordsProcessed - sumBy(ERP_JOBS, (j) => j.records)
  };

  protected readonly connectedCount = computed(() => this.connections().filter((c) => c.connected).length);
  protected readonly kpis = computed<Kpi[]>(() => [
    { label: 'Connected ERPs', value: String(this.connectedCount()), icon: Database, tone: 'white' },
    { label: 'Active Integrations', value: String(this.base.active + this.flows().filter((f) => f.active).length), icon: CircleCheck, tone: 'white' },
    { label: 'Sync Jobs (24 Hrs)', value: String(this.base.jobs + this.jobs().length), icon: RefreshCw, tone: 'white' },
    { label: 'Records Processed', value: num(this.base.records + sumBy(this.jobs(), (j) => j.records)), icon: ArrowLeftRight, tone: 'white' },
    { label: 'Success Rate', value: `${HEADLINE.successRate}%`, icon: CircleCheck, tone: 'white' },
    { label: 'Failed Records', value: num(HEADLINE.failedRecords), icon: TriangleAlert, tone: 'white' }
  ]);

  protected readonly healthSlices = [
    { name: 'Success', value: HEADLINE.successRate, color: '#16a34a' },
    { name: 'Failed', value: Math.round((100 - HEADLINE.successRate) * 100) / 100, color: RA_COLORS.orange }
  ];
  protected readonly lastSync = computed(() => {
    const stamps = this.connections().filter((c) => c.connected).map((c) => c.lastSync);
    return stamps.sort((a, b) => stampValue(b) - stampValue(a))[0] ?? '—';
  });
  protected readonly connectivity = computed(() => {
    const down = this.connections().length - this.connectedCount();
    return down ? `Degraded (${down} disconnected)` : 'Healthy';
  });
  protected readonly selectedVendor = computed(() => this.connections().find((c) => c.id === this.selectedErp())?.vendor ?? null);
  protected readonly allFlowsChecked = computed(() => this.flows().length > 0 && this.flows().every((f) => this.checkedFlows().has(f.id)));

  protected vendorName(v: ErpVendor): string {
    return VENDORS.find((x) => x.key === v)?.system ?? v;
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  // ===== ERP connection actions =====
  protected syncNow(c: ErpConnection): void {
    if (!c.connected) {
      this.toast.show(`${c.name} is disconnected — connect it before syncing`);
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
    const ms = randomInt(110, 480);
    this.toast.show(c.connected ? `${c.name}: connection OK (${ms} ms)` : `${c.name}: connection refused — ERP is disconnected`);
  }

  protected toggleConnected(c: ErpConnection): void {
    this.connections.update((list) => list.map((x) => (x.id === c.id ? { ...x, connected: !x.connected } : x)));
    this.toast.show(`${c.name} ${c.connected ? 'disconnected' : 'connected'}`);
  }

  protected removeErp(c: ErpConnection): void {
    this.connections.update((list) => list.filter((x) => x.id !== c.id));
    if (this.selectedErp() === c.id) this.selectedErp.set(this.connections()[0]?.id ?? '');
    this.toast.show(`${c.name} removed`);
  }

  // ===== Flows =====
  protected toggleFlowCheck(f: ErpFlow): void {
    const next = new Set(this.checkedFlows());
    if (next.has(f.id)) next.delete(f.id);
    else next.add(f.id);
    this.checkedFlows.set(next);
  }

  protected toggleAllFlows(): void {
    this.checkedFlows.set(this.allFlowsChecked() ? new Set() : new Set(this.flows().map((f) => f.id)));
  }

  protected toggleFlow(f: ErpFlow): void {
    this.flows.update((list) => list.map((x) => (x.id === f.id ? { ...x, active: !x.active } : x)));
    this.toast.show(`${f.name} ${f.active ? 'paused' : 'activated'}`);
  }

  /** Runs the checked flows (or the flow picked in Sync Jobs) and appends a job per run */
  protected runFlows(ids: string[]): void {
    const flows = this.flows().filter((f) => ids.includes(f.id));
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
    this.errors.set({});
    this.drawer.set(kind);
  }

  protected onVendorChange(v: ErpVendor): void {
    this.erpForm.vendor = v;
    if (!this.erpForm.name.trim()) this.erpForm.name = this.vendorName(v);
  }

  protected saveDrawer(): void {
    const errors: Record<string, string> = {};
    if (this.drawer() === 'erp') {
      const f = this.erpForm;
      if (!f.name.trim()) errors['name'] = 'ERP system name is required';
      if (!/^https:\/\/[^\s/]+\.[^\s]+/.test(f.endpoint.trim())) errors['endpoint'] = 'Enter a valid https:// endpoint URL';
      this.errors.set(errors);
      if (Object.keys(errors).length) return;
      const id = `ERP-${String(this.connections().length + 1).padStart(2, '0')}-${Date.now() % 1000}`;
      this.connections.update((list) => [...list, { id, vendor: f.vendor, name: f.name.trim(), connectionType: f.connectionType, endpoint: f.endpoint.trim(), connected: true, lastSync: '—' }]);
      this.selectedErp.set(id);
      this.toast.show(`${f.name.trim()} connected`);
    } else {
      const f = this.flowForm;
      if (!f.name.trim()) errors['flowName'] = 'Flow name is required';
      else if (this.flows().some((x) => x.name.toLowerCase() === f.name.trim().toLowerCase())) errors['flowName'] = 'A flow with this name already exists';
      this.errors.set(errors);
      if (Object.keys(errors).length) return;
      const id = `EF-${Date.now()}`;
      this.flows.update((list) => [...list, { id, name: f.name.trim(), direction: f.direction, dataObject: f.dataObject, vendor: f.vendor, active: true }]);
      this.toast.show(`Flow "${f.name.trim()}" created`);
    }
    this.drawer.set(null);
  }
}
