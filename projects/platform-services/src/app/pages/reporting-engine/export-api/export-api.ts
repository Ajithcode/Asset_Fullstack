import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  CalendarDays, ChartColumn, Check, CircleCheck, Clock, CodeXml, Copy, Database, Download, FileChartColumn, FileSpreadsheet, FileText, FileType, Info,
  KeyRound, ListChecks, LucideAngularModule, LucideIconData, Plus, Presentation, Rss, RotateCcw, Send, Settings, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, downloadCsv, nextId, num } from '../../../kit';
import { EngineTab, REPORTING_CRUMBS, SpsEngineTabs } from '../reporting-common';
import { ApiPage, ApiSchedule, ApiSettings, REP_API, ReportingStore, day, formatLabel, sizeLabel, when } from '../reporting-store';
import {
  API_BASE, API_KEYS, API_LOGS, ApiKey, ApiLog, DATA_FEEDS, DATE_RANGES, DataFeed, ENDPOINTS, EXPIRIES, EXPORT_HISTORY, EXPORT_ROWS, Endpoint, ExportFormat,
  ExportRecord, FORMATS, HEADLINE, HttpMethod, INTEGRATION_DETAILS, REPORTS, SCHEDULED_EXPORTS, SCOPES, ScheduledExport
} from './export-api.data';

interface ExportForm {
  report: string;
  range: string;
  format: ExportFormat;
  charts: boolean;
  summary: boolean;
  detailed: boolean;
  protect: boolean;
  password: string;
}

interface KeyForm { name: string; scope: string; expiry: string; }
interface FeedForm { name: string; format: DataFeed['format']; destination: string; frequency: string; report: string; token: string; }

/* What the server answers */
interface ApiExportOptions {
  reports: { code: string; name: string; hasDates: boolean }[];
  formats: { format: string; protectable: boolean }[];
  dateRanges: { label: string; from: string; to: string }[];
}
interface ApiExport {
  id: string; number: string; reportName: string; format: string; exportedAt: string; exportedBy: string; size: number; fileName: string | null;
  from: string | null; to: string | null; downloadUrl: string | null;
}
interface ApiKeyRow { id: string; name: string; keyPrefix: string; scope: string; issuedAt: string; expiresAt: string; lastUsedAt: string | null; status: string }
interface ApiCall { at: string; method: HttpMethod; path: string; statusCode: number; tookMs: number; client: string }
interface ApiFeed {
  id: string; code: string; name: string; reportName: string; format: string; host: string; schedule: string; status: string; lastRunAt: string | null; lastStatus: string | null;
  lastError: string | null; lastRows: number; canEdit: boolean; canDelete: boolean;
}
interface ApiUsage {
  exportsThisMonth: number; exportsChangePercent: number | null; apiCallsThisMonth: number; apiCallsChangePercent: number | null; activeKeys: number; averageResponseMs: number | null;
  answeredPercent: number | null;
}
interface ApiOverview { baseUrl: string; endpoints: { endpoint: string; method: HttpMethod; description: string }[]; limits: { apiMaxPageSize: number; maxExportRows: number } }

export const ALL_DATES = 'All dates';
const DAYS_LABEL: Record<number, string> = { 30: '30 days', 90: '90 days', 365: '1 year' };
const retentionLabel = (days: number): string => DAYS_LABEL[days] ?? `${days} days`;
const retentionDays = (label: string): number => (label === '1 year' ? 365 : parseInt(label, 10));
const change = (percent: number | null): string | undefined => (percent === null ? undefined : `${percent > 0 ? '+' : ''}${percent}%`);
interface SettingsForm { defaultFormat: ExportFormat; retention: string; rateLimit: number | null; ipAllowlist: string; watermark: boolean; }

type ApiTab = 'overview' | 'endpoints' | 'keys' | 'logs';

const blankExport = (): ExportForm => ({
  report: 'Asset Utilization Report', range: DATE_RANGES[0], format: 'pdf', charts: true, summary: true, detailed: false, protect: false, password: ''
});
const blankSettings = (): SettingsForm => ({ defaultFormat: 'pdf', retention: '90 days', rateLimit: 1000, ipAllowlist: '', watermark: true });

const FORMAT_ICONS: Record<ExportFormat, LucideIconData> = { pdf: FileText, xlsx: FileSpreadsheet, csv: FileChartColumn, docx: FileType, pptx: Presentation };

@Component({
  selector: 'sps-reporting-export-api',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs],
  templateUrl: './export-api.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './export-api.css']
})
export class ExportApiPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(ReportingStore);
  protected readonly api = this.store.api;
  /** Date range chosen in the header (export history and API logs, by time) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly icons = { Download, CodeXml, Plus, Copy, Info, RotateCcw, Check, X, KeyRound, ListChecks, CalendarDays, Rss, Settings, ChartColumn };
  protected readonly pageIcon = Send;
  protected readonly crumbs = [...REPORTING_CRUMBS, { label: 'Export / API' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'dashboards', label: 'Dashboards', icon: ChartColumn, route: '/platform-services/reporting-engine/dashboards' },
    { key: 'standard', label: 'Standard & Custom', icon: FileChartColumn, route: '/platform-services/reporting-engine/standard-custom' },
    { key: 'scheduled', label: 'Scheduled Reports', icon: CalendarDays },
    { key: 'export', label: 'Export / API', icon: Send },
    { key: 'feeds', label: 'Data Feeds', icon: Rss },
    { key: 'keys', label: 'API Keys', icon: KeyRound },
    { key: 'logs', label: 'Usage & Logs', icon: Info },
    { key: 'settings', label: 'Settings', icon: Settings }
  ];
  protected readonly apiTabs: { key: ApiTab; label: string; icon: LucideIconData }[] = [
    { key: 'overview', label: 'API Overview', icon: CodeXml },
    { key: 'endpoints', label: 'API Endpoints', icon: ListChecks },
    { key: 'keys', label: 'API Keys', icon: KeyRound },
    { key: 'logs', label: 'Usage & Logs', icon: Info }
  ];
  private readonly options = signal<ApiExportOptions>({ reports: [], formats: [], dateRanges: [] });
  protected readonly reports = computed(() => (this.api ? this.options().reports.map((r) => ({ value: r.code, label: r.name })) : REPORTS.map((r) => ({ value: r, label: r }))));
  protected readonly ranges = computed(() => (this.api ? [ALL_DATES, ...this.options().dateRanges.map((r) => r.label)] : DATE_RANGES));
  protected readonly formats = FORMATS;
  protected readonly formatIcons = FORMAT_ICONS;
  private readonly overview = signal<ApiOverview | null>(null);
  private readonly rateLimit = signal<number | null>(null);
  protected readonly details = computed<[string, string][]>(() => {
    if (!this.api) return INTEGRATION_DETAILS;
    const [o, rate] = [this.overview(), this.rateLimit()];
    return [['API Type', 'REST (JSON)'], ['Authentication', 'API Key (Bearer)'], ['Rate Limit', rate === null ? '—' : `${num(rate)} calls / hour per key`],
      ['Rows per Call', o ? `Up to ${num(o.limits.apiMaxPageSize)}` : '—'], ['Data Format', 'JSON'], ['Version', 'v1']];
  });
  protected readonly scopes = signal<string[]>(this.api ? [] : SCOPES);
  protected readonly expiries = signal<string[]>(this.api ? [] : EXPIRIES);
  protected readonly methods: HttpMethod[] = this.api ? ['GET', 'POST'] : ['GET', 'POST', 'PUT', 'DELETE'];
  protected readonly feedFormats: DataFeed['format'][] = this.api ? ['JSON', 'CSV'] : ['JSON', 'CSV', 'Parquet'];
  protected readonly feedFrequencies = this.api ? ['Hourly', 'Daily', 'Weekly'] : ['Real-time', 'Hourly', 'Daily 02:00', 'Weekly'];

  readonly tab = signal('export');
  readonly apiTab = signal<ApiTab>('overview');

  // ===== Export =====
  form: ExportForm = this.newExport();
  readonly submitted = signal(false);
  readonly history = signal<ExportRecord[]>(this.api ? [] : EXPORT_HISTORY.map((h) => ({ ...h })));
  /** Exports made in the header date range */
  readonly scopedHistory = computed(() => this.dateScope.filter(this.history(), (h) => h.at));
  readonly exportsThisMonth = signal(HEADLINE.exportsBase);

  // ===== API =====
  readonly endpoints = signal<Endpoint[]>(this.api ? [] : ENDPOINTS);
  readonly keyEndpoints = computed(() => this.endpoints().filter((e) => e.key));
  readonly selectedEndpoint = signal<Endpoint>(this.api ? { path: '/reports', method: 'GET', description: '', key: true } : ENDPOINTS[0]);
  readonly methodFilter = signal<HttpMethod | ''>('');
  readonly filteredEndpoints = computed(() => this.endpoints().filter((e) => !this.methodFilter() || e.method === this.methodFilter()));
  readonly keys = signal<ApiKey[]>(this.api ? [] : API_KEYS.map((k) => ({ ...k })));
  readonly logs = signal<ApiLog[]>(this.api ? [] : API_LOGS.map((l) => ({ ...l })));
  readonly apiCalls = signal(HEADLINE.apiCalls);
  readonly logStatus = signal<'' | 'ok' | 'error'>('');
  readonly filteredLogs = computed(() =>
    this.logs().filter((l) => this.dateScope.matches(l.time) && (!this.logStatus() || (this.logStatus() === 'ok' ? l.status < 400 : l.status >= 400))));

  /** curl sample for the selected endpoint (shown in Sample Request) */
  readonly sample = computed(() => {
    const e = this.selectedEndpoint();
    if (this.api) {
      const published = this.overview()?.baseUrl ?? '';   // the address outside systems use, when it is set up on the server
      const address = published.startsWith('http') ? published : new URL(`${REP_API}/external/v1`, document.baseURI).href;
      const base = [`curl -X ${e.method} \\`, `  ${address}${this.pathOf(e)} \\`, `  -H "Authorization: Bearer <API_KEY>" \\`];
      return [...base, ...(e.method === 'POST' ? [`  -H "Content-Type: application/json" \\`, `  -d '${JSON.stringify({ report: this.anyReport(), format: 'pdf' })}' \\`, '  -o report.pdf'] : ['  -H "Accept: application/json"'])].join('\n');
    }
    const path = e.path.replace('/api', '').replace('{id}', 'asset-utilization');
    const lines = [`curl -X ${e.method} \\`, `  ${API_BASE}${path} \\`, `  -H "Authorization: Bearer <API_KEY>" \\`, `  -H "Accept: application/json"`];
    if (e.method === 'POST' || e.method === 'PUT') {
      lines[lines.length - 1] += ' \\';
      lines.push(`  -d '{"report":"asset-utilization","format":"pdf"}'`);
    }
    return lines.join('\n');
  });

  private readonly usage = signal<ApiUsage | null>(null);
  readonly kpis = computed<Kpi[]>(() => {
    if (!this.api) return this.mockKpis();
    const u = this.usage();
    return [
      { label: 'Exports (This Month)', value: u ? num(u.exportsThisMonth) : '—', icon: Download, tone: 'white', delta: change(u?.exportsChangePercent ?? null), deltaGood: true },
      { label: 'API Calls (This Month)', value: u ? num(u.apiCallsThisMonth) : '—', icon: CodeXml, tone: 'white', delta: change(u?.apiCallsChangePercent ?? null), deltaGood: true },
      { label: 'Active API Keys', value: u ? num(u.activeKeys) : '—', icon: Database, tone: 'white' },
      { label: 'Avg. API Response Time', value: u && u.averageResponseMs !== null ? `${num(u.averageResponseMs)} ms` : '—', icon: Clock, tone: 'white' },
      // Uptime can't be measured from inside the service: the share of calls answered without a server error is
      { label: 'API Success Rate (30 Days)', value: u && u.answeredPercent !== null ? `${u.answeredPercent}%` : '—', icon: CircleCheck, tone: 'white' }
    ];
  });
  private readonly mockKpis = computed<Kpi[]>(() => [
    { label: 'Exports (This Month)', value: num(this.exportsThisMonth()), icon: Download, tone: 'white', delta: HEADLINE.exportsDelta, deltaGood: true },
    { label: 'API Calls (This Month)', value: num(this.apiCalls()), icon: CodeXml, tone: 'white', delta: HEADLINE.apiCallsDelta, deltaGood: true },
    { label: 'Active API Integrations', value: num(this.keys().filter((k) => k.active).length), icon: Database, tone: 'white' },
    { label: 'Avg. API Response Time', value: HEADLINE.avgResponse, icon: Clock, tone: 'white' },
    { label: 'API Uptime (30 Days)', value: HEADLINE.uptime, icon: CircleCheck, tone: 'white' }
  ]);

  // Create key drawer
  readonly keyDrawer = signal(false);
  readonly keySubmitted = signal(false);
  keyForm: KeyForm = this.blankKey();
  readonly newSecret = signal<string | null>(null);

  // Feeds / scheduled exports / settings
  readonly feeds = signal<DataFeed[]>(this.api ? [] : DATA_FEEDS.map((f) => ({ ...f })));
  readonly feedOpen = signal(false);
  readonly feedSubmitted = signal(false);
  feedForm: FeedForm = this.blankFeed();
  readonly scheduled = signal<ScheduledExport[]>(this.api ? [] : SCHEDULED_EXPORTS.map((s) => ({ ...s })));
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  /** Whether the user may change the settings (api) */
  readonly canEditSettings = signal(!this.api);
  readonly retentions = signal(['30 days', '90 days', '1 year']);
  /** Calls the server keeps beyond the latest ones shown */
  readonly logTotal = signal(0);
  readonly confirmKey = signal<string | null>(null);
  readonly confirmFeed = signal<string | null>(null);

  // "Try it" (api): a real call with the user's key, which stays in this page only
  readonly tryOpen = signal(false);
  readonly trying = signal(false);
  readonly tryResult = signal<{ status: number; ms: number; text: string } | null>(null);
  tryKey = '';

  constructor() {
    if (!this.api) return;
    this.store.read<ApiExportOptions>('options', 'exports/options', (o) => this.options.set(o));
    this.store.read<ApiOverview>('overview', 'api-overview', (o) => {
      this.overview.set(o);
      this.endpoints.set(o.endpoints.map((e) => ({ path: e.endpoint, method: e.method, description: e.description, key: true })));
      if (this.endpoints().length) this.selectedEndpoint.set(this.endpoints()[0]);
    });
    this.store.read<{ scopes: string[]; expiresIn: string[] }>('keyOptions', 'api-keys/options', (o) => { this.scopes.set(o.scopes); this.expiries.set(o.expiresIn); });
    this.readHistory();
    this.readUsage();
    this.readKeys();
    this.readScheduled();
    this.readFeeds();
    this.store.read<ApiSettings>('settings', 'settings', (s) => {
      this.fillSettings(s);
      if (s.settings.defaultFormat && !this.submitted()) this.form.format = s.settings.defaultFormat as ExportFormat;
    });
  }

  private readHistory(): void {
    this.store.read<ApiPage<ApiExport>>('history', 'exports/recent', (p) => this.history.set(p.items.map((e) => ({
      id: e.number, report: e.reportName, format: formatLabel(e.format), range: e.from || e.to ? `${day(e.from)} – ${day(e.to)}` : ALL_DATES, by: e.exportedBy, at: when(e.exportedAt),
      size: sizeLabel(e.size), uid: e.downloadUrl ? e.id : undefined, file: e.fileName ?? `${e.number}.${e.format}`
    }))), { pageSize: 200 });
  }

  /** The cards and the log: what every call changes */
  private readUsage(): void {
    this.store.read<ApiUsage>('usage', 'usage-summary', (u) => this.usage.set(u));
    this.store.read<ApiPage<ApiCall>>('logs', 'api-calls', (p) => {
      this.logTotal.set(p.total);
      this.logs.set(p.items.map((c) => ({
        time: `${when(c.at)}:${String(new Date(c.at).getSeconds()).padStart(2, '0')}`, method: c.method, endpoint: c.path.replace('/api/reporting-engine/external', ''), status: c.statusCode, latency: c.tookMs, client: c.client
      })));
    }, { pageSize: 200 });
  }

  private readKeys(): void {
    this.store.read<ApiKeyRow[]>('keys', 'api-keys', (rows) => this.keys.set(rows.map((k) => ({
      id: k.id, name: k.name, prefix: k.keyPrefix, scope: k.scope, created: day(k.issuedAt), lastUsed: k.lastUsedAt ? when(k.lastUsedAt) : 'Never', expires: day(k.expiresAt),
      active: k.status === 'Active', status: k.status
    }))));
  }

  private readScheduled(): void {
    this.store.read<ApiPage<ApiSchedule>>('scheduled', 'schedules', (p) => this.scheduled.set(p.items.map((s) => ({
      id: s.id, report: s.reportName, format: formatLabel(s.format), frequency: s.schedule, nextRun: when(s.nextRunAt), active: s.status === 'Active'
    }))), { pageSize: 200 });
  }

  private readFeeds(): void {
    this.store.read<ApiFeed[]>('feeds', 'feeds', (rows) => this.feeds.set(rows.map((f) => ({
      id: f.id, name: f.name, report: f.reportName, format: f.format === 'csv' ? 'CSV' : 'JSON', destination: f.host, frequency: f.schedule, active: f.status === 'Active',
      last: f.lastRunAt ? `${when(f.lastRunAt)} · ${f.lastStatus === 'Failed' ? f.lastError ?? 'Failed' : `${num(f.lastRows)} rows sent`}` : 'Not sent yet', failed: f.lastStatus === 'Failed',
      canEdit: f.canEdit, canDelete: f.canDelete
    }))));
  }

  private fillSettings({ settings: s, canEdit }: ApiSettings): void {
    const retention = retentionLabel(s.retentionDays);
    if (!this.retentions().includes(retention)) this.retentions.update((list) => [...list, retention]);
    this.rateLimit.set(s.rateLimitPerHour);
    this.canEditSettings.set(canEdit);
    this.settings = { defaultFormat: (s.defaultFormat ?? 'csv') as ExportFormat, retention, rateLimit: s.rateLimitPerHour, ipAllowlist: s.ipAllowlist.join(', '), watermark: s.watermark };
    this.savedSettings = { ...this.settings };
  }

  /** The reason to show in an empty table (api) */
  none(key: string, text: string): string {
    return this.store.emptyText(key, text);
  }

  // ----- export -----
  private newExport(): ExportForm {
    return this.api ? { ...blankExport(), report: '', range: ALL_DATES, format: (this.savedSettings?.defaultFormat ?? 'pdf') } : blankExport();
  }

  /** Whether the chosen report has a date to filter by */
  hasDates(): boolean {
    return !this.api || this.options().reports.find((r) => r.code === this.form.report)?.hasDates !== false;
  }

  canProtect(): boolean {
    return !this.api || !!this.options().formats.find((f) => f.format === this.form.format)?.protectable;
  }

  downloadAgain(h: ExportRecord): void {
    if (h.uid) this.store.file(`exports/${h.uid}/download`, h.file ?? h.id, undefined);
  }

  formatLabel(key: ExportFormat): string {
    return this.formats.find((f) => f.key === key)?.label ?? key;
  }

  resetExport(): void {
    this.form = this.newExport();
    this.submitted.set(false);
  }

  exportNow(): void {
    this.submitted.set(true);
    const f = this.form;
    const protect = f.protect && this.canProtect();
    if (!f.report || (protect && f.password.length < 6)) return;
    if (this.api) {
      const range = this.hasDates() ? this.options().dateRanges.find((r) => r.label === f.range) : undefined;
      const name = `${(this.reports().find((r) => r.value === f.report)?.label ?? f.report).replace(/[^\p{L}\p{N}]+/gu, '-').replace(/^-|-$/g, '')}.${f.format}`;
      this.store.file('exports', name, {
        report: f.report, format: f.format, from: range?.from ?? null, to: range?.to ?? null, includeCharts: f.charts, includeSummary: f.summary, detailed: f.detailed,
        passwordProtect: protect, password: protect ? f.password : null
      }, () => { this.form.password = ''; this.submitted.set(false); this.readHistory(); this.readUsage(); });
      return;
    }

    const slug = f.report.toLowerCase().replace(/[^a-z0-9]+/g, '-');
    const rows: (string | number)[][] = EXPORT_ROWS.map(([site, assets, util, idle]) => [f.report, site, assets, `${util}%`, idle]);
    if (f.detailed) {
      EXPORT_ROWS.forEach(([site, , util]) => {
        for (let i = 1; i <= 3; i++) rows.push([f.report, `${site} / AST-${site.slice(0, 2).toUpperCase()}-${String(i).padStart(3, '0')}`, 1, `${Math.max(0, util - i * 4)}%`, i * 6]);
      });
    }
    if (f.summary) rows.push([f.report, 'Total', 31050, '78%', 6896]);
    downloadCsv(`${slug}_${f.range.replace(/\s+/g, '').replace('–', '_to_')}`, ['Report', 'Location', 'Assets', 'Utilization', 'Idle Hours'], rows);

    if (f.format === 'csv') this.toast.show(`${f.report} exported as CSV`);
    else this.toast.show(`${this.formatLabel(f.format)} file is being prepared – CSV copy downloaded meanwhile`);

    const id = nextId(this.history().map((h) => h.id), 'EXP-', 4);
    this.history.update((list) => [
      { id, report: f.report, format: this.formatLabel(f.format), range: f.range, by: 'Demo Admin', at: dateTimeLabel(), size: f.detailed ? '2.4 MB' : '310 KB' },
      ...list
    ]);
    this.exportsThisMonth.update((n) => n + 1);
  }

  // ----- API -----
  copySample(): void {
    this.copy(this.sample(), 'Sample request copied');
  }

  private copy(text: string, message: string): void {
    if (navigator.clipboard) {
      navigator.clipboard.writeText(text).then(() => this.toast.show(message), () => this.toast.show('Copy failed – select the text manually'));
    } else {
      this.toast.show('Clipboard is not available in this browser');
    }
  }

  private anyReport(): string {
    return this.form.report || this.options().reports[0]?.code || 'STD-001';
  }

  private pathOf(e: Endpoint): string {
    return e.path.replace('{id}', e.path.startsWith('/dashboards') ? 'STD-DSH-003' : this.anyReport());
  }

  /** The key box for "Try it" */
  closeTry(): void {
    this.tryOpen.set(false);
    this.tryResult.set(null);
    this.tryKey = '';
  }

  /** Calls the endpoint as an outside system would: with the key only, not the user's sign-in (so not through HttpClient) */
  async runTry(): Promise<void> {
    const key = this.tryKey.trim();
    const e = this.selectedEndpoint();
    if (!key || this.trying()) return;
    this.trying.set(true);
    this.tryResult.set(null);
    const start = performance.now();
    try {
      const answer = await fetch(`${REP_API}/external/v1${this.pathOf(e)}`, {
        method: e.method, credentials: 'omit', headers: { 'X-Report-Key': key, ...(e.method === 'POST' ? { 'Content-Type': 'application/json' } : {}) },
        body: e.method === 'POST' ? JSON.stringify({ report: this.anyReport(), format: 'csv' }) : undefined
      });
      const ms = Math.round(performance.now() - start);
      const body = await answer.text();
      let shown = body;
      try { shown = JSON.stringify(JSON.parse(body), null, 2); } catch { /* a file */ }
      this.tryResult.set({ status: answer.status, ms, text: shown.length > 1500 ? `${shown.slice(0, 1500)}\n…` : shown });
    } catch {
      this.toast.show('The Shared Platform service could not be reached.');
    }
    this.trying.set(false);
    this.readUsage();
    this.readKeys();
  }

  tryEndpoint(e: Endpoint): void {
    this.selectedEndpoint.set(e);
    if (this.api) { this.tryResult.set(null); this.tryOpen.set(true); return; }
    const status = e.method === 'POST' ? 202 : 200;
    const latency = 120 + Math.round(Math.random() * 250);
    this.logs.update((list) => [{ time: `${dateTimeLabel()}:00`, method: e.method, endpoint: e.path.replace('{id}', 'RPT-0001'), status, latency, client: 'API Console' }, ...list]);
    this.apiCalls.update((n) => n + 1);
    this.toast.show(`${e.method} ${e.path} → ${status} in ${latency} ms`);
  }

  private blankKey(): KeyForm {
    return { name: '', scope: this.scopes()[0] ?? '', expiry: '1 year' };
  }

  openKeyDrawer(): void {
    this.keyForm = this.blankKey();
    this.keySubmitted.set(false);
    this.newSecret.set(null);
    this.keyDrawer.set(true);
  }

  createKey(): void {
    this.keySubmitted.set(true);
    if (!this.keyForm.name.trim()) return;
    if (this.api) {
      this.store.save(this.store.post<{ key: ApiKeyRow; apiKey: string }>('api-keys', { name: this.keyForm.name.trim(), scope: this.keyForm.scope, expiresIn: this.keyForm.expiry }), (made) => {
        this.newSecret.set(made.apiKey);
        this.toast.show(`API key created: ${made.key.name}`);
        this.readKeys();
        this.readUsage();
      });
      return;
    }
    const hex = Array.from({ length: 4 }, () => Math.floor(Math.random() * 16).toString(16)).join('');
    const expires: Record<string, string> = { '30 days': '31 Dec 2026', '90 days': '01 Mar 2027', '1 year': '01 Dec 2027', Never: 'Never' };
    const key: ApiKey = {
      id: nextId(this.keys().map((k) => k.id), 'KEY-', 3), name: this.keyForm.name.trim(), prefix: `piq_live_${hex}`, scope: this.keyForm.scope,
      created: '01 Dec 2026', lastUsed: 'Never', expires: expires[this.keyForm.expiry], active: true
    };
    this.keys.update((list) => [key, ...list]);
    this.newSecret.set(`${key.prefix}${Array.from({ length: 28 }, () => Math.floor(Math.random() * 36).toString(36)).join('')}`);
    this.toast.show(`API key created: ${key.name}`);
  }

  /** Name of the key whose new secret the drawer shows after a rotate */
  protected readonly rotated = signal('');

  /** A new secret for the key; the old one stops working at once */
  rotateKey(k: ApiKey): void {
    this.store.save(this.store.post<{ key: ApiKeyRow; apiKey: string }>(`api-keys/${k.id}/rotate`), (r) => {
      this.rotated.set(r.key.name);
      this.newSecret.set(r.apiKey);
      this.keyDrawer.set(true);
      this.toast.show(`${r.key.name}: new key made – the old one no longer works`);
    }, () => this.readKeys());
  }

  copySecret(): void {
    const s = this.newSecret();
    if (s) this.copy(s, 'API key copied – store it securely');
  }

  closeKeyDrawer(): void {
    this.keyDrawer.set(false);
    this.rotated.set('');
    this.newSecret.set(null);
  }

  toggleKey(k: ApiKey): void {
    if (this.api) {
      // A revoked key stays revoked: systems that still have it must get a new one
      if (this.confirmKey() !== k.id) { this.confirmKey.set(k.id); return; }
      this.confirmKey.set(null);
      this.store.save(this.store.post(`api-keys/${k.id}/revoke`), () => this.toast.show(`${k.name} revoked`), () => { this.readKeys(); this.readUsage(); });
      return;
    }
    this.keys.update((list) => list.map((x) => (x.id === k.id ? { ...x, active: !x.active } : x)));
    this.toast.show(`${k.name} ${k.active ? 'revoked' : 're-activated'}`);
  }

  exportLogs(): void {
    downloadCsv('api-usage-logs', ['Time', 'Method', 'Endpoint', 'Status', 'Latency (ms)', 'Client'],
      this.filteredLogs().map((l) => [l.time, l.method, l.endpoint, l.status, l.latency, l.client]));
  }

  exportHistory(): void {
    downloadCsv('export-history', ['ID', 'Report', 'Format', 'Date Range', 'Exported By', 'Exported At', 'Size'],
      this.scopedHistory().map((h) => [h.id, h.report, h.format, h.range, h.by, h.at, h.size]));
  }

  // ----- feeds / scheduled / settings -----
  saveFeed(): void {
    this.feedSubmitted.set(true);
    const f = this.feedForm;
    if (!f.name.trim() || !f.destination.trim() || (this.api && !f.report)) return;
    if (this.api) {
      this.store.save(this.store.post('feeds', { name: f.name.trim(), report: f.report, format: f.format, url: f.destination.trim(), token: f.token.trim() || null, frequency: f.frequency }), () => {
        this.toast.show(`Data feed added: ${f.name.trim()}`);
        this.cancelFeed();
        this.readFeeds();
      });
      return;
    }
    this.feeds.update((list) => [{ name: f.name.trim(), format: f.format, destination: f.destination.trim(), frequency: f.frequency, active: true }, ...list]);
    this.toast.show(`Data feed added: ${f.name.trim()}`);
    this.cancelFeed();
  }

  private blankFeed(): FeedForm {
    return { name: '', format: 'JSON', destination: '', frequency: this.api ? 'Daily' : 'Daily 02:00', report: '', token: '' };
  }

  sendFeed(f: DataFeed): void {
    this.store.save(this.store.post<ApiFeed>(`feeds/${f.id}/send-now`), (sent) =>
      this.toast.show(sent.lastStatus === 'Sent' ? `${f.name}: ${num(sent.lastRows)} rows sent` : `${f.name} was not sent: ${sent.lastError}`), () => this.readFeeds());
  }

  removeFeed(f: DataFeed): void {
    if (this.confirmFeed() !== f.id) { this.confirmFeed.set(f.id!); return; }
    this.confirmFeed.set(null);
    this.store.save(this.store.remove(`feeds/${f.id}`), () => this.toast.show(`${f.name} deleted`), () => this.readFeeds());
  }

  cancelFeed(): void {
    this.feedForm = this.blankFeed();
    this.feedSubmitted.set(false);
    this.feedOpen.set(false);
  }

  toggleFeed(f: DataFeed): void {
    if (this.api) {
      this.store.save(this.store.post(`feeds/${f.id}/${f.active ? 'pause' : 'resume'}`), () => this.toast.show(`${f.name} ${f.active ? 'paused' : 'resumed'}`), () => this.readFeeds());
      return;
    }
    this.feeds.update((list) => list.map((x) => (x === f ? { ...x, active: !x.active } : x)));
    this.toast.show(`${f.name} ${f.active ? 'paused' : 'resumed'}`);
  }

  toggleScheduled(s: ScheduledExport): void {
    if (this.api) {
      this.store.save(this.store.post(`schedules/${s.id}/${s.active ? 'pause' : 'resume'}`), () => this.toast.show(`${s.report} schedule ${s.active ? 'paused' : 'resumed'}`), () => this.readScheduled());
      return;
    }
    this.scheduled.update((list) => list.map((x) => (x === s ? { ...x, active: !x.active } : x)));
    this.toast.show(`${s.report} schedule ${s.active ? 'paused' : 'resumed'}`);
  }

  runScheduled(s: ScheduledExport): void {
    if (this.api) {
      this.store.save(this.store.post<{ outcome: string; error: string | null }>(`schedules/${s.id}/run-now`), (d) =>
        this.toast.show(d.outcome === 'Sent' ? `${s.report} sent to its recipients` : `${s.report} was not sent: ${d.error ?? d.outcome}`), () => { this.readScheduled(); this.readHistory(); this.readUsage(); });
      return;
    }
    this.form = { ...blankExport(), report: s.report, format: (this.formats.find((f) => f.label === s.format)?.key ?? 'pdf') };
    this.exportNow();
  }

  saveSettings(): void {
    this.settingsSubmitted.set(true);
    if (!this.settings.rateLimit || this.settings.rateLimit < 1) return;
    if (this.api) {
      const s = this.settings;
      this.store.save(this.store.put<ApiSettings>('settings', {
        defaultFormat: s.defaultFormat, retentionDays: retentionDays(s.retention), rateLimitPerHour: s.rateLimit, ipAllowlist: s.ipAllowlist.split(/[,;\s]+/).filter(Boolean), watermark: s.watermark
      }), (saved) => { this.fillSettings(saved); this.settingsSubmitted.set(false); this.toast.show('Export & API settings saved'); });
      return;
    }
    this.savedSettings = { ...this.settings };
    this.toast.show('Export & API settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
