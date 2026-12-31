import { Component, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  CalendarDays, ChartColumn, Check, ChevronLeft, ChevronRight, CircleCheck, Download, EllipsisVertical, Eye, FileText,
  Layers, LucideAngularModule, Pencil, Play, Plus, Save, Search, Send, Trash2, UsersRound, Wrench, X
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, nextId, num, sumBy
} from '../../../kit';
import { browserZone } from '../../calendar-engine/calendar-api';
import { ReportWidget } from '../report-widget';
import { EngineTab, REPORTING_CRUMBS, REPORT_MODULES, ReportModule, SpsEngineTabs, modulePillOf } from '../reporting-common';
import { ApiDesign, ApiPage, ApiResult, ApiSchedule, ApiValues, ApiWidgetData, ReportingStore, cellText, day, formatLabel, recipientOf, when } from '../reporting-store';
import { ALL_DATES, ApiSource, OPERATOR_LABELS, SUMMARY_FUNCTIONS, designToForm, formToCommand, groupChoices, measureFields, needsValue } from './report-design';
import {
  BUILDER_STEPS, CHART_KINDS, ChartKind, DATA_SOURCES, DATE_RANGES, DISTRIBUTIONS, Distribution, FIELDS, FORMATS, FREQUENCIES, FilterRule, GROUP_BYS,
  GROUP_DATA, GroupBy, MODULE_METRIC, OPERATORS, REPORTS, ReportKind, ReportRow, ReportTemplate, ReportType, SCHEDULES, SUMMARIES, Schedule, TEMPLATES
} from './standard-custom.data';

interface BuilderForm {
  name: string;
  description: string;
  module: string;
  kind: ReportKind;
  source: string;
  dateRange: string;
  includeArchived: boolean;
  fields: string[];
  filters: FilterRule[];
  groupBy: string;
  summary: string;
  chart: ChartKind;
  showTable: boolean;
  frequency: string;
  format: string;
  recipients: string;
  /** With a server: what the summary is of, who sees the report, when it is sent and to whom ("User:key", "Role:name", "List:code") */
  measureField: string;
  visibility: string;
  time: string;
  weekday: string;
  monthDay: number;
  people: string[];
}

interface PreviewRow { label: string; value: number; records: number; }
interface Preview { title: string; metric: string; chart: ChartKind; showTable: boolean; rows: PreviewRow[]; overall: number; generatedAt: string; }

interface Timing { frequency: string; time: string; weekday: string; monthDay: number }
interface ScheduleForm extends Timing { report: string; format: string; recipients: number | null; people: string[]; }
interface DistributionForm { name: string; channel: Distribution['channel']; recipients: number | null; people: string[]; }

/* What the server answers */
interface ApiReportRow { id: string; code: string; name: string; module: string; type: ReportType; owner: string | null; updatedAt: string | null; runs: number; canRun: boolean; canEdit: boolean }
interface ApiReports { counts: { standard: number; custom: number }; result: ApiPage<ApiReportRow> }
interface ApiReport { report: ApiDesign & { kind: ReportType }; module: string; reportType: ReportKind; canRun: boolean; canEdit: boolean }
interface ApiSummary { totalReports: number; standardReports: number; customReports: number; scheduledReports: number; activeSubscriptions: number }
interface ApiList {
  id: string; code: string; name: string; members: { type: string; key: string; name: string | null }[]; reports: number; lastSentAt: string | null; canEdit: boolean; canDelete: boolean;
}
interface ApiTemplate { template: ApiDesign & { kind: ReportType; owner: string | null }; module: string; reportType: ReportKind; canUse: boolean; canEdit: boolean }

const TIMING: Timing = { frequency: 'Weekly', time: '08:00', weekday: 'Monday', monthDay: 1 };
const reportRow = (r: ApiReportRow): ReportRow => ({
  id: r.id, code: r.code, name: r.name, module: r.module, type: r.type, owner: r.type === 'Standard' ? 'System' : r.owner ?? '—', updated: day(r.updatedAt), runs: r.runs, canRun: r.canRun, canEdit: r.canEdit
});

const PAGE_SIZE = 8;
const BAR_COLORS = [RA_COLORS.blue, RA_COLORS.violet, RA_COLORS.sky, RA_COLORS.teal];

const blankBuilder = (): BuilderForm => ({
  name: 'Asset Utilization – Custom',
  description: 'Utilization and location of high-value assets',
  module: 'Assets',
  kind: 'Tabular',
  source: 'Asset Utilization Log',
  dateRange: 'Last 30 Days',
  includeArchived: false,
  fields: FIELDS.Assets.slice(0, 6),
  filters: [{ field: 'Purchase Value', operator: 'greater than', value: '50000' }],
  groupBy: 'Location',
  summary: 'Average',
  chart: 'Donut + Bar',
  showTable: true,
  frequency: 'Weekly',
  format: 'PDF',
  recipients: '',
  measureField: '', visibility: 'Private', time: TIMING.time, weekday: TIMING.weekday, monthDay: TIMING.monthDay, people: []
});

/** With a server: nothing chosen yet */
const emptyBuilder = (): BuilderForm => ({
  ...blankBuilder(), name: '', description: '', module: '', source: '', dateRange: ALL_DATES, fields: [], filters: [], groupBy: '', summary: 'Count', chart: 'Table only'
});

/** Builds the preview snapshot from the builder settings */
function buildPreview(f: BuilderForm): Preview {
  const module = (f.module || 'Assets') as ReportModule;
  const metric = MODULE_METRIC[module];
  const shrink = Math.pow(0.85, f.filters.filter((r) => r.value.trim()).length - 1);
  const rows = GROUP_DATA[f.groupBy as GroupBy].map((r) => ({
    label: r.label,
    value: Math.max(0, Math.min(100, r.value + metric.offset)),
    records: Math.round(r.records * Math.min(1, shrink))
  }));
  const weight = sumBy(rows, (r) => r.records) || 1;
  return {
    title: `${metric.label} by ${f.groupBy}`,
    metric: metric.label,
    chart: f.chart,
    showTable: f.showTable,
    rows,
    overall: Math.round(sumBy(rows, (r) => r.value * r.records) / weight),
    generatedAt: dateTimeLabel()
  };
}

@Component({
  selector: 'sps-reporting-standard-custom',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart, DonutChart, ReportWidget],
  templateUrl: './standard-custom.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './standard-custom.css']
})
export class StandardCustomPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(ReportingStore);
  protected readonly api = this.store.api;

  protected readonly icons = {
    Search, Eye, EllipsisVertical, ChevronLeft, ChevronRight, Save, Play, CalendarDays, Plus, Trash2, X, Download, Check, Pencil, FileText, Send
  };
  protected readonly pageIcon = ChartColumn;
  protected readonly crumbs = [...REPORTING_CRUMBS, { label: 'Standard & Custom' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'standard', label: 'Standard Reports', icon: ChartColumn },
    { key: 'custom', label: 'Custom Reports', icon: Pencil },
    { key: 'builder', label: 'Report Builder', icon: Layers },
    { key: 'scheduled', label: 'Scheduled Reports', icon: CalendarDays },
    { key: 'distribution', label: 'Report Distribution', icon: Send },
    { key: 'templates', label: 'Report Templates', icon: FileText }
  ];
  /** The server's data sources with their fields */
  private readonly apiSources = signal<ApiSource[]>([]);
  protected readonly modules = computed<readonly string[]>(() => (this.api ? [...new Set(this.apiSources().map((s) => s.libraryModule))] : REPORT_MODULES));
  protected readonly modulePill = modulePillOf;
  protected readonly steps = BUILDER_STEPS;
  protected readonly dateRanges = this.api ? [ALL_DATES, ...DATE_RANGES] : DATE_RANGES;
  protected readonly summaries = this.api ? Object.keys(SUMMARY_FUNCTIONS) : SUMMARIES;
  protected readonly weekdays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  protected readonly monthDays = Array.from({ length: 28 }, (_, i) => i + 1);
  protected readonly visibilities = [{ value: 'Private', label: 'Only me' }, { value: 'Team', label: 'My role' }, { value: 'Shared', label: 'Everyone' }];
  protected readonly needsValue = needsValue;
  protected readonly chartKinds = CHART_KINDS;
  protected readonly frequencies = FREQUENCIES;
  protected readonly formats = this.api ? ['PDF', 'Excel', 'CSV', 'Word', 'PowerPoint'] : FORMATS;
  protected readonly kinds: ReportKind[] = ['Tabular', 'Summary', 'Analytical'];
  protected readonly channels: Distribution['channel'][] = ['Email', 'Microsoft Teams', 'SFTP', 'Webhook'];
  protected readonly num = num;

  readonly tab = signal('standard');

  // ===== Report library =====
  readonly reports = signal<ReportRow[]>(this.api ? [] : REPORTS.map((r) => ({ ...r })));
  readonly libType = signal<ReportType>('Standard');
  readonly search = signal('');
  readonly moduleFilter = signal('');
  readonly page = signal(1);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);

  /** With a server: the counts, how many match, and the rows seen (for the selection across pages) */
  private readonly counts = signal({ standard: 0, custom: 0 });
  private readonly found = signal(0);
  private readonly seen = new Map<string, ReportRow>();
  private readonly apiCustom = signal<ReportRow[]>([]);
  readonly confirming = signal<string | null>(null);

  readonly standardCount = computed(() => this.api ? this.counts().standard : this.reports().filter((r) => r.type === 'Standard').length);
  readonly customCount = computed(() => this.api ? this.counts().custom : this.reports().filter((r) => r.type === 'Custom').length);

  readonly filtered = computed(() => {
    if (this.api) return this.reports();
    const q = this.search().trim().toLowerCase();
    return this.reports().filter((r) =>
      r.type === this.libType() && (!this.moduleFilter() || r.module === this.moduleFilter()) && (!q || `${r.name} ${r.module}`.toLowerCase().includes(q)));
  });
  readonly matches = computed(() => (this.api ? this.found() : this.filtered().length));
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.matches() / PAGE_SIZE)));
  readonly pageRows = computed(() => this.api ? this.reports() : this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  readonly pageNumbers = computed(() => {
    const start = Math.max(1, Math.min(this.page() - 2, this.pageCount() - 4));
    return Array.from({ length: Math.min(5, this.pageCount()) }, (_, i) => start + i);
  });
  readonly showingFrom = computed(() => (this.matches() ? (this.page() - 1) * PAGE_SIZE + 1 : 0));
  readonly showingTo = computed(() => Math.min(this.page() * PAGE_SIZE, this.matches()));
  readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));

  // ===== Schedules / distribution / templates =====
  readonly schedules = signal<Schedule[]>(this.api ? [] : SCHEDULES.map((s) => ({ ...s })));
  readonly distributions = signal<Distribution[]>(this.api ? [] : DISTRIBUTIONS.map((d) => ({ ...d })));
  readonly templates = signal<ReportTemplate[]>(this.api ? [] : TEMPLATES.map((t) => ({ ...t })));
  readonly customSearch = signal('');
  readonly customRows = computed(() => {
    if (this.api) return this.apiCustom();
    const q = this.customSearch().trim().toLowerCase();
    return this.reports().filter((r) => r.type === 'Custom' && (!q || `${r.name} ${r.module} ${r.owner}`.toLowerCase().includes(q)));
  });

  private readonly summary = signal<ApiSummary | null>(null);
  readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const n = (v: number | undefined) => (v === undefined ? '—' : num(v));
      return [
        { label: 'Total Reports', value: n(s?.totalReports), icon: ChartColumn, tone: 'white' }, { label: 'Standard Reports', value: n(s?.standardReports), icon: CircleCheck, tone: 'white' },
        { label: 'Custom Reports', value: n(s?.customReports), icon: Wrench, tone: 'white' }, { label: 'Scheduled Reports', value: n(s?.scheduledReports), icon: CalendarDays, tone: 'white' },
        { label: 'Active Subscriptions', value: n(s?.activeSubscriptions), icon: UsersRound, tone: 'white' }
      ];
    }
    const active = this.schedules().filter((s) => s.active);
    return [
      { label: 'Total Reports', value: num(this.reports().length), icon: ChartColumn, tone: 'white' },
      { label: 'Standard Reports', value: num(this.standardCount()), icon: CircleCheck, tone: 'white' },
      { label: 'Custom Reports', value: num(this.customCount()), icon: Wrench, tone: 'white' },
      { label: 'Scheduled Reports', value: num(active.length), icon: CalendarDays, tone: 'white' },
      { label: 'Active Subscriptions', value: num(sumBy(active, (s) => s.recipients)), icon: UsersRound, tone: 'white' }
    ];
  });

  // ===== Builder =====
  readonly step = signal(0);
  readonly builderSubmitted = signal(false);
  builder: BuilderForm = this.api ? emptyBuilder() : blankBuilder();
  readonly preview = signal<Preview>(buildPreview(blankBuilder()));

  readonly barLabels = computed(() => this.preview().rows.map((r) => r.label));
  // One series per bucket (stacked, zero elsewhere) so every bar keeps its own colour as in the design
  readonly barSeries = computed<ChartSeries[]>(() => {
    const rows = this.preview().rows;
    if (this.preview().chart === 'Line') return [{ name: this.preview().metric, values: rows.map((r) => r.value), color: RA_COLORS.purple, type: 'line', area: true }];
    return rows.map((r, i) => ({ name: r.label, values: rows.map((_, k) => (k === i ? r.value : 0)), color: BAR_COLORS[i % BAR_COLORS.length], type: 'bar' }));
  });
  readonly donutSlices = computed<ChartSlice[]>(() => [
    { name: this.preview().metric, value: this.preview().overall, color: '#16a34a' },
    { name: 'Remaining', value: 100 - this.preview().overall, color: '#e5e7eb' }
  ]);
  readonly sumRecords = computed(() => sumBy(this.preview().rows, (r) => r.records));
  protected readonly pctFormat = (v: number) => `${Math.round(v)}%`;

  // ===== Inline forms (schedules, distribution) =====
  readonly scheduleOpen = signal(false);
  readonly scheduleSubmitted = signal(false);
  scheduleForm: ScheduleForm = this.blankSchedule();
  readonly distOpen = signal(false);
  readonly distSubmitted = signal(false);
  distForm: DistributionForm = this.blankDistribution();

  // ===== With a server =====
  /** The report being changed in the builder; null for a new one */
  readonly editing = signal<{ id: string; code: string; name: string; kind: ReportType; canEdit: boolean } | null>(null);
  /** The design the builder's form was filled from */
  private base: ApiDesign | null = null;
  private templateCode: string | null = null;
  readonly result = signal<ApiResult | null>(null);
  /** Chart and table choices of the last preview (the form may have changed since) */
  readonly resultView = signal<{ chart: ChartKind; showTable: boolean }>({ chart: 'Table only', showTable: true });
  readonly resultCharts = computed<ApiWidgetData[]>(() => {
    const [r, chart] = [this.result(), this.resultView().chart];
    if (!r || chart === 'Table only' || !r.columns.some((c) => c.role === 'group')) return [];
    const types = chart === 'Donut + Bar' ? ['Donut', 'Column'] : [chart === 'Line' ? 'Line' : 'Column'];
    const measure = r.columns.find((c) => c.role === 'measure')?.label ?? '';
    const group = r.columns.find((c) => c.role === 'group')?.label ?? '';
    return types.map((type) => ({ key: type, title: `${measure} by ${group}`, type, reportName: null, columns: r.columns, rows: r.rows, value: null, valueLabel: null, chart: r.chart, hasMore: r.hasMore, error: null, kpis: null }));
  });
  /** Reports that can be sent, for the schedule form */
  readonly sendable = signal<{ code: string; name: string }[]>([]);
  readonly editingList = signal<string | null>(null);
  protected readonly when = when;

  constructor() {
    if (!this.api) return;
    this.store.read<{ sources: ApiSource[] }>('builder', 'builder', (b) => this.apiSources.set(b.sources));
    this.readLibrary();
    this.readCustom();
    this.readSummary();
    this.readSchedules();
    this.readLists();
    this.readTemplates();
    this.store.readPeople();
    this.store.read<{ reports: { code: string; name: string }[] }>('sendable', 'exports/options', (o) => this.sendable.set(o.reports));
  }

  none(key: string, text: string): string {
    return this.store.emptyText(key, text);
  }

  private readLibrary(): void {
    if (!this.api) return;
    const params: Record<string, string | number> = { kind: this.libType(), page: this.page(), pageSize: PAGE_SIZE };
    if (this.search().trim()) params['search'] = this.search().trim();
    if (this.moduleFilter()) params['module'] = this.moduleFilter();
    this.store.read<ApiReports>('library', 'reports', ({ counts, result }) => {
      this.counts.set(counts);
      this.found.set(result.total);
      this.reports.set(result.items.map(reportRow));
      this.reports().forEach((r) => this.seen.set(r.id, r));
      if (this.page() > this.pageCount()) this.goPage(this.pageCount());   // the last row of the last page is gone
    }, params);
  }

  private readCustom(): void {
    const search = this.customSearch().trim();
    this.store.read<ApiReports>('custom', 'reports', ({ result }) => this.apiCustom.set(result.items.map(reportRow)), { kind: 'Custom', page: 1, pageSize: 200, ...(search ? { search } : {}) });
  }

  private readSummary(): void { this.store.read<ApiSummary>('summary', 'summary', (s) => this.summary.set(s)); }

  private readSchedules(): void {
    this.store.read<ApiPage<ApiSchedule>>('schedules', 'schedules', (p) => this.schedules.set(p.items.map((s) => ({
      id: s.id, code: s.code, report: s.reportName, frequency: s.schedule, nextRun: when(s.nextRunAt), format: formatLabel(s.format), recipients: s.recipientCount, active: s.status === 'Active',
      last: s.lastStatus ? `Last run: ${s.lastStatus}${s.lastError ? ` – ${s.lastError}` : ''}` : undefined, failed: !!s.lastError
    }))), { pageSize: 200 });
  }

  private readLists(): void {
    this.store.read<ApiList[]>('lists', 'distribution-lists', (rows) => {
      rows.forEach((l) => { this.names[`List:${l.code}`] = l.name; l.members.forEach((m) => { if (m.name) this.names[`${m.type}:${m.key}`] = m.name; }); });
      this.lists.set(rows.map((l) => ({ code: l.code, name: l.name })));
      this.distributions.set(rows.map((l) => ({
        id: l.id, name: l.name, channel: 'Asset360' as const, recipients: l.members.length, reports: l.reports, lastSent: when(l.lastSentAt), members: l.members.map((m) => `${m.type}:${m.key}`),
        canEdit: l.canEdit, canDelete: l.canDelete
      })));
    });
  }

  private readTemplates(): void {
    this.store.read<ApiTemplate[]>('templates', 'report-templates', (rows) => {
      this.templateRows = Object.fromEntries(rows.map((t) => [t.template.id, t]));
      this.templates.set(rows.map(({ template: t, module, reportType, canUse, canEdit }) => ({
        id: t.id, name: t.name, module, kind: reportType, fields: reportType === 'Tabular' ? t.columns.length : t.groupBy.length + t.measures.length, createdBy: t.kind === 'Standard' ? 'System' : t.owner ?? '—', canUse, canEdit
      })));
    });
  }
  private templateRows: Record<string, ApiTemplate> = {};

  /** After reports were added, changed or deleted */
  private readReports(): void {
    this.readLibrary();
    this.readCustom();
    this.readSummary();
    this.store.read<{ reports: { code: string; name: string }[] }>('sendable', 'exports/options', (o) => this.sendable.set(o.reports));
  }

  setCustomSearch(v: string): void {
    this.customSearch.set(v);
    if (this.api) this.readCustom();
  }

  // ----- recipients: people, roles and distribution lists -----
  readonly lists = signal<{ code: string; name: string }[]>([]);
  private readonly names: Record<string, string> = {};

  peopleLeft(chosen: string[]) {
    return {
      users: this.store.people().users.filter((u) => !chosen.includes(`User:${u.key}`)), roles: this.store.people().roles.filter((r) => !chosen.includes(`Role:${r}`)),
      lists: this.lists().filter((l) => !chosen.includes(`List:${l.code}`))
    };
  }

  personName(value: string): string {
    const { type, key } = recipientOf(value);
    return (type === 'User' ? this.store.people().users.find((u) => u.key === key)?.name : undefined) ?? this.names[value] ?? key;
  }

  addPerson(form: { people: string[] }, value: string): void { if (value) form.people = [...form.people, value]; }
  removePerson(form: { people: string[] }, value: string): void { form.people = form.people.filter((p) => p !== value); }

  private recipients(people: string[]): { type: string; key: string }[] { return people.map(recipientOf); }

  private timing(t: Timing): Record<string, unknown> {
    return { frequency: t.frequency, timeOfDay: t.time, timeZone: browserZone(), daysOfWeek: t.frequency === 'Weekly' ? [t.weekday] : null, dayOfMonth: t.frequency === 'Monthly' ? Number(t.monthDay) : null };
  }

  private postSchedule(report: string, name: string, t: Timing, format: string, people: string[], done: () => void): void {
    this.store.save(this.store.post<ApiSchedule>('schedules', { name: `${name} – ${t.frequency}`.slice(0, 120), report, ...this.timing(t), format, recipients: this.recipients(people), includeCharts: true, includeSummary: true }), (s) => {
      this.toast.show(`Schedule ${s.code} created for ${s.reportName}`);
      done();
    }, () => { this.readSchedules(); this.readSummary(); this.readLists(); });
  }

  // ----- the builder with a server -----
  /** The chosen source, or undefined before one is chosen */
  source(): ApiSource | undefined { return this.apiSources().find((s) => s.key === this.builder.source); }

  sourcesOf(module: string): { value: string; label: string }[] {
    if (!this.api) return module ? DATA_SOURCES[module as ReportModule].map((s) => ({ value: s, label: s })) : [];
    return this.apiSources().filter((s) => s.libraryModule === module || s.key === this.builder.source).map((s) => ({ value: s.key, label: s.name }));
  }

  sourceChanged(key: string): void {
    if (key === this.builder.source) return;
    this.builder.source = key;
    if (!this.api) return;
    const source = this.source();
    Object.assign(this.builder, { fields: (source?.fields ?? []).slice(0, 5).map((f) => f.key), filters: [], groupBy: '', summary: 'Count', measureField: '' });
    if (!source?.dateField) this.builder.dateRange = ALL_DATES;
  }

  operatorsOf(field: string): { value: string; label: string }[] {
    if (!this.api) return OPERATORS.map((o) => ({ value: o, label: o }));
    return (this.source()?.fields.find((f) => f.key === field)?.operators ?? []).map((o) => ({ value: o, label: OPERATOR_LABELS[o] ?? o }));
  }

  /** Values a field is known to have, offered while typing */
  valuesOf(field: string): string[] { return this.source()?.fields.find((f) => f.key === field)?.values ?? []; }

  filterFieldChanged(r: FilterRule, field: string): void {
    r.field = field;
    if (this.api && !this.operatorsOf(field).some((o) => o.value === r.operator)) r.operator = this.operatorsOf(field)[0]?.value ?? 'eq';
  }

  /** What a filter asks for when the report runs, e.g. "From" */
  asked(r: FilterRule): string {
    const name = r.raw?.parameter;
    return name ? this.base?.parameters.find((p) => p.name === name)?.label ?? name : '';
  }

  groupBys(): { value: string; label: string }[] {
    return this.api ? groupChoices(this.source(), this.builder.groupBy) : GROUP_BYS.map((g) => ({ value: g, label: g }));
  }

  measures(): { value: string; label: string }[] { return this.api ? measureFields(this.source(), this.builder.summary).map((f) => ({ value: f.key, label: f.label })) : []; }

  summaryChanged(summary: string): void {
    this.builder.summary = summary;
    if (this.api && !this.measures().some((m) => m.value === this.builder.measureField)) this.builder.measureField = this.measures()[0]?.value ?? '';
  }

  cell(row: ApiValues, c: { key: string; type: string }): string { return cellText(row[c.key], c.type); }

  private command(): Record<string, unknown> {
    return { ...formToCommand(this.builder, this.source(), this.base), templateCode: this.templateCode };
  }

  /** Fills the builder from a saved report or template */
  private fill(design: ApiDesign, module: string, kind: ReportKind): void {
    this.base = design;
    this.builder = { ...emptyBuilder(), ...designToForm(design, module, kind, this.apiSources().find((s) => s.key === design.source)) };
    this.templateCode = null;
    this.step.set(0);
    this.builderSubmitted.set(false);
    this.result.set(null);
  }

  private showResult(r: ApiResult): void {
    this.result.set(r);
    this.resultView.set({ chart: this.builder.chart, showTable: this.builder.showTable });
  }

  /** The design as it stands (not saved) as an Excel file of the server */
  exportDesign(): void {
    const name = `${(this.builder.name.trim() || 'report').replace(/[^\p{L}\p{N}]+/gu, '-').replace(/^-|-$/g, '') || 'report'}.xlsx`;
    this.store.file('exports/query', name, { report: this.command(), format: 'xlsx' });
  }

  private runPreview(ok?: () => void): void {
    this.store.save(this.store.post<ApiResult>('reports/preview', { report: this.command(), includeTotal: true }), (r) => { this.showResult(r); ok?.(); });
  }

  /** Opens a report of the server in the builder; with `run` it is run as saved (and counted), else previewed */
  private load(r: ReportRow, run: boolean): void {
    this.store.read<ApiReport>('open', `reports/${r.id}`, (found) => {
      this.fill(found.report, found.module, found.reportType);
      this.editing.set({ id: found.report.id, code: found.report.code, name: found.report.name, kind: found.report.kind, canEdit: found.canEdit });
      if (!found.canRun) { this.toast.show(`${r.name} opened; your role may not read its data`); return; }
      if (!run) { this.runPreview(() => this.toast.show(`Preview loaded: ${r.name}`)); return; }
      this.store.save(this.store.post<ApiResult>(`reports/${r.id}/run`, { includeTotal: true, take: 50 }), (result) => {
        this.showResult(result);
        this.toast.show(`${r.name}: ${num(result.total ?? result.rows.length)} record(s)`);
        this.readLibrary();
        this.readCustom();
      });
    });
  }

  /** Changes the open report when it is the user's to change, else saves a new one */
  saveReport(ok?: (r: ApiReport) => void): void {
    if (!this.validateBuilder()) return;
    const open = this.editing();
    const change = open?.kind === 'Custom' && open.canEdit;
    const call = change ? this.store.put<ApiReport>(`reports/${open.id}`, { ...this.command(), revision: this.base?.revision }) : this.store.post<ApiReport>('reports', this.command());
    this.store.save(call, (saved) => {
      this.base = saved.report;
      this.builder.filters = designToForm(saved.report, saved.module, saved.reportType, this.source()).filters;
      this.editing.set({ id: saved.report.id, code: saved.report.code, name: saved.report.name, kind: saved.report.kind, canEdit: saved.canEdit });
      this.toast.show(`Report ${saved.report.code} saved: ${saved.report.name}`);
      this.readReports();
      ok?.(saved);
    });
  }

  // ----- library -----
  setLibType(t: ReportType): void {
    this.libType.set(t);
    this.page.set(1);
    this.readLibrary();
  }

  setSearch(v: string): void {
    this.search.set(v);
    this.page.set(1);
    this.readLibrary();
  }

  setModule(v: string): void {
    this.moduleFilter.set(v);
    this.page.set(1);
    this.readLibrary();
  }

  goPage(p: number): void {
    this.page.set(Math.min(this.pageCount(), Math.max(1, p)));
    this.readLibrary();
  }

  toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.checked.set(next);
  }

  togglePage(on: boolean): void {
    const next = new Set(this.checked());
    this.pageRows().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
    this.checked.set(next);
  }

  exportChecked(): void {
    const rows = (this.api ? [...this.seen.values()] : this.reports()).filter((r) => this.checked().has(r.id));
    downloadCsv('selected-reports', ['ID', 'Report Name', 'Module', 'Type', 'Owner', 'Updated', 'Runs'], rows.map((r) => [r.code ?? r.id, r.name, r.module, r.type, r.owner, r.updated, r.runs]));
    this.toast.show(`${rows.length} report(s) exported`);
  }

  /** Eye icon / "Open in Builder": loads the report into the builder and refreshes the preview */
  openReport(r: ReportRow): void {
    this.menuFor.set(null);
    if (this.api) { this.load(r, false); return; }
    const module = r.module as ReportModule;
    this.builder = {
      ...blankBuilder(),
      name: r.name,
      description: `${r.type} report from ${r.module}`,
      module: r.module,
      source: DATA_SOURCES[module][0],
      fields: FIELDS[module].slice(0, 5),
      filters: []
    };
    this.step.set(0);
    this.preview.set(buildPreview(this.builder));
    this.toast.show(`Preview loaded: ${r.name}`);
  }

  duplicate(r: ReportRow): void {
    this.menuFor.set(null);
    if (this.api) {
      this.store.save(this.store.post<ApiReport>(`reports/${r.id}/copy`, { name: `${r.name} (Copy)` }), (made) => { this.toast.show(`Custom copy created: ${made.report.name}`); this.readReports(); });
      return;
    }
    const copy: ReportRow = { ...r, id: nextId(this.reports().map((x) => x.id), 'RPT-', 4), name: `${r.name} (Copy)`, type: 'Custom', owner: 'Demo Admin', updated: '01 Dec 2026', runs: 0 };
    this.reports.update((list) => [copy, ...list]);
    this.toast.show(`Custom copy created: ${copy.name}`);
  }

  /** A template of the saved report, for the Report Templates tab (api mode) */
  saveAsTemplate(r: ReportRow): void {
    this.menuFor.set(null);
    this.store.save(this.store.post(`report-templates/from-report/${encodeURIComponent(r.id)}`, { name: r.name }), () => { this.toast.show(`Template saved: ${r.name}`); this.readTemplates(); });
  }

  remove(r: ReportRow): void {
    this.menuFor.set(null);
    if (this.api) {
      if (this.confirming() !== r.id) { this.confirming.set(r.id); return; }
      this.confirming.set(null);
      this.store.save(this.store.remove(`reports/${r.id}`), () => {
        this.checked.update((all) => new Set([...all].filter((id) => id !== r.id)));
        this.seen.delete(r.id);
        if (this.editing()?.id === r.id) this.resetBuilder();
        this.toast.show(`${r.name} deleted`);
      }, () => this.readReports());
      return;
    }
    this.reports.update((list) => list.filter((x) => x.id !== r.id));
    const next = new Set(this.checked());
    next.delete(r.id);
    this.checked.set(next);
    this.goPage(this.page());
    this.toast.show(`${r.name} deleted`);
  }

  runReport(r: ReportRow): void {
    if (this.api) { this.load(r, true); if (this.tab() !== 'standard') this.tab.set('builder'); return; }
    this.reports.update((list) => list.map((x) => (x.id === r.id ? { ...x, runs: x.runs + 1 } : x)));
    this.toast.show(`${r.name} queued to run`);
  }

  // ----- builder -----
  get detailsInvalid(): boolean {
    return !this.builder.name.trim() || !this.builder.module;
  }

  moduleChanged(m: string): void {
    this.builder.module = m;
    if (this.api) {
      if (this.source()?.libraryModule !== m) this.sourceChanged(this.apiSources().find((s) => s.libraryModule === m)?.key ?? '');
      return;
    }
    if (!m) return;
    this.builder.source = DATA_SOURCES[m as ReportModule][0];
    this.builder.fields = FIELDS[m as ReportModule].slice(0, 5);
    this.builder.filters = [];
  }

  fieldsFor(): { value: string; label: string }[] {
    if (this.api) return (this.source()?.fields ?? []).map((f) => ({ value: f.key, label: f.label }));
    return this.builder.module ? FIELDS[this.builder.module as ReportModule].map((f) => ({ value: f, label: f })) : [];
  }

  toggleField(f: string): void {
    const has = this.builder.fields.includes(f);
    this.builder.fields = has ? this.builder.fields.filter((x) => x !== f) : [...this.builder.fields, f];
  }

  addFilter(): void {
    this.builder.filters = [...this.builder.filters, { field: this.fieldsFor()[0]?.value ?? '', operator: this.api ? this.operatorsOf(this.fieldsFor()[0]?.value ?? '')[0]?.value ?? 'eq' : 'equals', value: '' }];
  }

  removeFilter(i: number): void {
    this.builder.filters = this.builder.filters.filter((_, k) => k !== i);
  }

  private validateBuilder(): boolean {
    this.builderSubmitted.set(true);
    if (this.detailsInvalid) {
      this.step.set(0);
      this.toast.show('Fill in the required report details');
      return false;
    }
    if (this.api && this.builder.kind !== 'Tabular') {
      if (this.builder.summary !== 'Count' && !this.builder.measureField) {
        this.step.set(4);
        this.toast.show('Choose what to summarize');
        return false;
      }
      return true;
    }
    if (!this.builder.fields.length) {
      this.step.set(2);
      this.toast.show('Select at least one field');
      return false;
    }
    return true;
  }

  generate(): void {
    if (!this.validateBuilder()) return;
    if (this.api) { this.runPreview(() => this.toast.show(`Report generated: ${this.builder.name}`)); return; }
    this.preview.set(buildPreview(this.builder));
    this.toast.show(`Report generated: ${this.builder.name}`);
  }

  saveTemplate(): void {
    if (!this.validateBuilder()) return;
    if (this.api) {
      this.store.save(this.store.post('report-templates', this.command()), () => { this.toast.show(`Template saved: ${this.builder.name.trim()}`); this.readTemplates(); });
      return;
    }
    const t: ReportTemplate = { name: this.builder.name.trim(), module: this.builder.module, kind: this.builder.kind, fields: this.builder.fields.length, createdBy: 'Demo Admin' };
    this.templates.update((list) => [t, ...list.filter((x) => x.name !== t.name)]);
    this.toast.show(`Template saved: ${t.name}`);
  }

  resetBuilder(): void {
    this.builder = this.api ? emptyBuilder() : blankBuilder();
    this.builderSubmitted.set(false);
    this.step.set(0);
    if (this.api) { this.base = null; this.templateCode = null; this.editing.set(null); this.result.set(null); return; }
    this.preview.set(buildPreview(this.builder));
  }

  /** Step 7: adds a schedule for the report being built */
  scheduleBuilt(): void {
    if (!this.validateBuilder()) return;
    if (this.api) {
      const b = this.builder;
      if (!b.people.length) { this.toast.show('Add at least one recipient'); return; }
      // The schedule runs the saved report, so it is saved first
      this.saveReport((saved) => this.postSchedule(saved.report.code, saved.report.name, b, b.format, b.people, () => { this.builder.people = []; }));
      return;
    }
    const recipients = this.builder.recipients.split(/[,;]/).map((s) => s.trim()).filter(Boolean);
    if (!recipients.length) {
      this.toast.show('Add at least one recipient');
      return;
    }
    this.addSchedule({ report: this.builder.name.trim(), frequency: this.builder.frequency, format: this.builder.format, recipients: recipients.length });
  }

  useTemplate(t: ReportTemplate): void {
    if (this.api) {
      const row = this.templateRows[t.id!];
      if (!row) return;
      this.fill(row.template, row.module, row.reportType);
      this.builder.visibility = 'Private';
      this.templateCode = row.template.code;
      this.editing.set(null);
      this.tab.set('builder');
      this.runPreview(() => this.toast.show('Template loaded into the builder'));
      return;
    }
    const module = t.module as ReportModule;
    this.builder = { ...blankBuilder(), name: t.name, description: `Based on template “${t.name}”`, module: t.module, kind: t.kind, source: DATA_SOURCES[module][0], fields: FIELDS[module].slice(0, t.fields), filters: [] };
    this.step.set(0);
    this.preview.set(buildPreview(this.builder));
    this.tab.set('builder');
    this.toast.show(`Template loaded into the builder`);
  }

  removeTemplate(t: ReportTemplate): void {
    if (this.api) {
      if (this.confirming() !== t.id) { this.confirming.set(t.id!); return; }
      this.confirming.set(null);
      this.store.save(this.store.remove(`report-templates/${t.id}`), () => this.toast.show(`Template removed: ${t.name}`), () => this.readTemplates());
      return;
    }
    this.templates.update((list) => list.filter((x) => x !== t));
    this.toast.show(`Template removed: ${t.name}`);
  }

  // ----- schedules -----
  private blankSchedule(): ScheduleForm {
    return { report: '', format: 'PDF', recipients: null, people: [], ...TIMING };
  }

  saveScheduleForm(): void {
    this.scheduleSubmitted.set(true);
    const f = this.scheduleForm;
    if (this.api) {
      const report = this.sendable().find((r) => r.code === f.report);
      if (report && f.people.length) this.postSchedule(report.code, report.name, f, f.format, f.people, () => this.cancelSchedule());
      return;
    }
    if (!f.report || !f.recipients || f.recipients < 1) return;
    this.addSchedule({ report: f.report, frequency: f.frequency, format: f.format, recipients: f.recipients });
    this.cancelSchedule();
  }

  cancelSchedule(): void {
    this.scheduleForm = this.blankSchedule();
    this.scheduleSubmitted.set(false);
    this.scheduleOpen.set(false);
  }

  private addSchedule(s: Omit<Schedule, 'id' | 'nextRun' | 'active'>): void {
    const id = nextId(this.schedules().map((x) => x.id), 'SCH-', 3);
    this.schedules.update((list) => [{ ...s, id, nextRun: '02 Dec 2026, 06:00', active: true }, ...list]);
    this.toast.show(`Schedule ${id} created for ${s.report}`);
  }

  toggleSchedule(s: Schedule): void {
    if (this.api) {
      this.store.save(this.store.post(`schedules/${s.id}/${s.active ? 'pause' : 'resume'}`), () => this.toast.show(`${s.code} ${s.active ? 'paused' : 'resumed'}`), () => { this.readSchedules(); this.readSummary(); });
      return;
    }
    this.schedules.update((list) => list.map((x) => (x.id === s.id ? { ...x, active: !x.active } : x)));
    this.toast.show(`${s.id} ${s.active ? 'paused' : 'resumed'}`);
  }

  /** Adds me to (or takes me off) the schedule's recipients (api mode) */
  subscribe(s: Schedule, on: boolean): void {
    this.store.save(this.store.post(`schedules/${s.id}/${on ? 'subscribe' : 'unsubscribe'}`), () => this.toast.show(`${on ? 'Subscribed to' : 'Unsubscribed from'} ${s.code ?? s.report}`),
      () => { this.readSchedules(); this.readSummary(); });
  }

  removeSchedule(s: Schedule): void {
    if (this.api) {
      if (this.confirming() !== s.id) { this.confirming.set(s.id); return; }
      this.confirming.set(null);
      this.store.save(this.store.remove(`schedules/${s.id}`), () => this.toast.show(`${s.code} deleted`), () => { this.readSchedules(); this.readSummary(); this.readLists(); });
      return;
    }
    this.schedules.update((list) => list.filter((x) => x.id !== s.id));
    this.toast.show(`${s.id} deleted`);
  }

  // ----- distribution -----
  private blankDistribution(): DistributionForm {
    return { name: '', channel: this.api ? 'Asset360' : 'Email', recipients: null, people: [] };
  }

  editDistribution(d: Distribution): void {
    this.distForm = { ...this.blankDistribution(), name: d.name, people: [...(d.members ?? [])] };
    this.distSubmitted.set(false);
    this.editingList.set(d.id!);
    this.distOpen.set(true);
  }

  removeDistribution(d: Distribution): void {
    if (this.confirming() !== d.id) { this.confirming.set(d.id!); return; }
    this.confirming.set(null);
    this.store.save(this.store.remove(`distribution-lists/${d.id}`), () => this.toast.show(`${d.name} deleted`), () => this.readLists());
  }

  saveDistribution(): void {
    this.distSubmitted.set(true);
    const f = this.distForm;
    if (this.api) {
      if (!f.name.trim() || !f.people.length) return;
      const [id, body] = [this.editingList(), { name: f.name.trim(), members: this.recipients(f.people) }];
      this.store.save(id ? this.store.put(`distribution-lists/${id}`, body) : this.store.post('distribution-lists', body), () => {
        this.toast.show(`Distribution list ${id ? 'saved' : 'added'}: ${body.name}`);
        this.cancelDistribution();
        this.readLists();
        this.readSummary();
      });
      return;
    }
    if (!f.name.trim() || !f.recipients || f.recipients < 1) return;
    this.distributions.update((list) => [{ name: f.name.trim(), channel: f.channel, recipients: f.recipients ?? 0, reports: 0, lastSent: '—' }, ...list]);
    this.toast.show(`Distribution list added: ${f.name.trim()}`);
    this.cancelDistribution();
  }

  cancelDistribution(): void {
    this.distForm = this.blankDistribution();
    this.editingList.set(null);
    this.distSubmitted.set(false);
    this.distOpen.set(false);
  }

  sendNow(d: Distribution): void {
    if (this.api) {
      this.store.save(this.store.post<{ sent: number; notSent: number; error: string | null }>(`distribution-lists/${d.id}/send-now`), (r) =>
        this.toast.show(r.notSent ? `${r.sent} report(s) sent to ${d.name}, ${r.notSent} not: ${r.error ?? 'no data to send'}` : `${r.sent} report(s) sent to ${d.name}`), () => this.readLists());
      return;
    }
    this.distributions.update((list) => list.map((x) => (x === d ? { ...x, lastSent: dateTimeLabel() } : x)));
    this.toast.show(`Reports sent to ${d.name}`);
  }
}
