import { Component, ElementRef, OnDestroy, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ArrowDown, ArrowUp, BookOpen, Calendar, CircleCheck, CirclePlus, Database, FileText, Info, Link, LucideAngularModule, RefreshCw, Search,
  Share2
} from 'lucide-angular';
import { ExportRequest } from 'shared-ui';
import { Observable, Subscription } from 'rxjs';
import { apiMessage } from '../shared/analytics-api.service';
import { AnalyticsPage, LIVE, tableSource } from '../shared/analytics-common';
import { RA_COLORS, Sparkline } from '../shared/charts';
import { ApiConnection, Dataset, ExportDraft, ExportFormat, ExportJob, ExportStatus } from './data-export-api.model';
import { volumeText } from './data-export-api.data';
import { DataExportService } from './data-export-api.service';
import { ConfirmDialog } from './dx-confirm-dialog';
import { ConnectionDetails } from './dx-connection-details';
import { ConnectionDialog } from './dx-connection-dialog';
import { ConnectionsPanel } from './dx-connections-panel';
import { DeliveryHealth } from './dx-delivery-health';
import { DocsDialog } from './dx-docs-dialog';
import { ExportBuilder } from './dx-export-builder';
import { ExportJobsTable } from './dx-export-jobs';
import { AccessSecurityCard, InsightEvent, IntegrationInsights, IntegrationStatusCard } from './dx-side-cards';
import { AccessLogsTab, ConnectionsTab, DatasetsTab } from './dx-tabs';

type Tab = 'exports' | 'connections' | 'datasets' | 'logs';

interface Kpi {
  label: string;
  value: string;
  delta: string;
  up: boolean;
  tone: string;
  icon: typeof Info;
  trend: number[];
  color: string;
  info: string;
}

interface Confirm {
  title: string;
  message: string;
  run: () => void;
}

const RUN_MS = 2400;
const TEST_MS = 1400;
const DAY = 86_400_000;

/** Reports & Analytics > Data Export / API: scheduled data feeds, reporting connections, datasets and access logs. */
@Component({
  standalone: true,
  selector: 'app-ra-data-export-api',
  imports: [
    FormsModule, RouterLink, LucideAngularModule, Sparkline, ExportJobsTable, ConnectionsPanel, ExportBuilder, DeliveryHealth,
    IntegrationStatusCard, AccessSecurityCard, IntegrationInsights, ConnectionsTab, DatasetsTab, AccessLogsTab, ConnectionDialog,
    ConnectionDetails, DocsDialog, ConfirmDialog
  ],
  templateUrl: './data-export-api.html',
  styleUrls: ['../shared/analytics-page.css', './data-export-api.css']
})
export class DataExportApiPage extends AnalyticsPage implements OnInit, OnDestroy {
  readonly service = inject(DataExportService);
  @ViewChild(ExportBuilder) builder?: ExportBuilder;
  @ViewChild(ExportBuilder, { read: ElementRef }) builderEl?: ElementRef<HTMLElement>;

  readonly icons = { BookOpen, Share2, CirclePlus, Search, ArrowUp, ArrowDown, Info, RefreshCw };
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'exports', label: 'Exports' },
    { key: 'connections', label: 'API Connections' },
    { key: 'datasets', label: 'Datasets' },
    { key: 'logs', label: 'Access Logs' }
  ];
  readonly formats: ExportFormat[] = ['CSV', 'XLSX', 'JSON', 'Parquet', 'API'];
  readonly statuses: ExportStatus[] = ['Success', 'Running', 'Scheduled', 'Failed', 'Paused', 'Draft'];

  tab: Tab = 'exports';
  search = '';
  formatFilter = '';
  statusFilter = '';
  ownerFilter = '';
  lastRunFilter = '';

  showDocs = false;
  showAddConnection = false;
  detailsId = '';
  confirm: Confirm | null = null;
  logResource = '';
  highlightId = '';
  healthVersion = 0;

  private readonly runTimers = new Map<string, ReturnType<typeof setTimeout>>();
  private readonly testTimers = new Map<string, ReturnType<typeof setTimeout>>();
  private uiTimer: ReturnType<typeof setTimeout> | null = null;

  // ----- Api mode -----

  private loadSub: Subscription | null = null;
  /** Jobs and connections with a call under way */
  private readonly busy = new Set<string>();

  ngOnInit(): void {
    if (LIVE) this.reload(true);
  }

  override refresh(): void {
    if (!LIVE) super.refresh();
    else if (!this.refreshing) this.reload(true);
  }

  /** Reloads the page's data; `all` includes the dataset row counts. */
  private reload(all = false): void {
    this.loadSub?.unsubscribe();
    this.refreshing = true;
    if (all) this.service.loadDatasets().subscribe({ error: (err) => console.warn('[data-export] datasets failed', err) });
    this.loadSub = this.service.load().subscribe({
      next: () => {
        this.refreshing = false;
        this.updatedMinutes = 0;
        this.healthVersion++;
      },
      error: (err) => {
        this.refreshing = false;
        this.notify(apiMessage(err, 'Could not load the data exports.'));
      }
    });
  }

  /** One call at a time per job or connection; afterwards the logs and figures are loaded again. */
  private send<T>(id: string, call: Observable<T>, done: (v: T) => void, failed: string, onError?: (message: string) => void): void {
    if (this.busy.has(id)) return;
    this.busy.add(id);
    call.subscribe({
      next: (v) => {
        this.busy.delete(id);
        done(v);
        this.reload();
      },
      error: (err) => {
        this.busy.delete(id);
        const message = apiMessage(err, failed);
        onError?.(message);
        this.notify(message);
      }
    });
  }

  private runLive(job: ExportJob): void {
    if (this.busy.has(job.id) || job.status === 'Running') return;
    const before = job.status;
    if (before !== 'Draft') {
      job.status = 'Running';
      this.notify(`“${job.name}” is running…`);
    }
    this.send(
      job.id,
      this.service.jobAction(job, 'run'),
      (done) => this.notify(done.status === 'Failed' ? `“${done.name}” failed: ${done.lastError ?? 'no reason was given.'}` : `“${done.name}” delivered to ${done.destination}.`),
      'Could not run the export.',
      () => {
        const own = this.service.jobs.find((j) => j.id === job.id);
        if (own) own.status = before;
      }
    );
  }

  private testLive(c: ApiConnection): void {
    if (this.busy.has(c.id)) return;
    const before = c.status;
    this.service.startTest(c);
    this.send(
      c.id,
      this.service.testStored(c),
      ({ connection, message }) => this.notify(`${connection.name}: ${message || connection.status}`),
      'Could not test the connection.',
      () => {
        const own = this.service.connections.find((x) => x.id === c.id);
        if (own) own.status = before;
      }
    );
  }

  // ----- Header figures -----

  get kpis(): Kpi[] {
    const s = this.service;
    const rate = s.successRate;
    return [
      this.kpi('Active Exports', s.activeExports, 'purple', FileText, 'Export jobs that are not paused or drafts'),
      this.kpi('API Connections', s.connections.length, 'blue', Link, 'Reporting systems connected to Asset360'),
      this.kpi('Scheduled Jobs', s.scheduledJobs, 'pink', Calendar, 'Exports that run on a schedule'),
      {
        label: 'Successful Runs', value: rate === null ? '—' : `${rate.toFixed(1)}%`, delta: '', up: true, tone: 'green', icon: CircleCheck,
        trend: [], color: RA_COLORS.green, info: 'Export runs that succeeded, last 30 days'
      },
      {
        label: 'Data Delivered', value: LIVE ? volumeText(s.deliveredTb) : `${s.deliveredTb.toFixed(1)} TB`, delta: '', up: true, tone: 'orange',
        icon: Database, trend: [], color: RA_COLORS.orange, info: 'Volume delivered by exports and the API, last 30 days'
      }
    ];
  }

  /** Trend history and week-over-week delta come from the API; until then only the current value is shown. */
  private kpi(label: string, value: number, tone: string, icon: typeof Info, info: string): Kpi {
    const color = tone === 'blue' ? RA_COLORS.blue : tone === 'pink' ? RA_COLORS.pink : RA_COLORS.purple;
    return { label, value: String(value), delta: '', up: true, tone, icon, trend: [], color, info };
  }

  // ----- Filters -----

  get owners(): string[] {
    return Array.from(new Set(this.service.jobs.map((j) => j.owner))).sort();
  }

  get filteredJobs(): ExportJob[] {
    const q = this.search.trim().toLowerCase();
    const since = this.lastRunFilter === '24h' ? Date.now() - DAY : this.lastRunFilter === '7d' ? Date.now() - 7 * DAY : 0;
    return this.service.jobs.filter((j) => {
      if (q && !`${j.name} ${j.module} ${j.owner} ${j.destination} ${j.format}`.toLowerCase().includes(q)) return false;
      if (this.formatFilter && j.format !== this.formatFilter) return false;
      if (this.statusFilter && j.status !== this.statusFilter) return false;
      if (this.ownerFilter && j.owner !== this.ownerFilter) return false;
      if (this.lastRunFilter === 'never') return !j.lastRun;
      if (since && (!j.lastRun || new Date(LIVE ? `${j.lastRun}:00+04:00` : j.lastRun).getTime() < since)) return false;
      return true;
    });
  }

  get filtersActive(): boolean {
    return !!(this.search || this.formatFilter || this.statusFilter || this.ownerFilter || this.lastRunFilter);
  }

  clearFilters(): void {
    this.search = '';
    this.formatFilter = '';
    this.statusFilter = '';
    this.ownerFilter = '';
    this.lastRunFilter = '';
  }

  setTab(t: Tab): void {
    this.tab = t;
    if (t !== 'logs') this.logResource = '';
  }

  get searchPlaceholder(): string {
    if (this.tab === 'connections') return 'Search connections…';
    if (this.tab === 'datasets') return 'Search datasets…';
    if (this.tab === 'logs') return 'Search access logs…';
    return 'Search exports…';
  }

  get detailsConnection(): ApiConnection | null {
    return this.service.connections.find((c) => c.id === this.detailsId) ?? null;
  }

  get detailsJobs(): ExportJob[] {
    const c = this.detailsConnection;
    return c ? this.service.jobs.filter((j) => j.target === c.name) : [];
  }

  // ----- Export jobs -----

  runJob(job: ExportJob): void {
    if (LIVE) {
      this.runLive(job);
      return;
    }
    if (this.runTimers.has(job.id) || job.status === 'Running') return;
    this.service.startRun(job);
    this.notify(`“${job.name}” is running…`);
    this.runTimers.set(
      job.id,
      setTimeout(() => {
        this.runTimers.delete(job.id);
        this.service.finishRun(job);
        this.healthVersion++;
        this.notify(job.status === 'Failed' ? `“${job.name}” failed: ${job.lastError}` : `“${job.name}” delivered to ${job.destination}.`);
      }, RUN_MS)
    );
  }

  private readonly jobSamples = new Map<string, () => ExportRequest>();

  /** Export menu (CSV / PDF) of a job's sample table. */
  jobSample = (job: ExportJob): (() => ExportRequest) => {
    let fn = this.jobSamples.get(job.id);
    if (!fn) {
      fn = () => {
        // Looked up again, because the job may have been edited since
        const own = this.service.jobs.find((j) => j.id === job.id) ?? job;
        const s = this.service.sample(own.datasetId, own.fields, 25);
        const request = tableSource(`${this.slug(job.name)}-sample`, s.header, () => s.rows)();
        return LIVE ? { ...request, rows: () => this.service.previewRows(own.datasetId, own.fields, own.filters) } : request;
      };
      this.jobSamples.set(job.id, fn);
    }
    return fn;
  };

  editJob(job: ExportJob): void {
    this.withBuilder((b) => b.load(job));
    this.notify(`Editing “${job.name}” in the Export Builder.`);
  }

  pauseJob(job: ExportJob): void {
    if (LIVE) {
      this.send(job.id, this.service.jobAction(job, 'pause'), () => this.notify(`“${job.name}” paused.`), 'Could not pause the export.');
      return;
    }
    this.service.pause(job);
    this.notify(`“${job.name}” paused.`);
  }

  resumeJob(job: ExportJob): void {
    if (LIVE) {
      this.send(job.id, this.service.jobAction(job, 'resume'), () => this.notify(`“${job.name}” resumed.`), 'Could not resume the export.');
      return;
    }
    this.service.resume(job);
    this.notify(`“${job.name}” resumed.`);
  }

  askDeleteJob(job: ExportJob): void {
    this.confirm = {
      title: 'Delete export job?',
      message: `“${job.name}” and its schedule will be removed. Files already delivered to ${job.destination} are not affected.`,
      run: () => {
        if (LIVE) {
          const removed = () => {
            if (this.builder?.draft.id === job.id) this.builder.reset();
            this.notify(`“${job.name}” deleted.`);
          };
          this.send(job.id, this.service.removeJob(job), removed, 'Could not delete the export.');
          return;
        }
        const t = this.runTimers.get(job.id);
        if (t) clearTimeout(t);
        this.runTimers.delete(job.id);
        this.service.deleteJob(job);
        if (this.builder?.draft.id === job.id) this.builder.reset();
        this.notify(`“${job.name}” deleted.`);
      }
    };
  }

  // ----- Export Builder -----

  createExport(datasetId?: string): void {
    this.withBuilder((b) => b.load(null, datasetId));
  }

  onDraftSaved(draft: ExportDraft): void {
    if (LIVE) {
      this.send(
        'builder',
        this.service.storeJob(draft, true),
        (job) => {
          if (this.builder) this.builder.draft.id = job.id;
          this.highlightId = job.id;
          this.notify(`Draft “${job.name}” saved.`);
        },
        'Could not save the draft.',
        (message) => this.builder?.showError(message)
      );
      return;
    }
    const job = this.service.saveJob(draft, 'Draft');
    if (this.builder) this.builder.draft.id = job.id;
    this.highlightId = job.id;
    this.notify(`Draft “${job.name}” saved.`);
  }

  onRunRequested(draft: ExportDraft): void {
    if (LIVE) {
      this.send(
        'builder',
        this.service.storeJob(draft, false),
        (job) => {
          this.builder?.reset();
          this.highlightId = job.id;
          this.runLive(job);
        },
        'Could not save the export.',
        (message) => this.builder?.showError(message)
      );
      return;
    }
    const job = this.service.saveJob(draft, 'Scheduled');
    this.builder?.reset();
    this.highlightId = job.id;
    this.runJob(job);
  }

  private withBuilder(fn: (b: ExportBuilder) => void): void {
    this.setTab('exports');
    if (this.uiTimer) clearTimeout(this.uiTimer);
    // The builder is only rendered on the Exports tab, so wait one tick after switching
    this.uiTimer = setTimeout(() => {
      if (!this.builder) return;
      fn(this.builder);
      this.builderEl?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
  }

  // ----- Connections -----

  testConnection(c: ApiConnection): void {
    if (LIVE) {
      this.testLive(c);
      return;
    }
    if (this.testTimers.has(c.id)) return;
    this.service.startTest(c);
    this.testTimers.set(
      c.id,
      setTimeout(() => {
        this.testTimers.delete(c.id);
        this.notify(this.service.finishTest(c));
      }, TEST_MS)
    );
  }

  openConnection(c: ApiConnection): void {
    this.detailsId = c.id;
  }

  rotateCertificate(c: ApiConnection): void {
    if (LIVE) {
      this.notify(`The certificate belongs to ${c.name}. Renew it on that system, then test the connection to update its expiry date.`);
      return;
    }
    this.service.rotateCertificate(c);
    this.notify(`Certificate for ${c.name} rotated — valid for 365 days.`);
  }

  onConnectionSaved(name: string): void {
    this.showAddConnection = false;
    if (LIVE) {
      const con = this.service.connections.find((c) => c.name === name);
      this.notify(`${name} added.`);
      if (con && con.type !== 'JDBC') this.testLive(con);
      else this.reload();
      return;
    }
    this.notify(`${name} added. The secret was stored and is no longer shown.`);
  }

  askRemoveConnection(c: ApiConnection): void {
    const used = this.service.jobs.filter((j) => j.target === c.name).length;
    this.confirm = {
      title: 'Remove API connection?',
      message: used
        ? `${c.name} is used by ${used} export job${used > 1 ? 's' : ''}; they will fail until a new connection is chosen.`
        : LIVE ? `${c.name} will be removed from Asset360.` : `${c.name} will be disconnected and its stored secret revoked.`,
      run: () => {
        if (LIVE) {
          const removed = () => {
            if (this.detailsId === c.id) this.detailsId = '';
            this.notify(`${c.name} removed.`);
          };
          this.send(c.id, this.service.removeConnection(c), removed, 'Could not remove the connection.');
          return;
        }
        const t = this.testTimers.get(c.id);
        if (t) clearTimeout(t);
        this.testTimers.delete(c.id);
        if (this.detailsId === c.id) this.detailsId = '';
        this.service.deleteConnection(c);
        this.notify(`${c.name} removed.`);
      }
    };
  }

  // ----- Insights & tabs -----

  onInsight(e: InsightEvent): void {
    switch (e.action) {
      case 'retry':
        for (const j of e.jobs) this.runJob(j);
        break;
      case 'rotate':
        if (e.connection) this.rotateCertificate(e.connection);
        break;
      case 'logs':
        this.tab = 'logs';
        this.logResource = e.resource;
        break;
      case 'open':
        if (e.connection) this.openConnection(e.connection);
        break;
    }
  }

  onDatasetExport(d: Dataset): void {
    this.createExport(d.id);
  }

  onConfirm(): void {
    const c = this.confirm;
    this.confirm = null;
    c?.run();
  }

  private slug(s: string): string {
    return s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
  }

  override ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
    // Settle simulated runs and tests so nothing is left "Running" in the in-memory store
    for (const [id, t] of this.runTimers) {
      clearTimeout(t);
      const job = this.service.jobs.find((j) => j.id === id);
      if (job) this.service.finishRun(job);
    }
    for (const [id, t] of this.testTimers) {
      clearTimeout(t);
      const con = this.service.connections.find((c) => c.id === id);
      if (con) this.service.finishTest(con);
    }
    this.runTimers.clear();
    this.testTimers.clear();
    if (this.uiTimer) clearTimeout(this.uiTimer);
    super.ngOnDestroy();
  }
}
