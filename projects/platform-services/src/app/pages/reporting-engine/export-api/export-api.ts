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
interface FeedForm { name: string; format: DataFeed['format']; destination: string; frequency: string; }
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
  protected readonly reports = REPORTS;
  protected readonly ranges = DATE_RANGES;
  protected readonly formats = FORMATS;
  protected readonly formatIcons = FORMAT_ICONS;
  protected readonly details = INTEGRATION_DETAILS;
  protected readonly scopes = SCOPES;
  protected readonly expiries = EXPIRIES;
  protected readonly methods: HttpMethod[] = ['GET', 'POST', 'PUT', 'DELETE'];
  protected readonly feedFormats: DataFeed['format'][] = ['JSON', 'CSV', 'Parquet'];

  readonly tab = signal('export');
  readonly apiTab = signal<ApiTab>('overview');

  // ===== Export =====
  form: ExportForm = blankExport();
  readonly submitted = signal(false);
  readonly history = signal<ExportRecord[]>(EXPORT_HISTORY.map((h) => ({ ...h })));
  /** Exports made in the header date range */
  readonly scopedHistory = computed(() => this.dateScope.filter(this.history(), (h) => h.at));
  readonly exportsThisMonth = signal(HEADLINE.exportsBase);

  // ===== API =====
  readonly endpoints = ENDPOINTS;
  readonly keyEndpoints = ENDPOINTS.filter((e) => e.key);
  readonly selectedEndpoint = signal<Endpoint>(ENDPOINTS[0]);
  readonly methodFilter = signal<HttpMethod | ''>('');
  readonly filteredEndpoints = computed(() => this.endpoints.filter((e) => !this.methodFilter() || e.method === this.methodFilter()));
  readonly keys = signal<ApiKey[]>(API_KEYS.map((k) => ({ ...k })));
  readonly logs = signal<ApiLog[]>(API_LOGS.map((l) => ({ ...l })));
  readonly apiCalls = signal(HEADLINE.apiCalls);
  readonly logStatus = signal<'' | 'ok' | 'error'>('');
  readonly filteredLogs = computed(() =>
    this.logs().filter((l) => this.dateScope.matches(l.time) && (!this.logStatus() || (this.logStatus() === 'ok' ? l.status < 400 : l.status >= 400))));

  /** curl sample for the selected endpoint (shown in Sample Request) */
  readonly sample = computed(() => {
    const e = this.selectedEndpoint();
    const path = e.path.replace('/api', '').replace('{id}', 'asset-utilization');
    const lines = [`curl -X ${e.method} \\`, `  ${API_BASE}${path} \\`, `  -H "Authorization: Bearer <API_KEY>" \\`, `  -H "Accept: application/json"`];
    if (e.method === 'POST' || e.method === 'PUT') {
      lines[lines.length - 1] += ' \\';
      lines.push(`  -d '{"report":"asset-utilization","format":"pdf"}'`);
    }
    return lines.join('\n');
  });

  readonly kpis = computed<Kpi[]>(() => [
    { label: 'Exports (This Month)', value: num(this.exportsThisMonth()), icon: Download, tone: 'white', delta: HEADLINE.exportsDelta, deltaGood: true },
    { label: 'API Calls (This Month)', value: num(this.apiCalls()), icon: CodeXml, tone: 'white', delta: HEADLINE.apiCallsDelta, deltaGood: true },
    { label: 'Active API Integrations', value: num(this.keys().filter((k) => k.active).length), icon: Database, tone: 'white' },
    { label: 'Avg. API Response Time', value: HEADLINE.avgResponse, icon: Clock, tone: 'white' },
    { label: 'API Uptime (30 Days)', value: HEADLINE.uptime, icon: CircleCheck, tone: 'white' }
  ]);

  // Create key drawer
  readonly keyDrawer = signal(false);
  readonly keySubmitted = signal(false);
  keyForm: KeyForm = { name: '', scope: SCOPES[0], expiry: '1 year' };
  readonly newSecret = signal<string | null>(null);

  // Feeds / scheduled exports / settings
  readonly feeds = signal<DataFeed[]>(DATA_FEEDS.map((f) => ({ ...f })));
  readonly feedOpen = signal(false);
  readonly feedSubmitted = signal(false);
  feedForm: FeedForm = { name: '', format: 'JSON', destination: '', frequency: 'Daily 02:00' };
  readonly scheduled = signal<ScheduledExport[]>(SCHEDULED_EXPORTS.map((s) => ({ ...s })));
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  // ----- export -----
  formatLabel(key: ExportFormat): string {
    return this.formats.find((f) => f.key === key)?.label ?? key;
  }

  resetExport(): void {
    this.form = blankExport();
    this.submitted.set(false);
  }

  exportNow(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.report || (f.protect && f.password.length < 6)) return;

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

  tryEndpoint(e: Endpoint): void {
    this.selectedEndpoint.set(e);
    const status = e.method === 'POST' ? 202 : 200;
    const latency = 120 + Math.round(Math.random() * 250);
    this.logs.update((list) => [{ time: `${dateTimeLabel()}:00`, method: e.method, endpoint: e.path.replace('{id}', 'RPT-0001'), status, latency, client: 'API Console' }, ...list]);
    this.apiCalls.update((n) => n + 1);
    this.toast.show(`${e.method} ${e.path} → ${status} in ${latency} ms`);
  }

  openKeyDrawer(): void {
    this.keyForm = { name: '', scope: SCOPES[0], expiry: '1 year' };
    this.keySubmitted.set(false);
    this.newSecret.set(null);
    this.keyDrawer.set(true);
  }

  createKey(): void {
    this.keySubmitted.set(true);
    if (!this.keyForm.name.trim()) return;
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

  copySecret(): void {
    const s = this.newSecret();
    if (s) this.copy(s, 'API key copied – store it securely');
  }

  closeKeyDrawer(): void {
    this.keyDrawer.set(false);
    this.newSecret.set(null);
  }

  toggleKey(k: ApiKey): void {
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
    if (!f.name.trim() || !f.destination.trim()) return;
    this.feeds.update((list) => [{ name: f.name.trim(), format: f.format, destination: f.destination.trim(), frequency: f.frequency, active: true }, ...list]);
    this.toast.show(`Data feed added: ${f.name.trim()}`);
    this.cancelFeed();
  }

  cancelFeed(): void {
    this.feedForm = { name: '', format: 'JSON', destination: '', frequency: 'Daily 02:00' };
    this.feedSubmitted.set(false);
    this.feedOpen.set(false);
  }

  toggleFeed(f: DataFeed): void {
    this.feeds.update((list) => list.map((x) => (x === f ? { ...x, active: !x.active } : x)));
    this.toast.show(`${f.name} ${f.active ? 'paused' : 'resumed'}`);
  }

  toggleScheduled(s: ScheduledExport): void {
    this.scheduled.update((list) => list.map((x) => (x === s ? { ...x, active: !x.active } : x)));
    this.toast.show(`${s.report} schedule ${s.active ? 'paused' : 'resumed'}`);
  }

  runScheduled(s: ScheduledExport): void {
    this.form = { ...blankExport(), report: s.report, format: (this.formats.find((f) => f.label === s.format)?.key ?? 'pdf') };
    this.exportNow();
  }

  saveSettings(): void {
    this.settingsSubmitted.set(true);
    if (!this.settings.rateLimit || this.settings.rateLimit < 1) return;
    this.savedSettings = { ...this.settings };
    this.toast.show('Export & API settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
