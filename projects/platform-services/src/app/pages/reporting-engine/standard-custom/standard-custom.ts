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
import { EngineTab, MODULE_PILL, REPORTING_CRUMBS, REPORT_MODULES, ReportModule, SpsEngineTabs } from '../reporting-common';
import {
  BUILDER_STEPS, CHART_KINDS, ChartKind, DATA_SOURCES, DATE_RANGES, DISTRIBUTIONS, Distribution, FIELDS, FORMATS, FREQUENCIES, FilterRule, GROUP_BYS,
  GROUP_DATA, GroupBy, MODULE_METRIC, OPERATORS, REPORTS, ReportKind, ReportRow, ReportTemplate, ReportType, SCHEDULES, SUMMARIES, Schedule, TEMPLATES
} from './standard-custom.data';

interface BuilderForm {
  name: string;
  description: string;
  module: ReportModule | '';
  kind: ReportKind;
  source: string;
  dateRange: string;
  includeArchived: boolean;
  fields: string[];
  filters: FilterRule[];
  groupBy: GroupBy;
  summary: string;
  chart: ChartKind;
  showTable: boolean;
  frequency: string;
  format: string;
  recipients: string;
}

interface PreviewRow { label: string; value: number; records: number; }
interface Preview { title: string; metric: string; chart: ChartKind; showTable: boolean; rows: PreviewRow[]; overall: number; generatedAt: string; }

interface ScheduleForm { report: string; frequency: Schedule['frequency']; format: string; recipients: number | null; }
interface DistributionForm { name: string; channel: Distribution['channel']; recipients: number | null; }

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
  recipients: ''
});

/** Builds the preview snapshot from the builder settings */
function buildPreview(f: BuilderForm): Preview {
  const module = (f.module || 'Assets') as ReportModule;
  const metric = MODULE_METRIC[module];
  const shrink = Math.pow(0.85, f.filters.filter((r) => r.value.trim()).length - 1);
  const rows = GROUP_DATA[f.groupBy].map((r) => ({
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
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart, DonutChart],
  templateUrl: './standard-custom.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './standard-custom.css']
})
export class StandardCustomPage {
  private readonly toast = inject(Toast);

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
  protected readonly modules = REPORT_MODULES;
  protected readonly modulePill = MODULE_PILL;
  protected readonly steps = BUILDER_STEPS;
  protected readonly sources = DATA_SOURCES;
  protected readonly allFields = FIELDS;
  protected readonly operators = OPERATORS;
  protected readonly dateRanges = DATE_RANGES;
  protected readonly groupBys = GROUP_BYS;
  protected readonly summaries = SUMMARIES;
  protected readonly chartKinds = CHART_KINDS;
  protected readonly frequencies = FREQUENCIES;
  protected readonly formats = FORMATS;
  protected readonly kinds: ReportKind[] = ['Tabular', 'Summary', 'Analytical'];
  protected readonly channels: Distribution['channel'][] = ['Email', 'Microsoft Teams', 'SFTP', 'Webhook'];
  protected readonly num = num;

  readonly tab = signal('standard');

  // ===== Report library =====
  readonly reports = signal<ReportRow[]>(REPORTS.map((r) => ({ ...r })));
  readonly libType = signal<ReportType>('Standard');
  readonly search = signal('');
  readonly moduleFilter = signal('');
  readonly page = signal(1);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);

  readonly standardCount = computed(() => this.reports().filter((r) => r.type === 'Standard').length);
  readonly customCount = computed(() => this.reports().filter((r) => r.type === 'Custom').length);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.reports().filter((r) =>
      r.type === this.libType() && (!this.moduleFilter() || r.module === this.moduleFilter()) && (!q || `${r.name} ${r.module}`.toLowerCase().includes(q)));
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  readonly pageRows = computed(() => this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  readonly pageNumbers = computed(() => {
    const start = Math.max(1, Math.min(this.page() - 2, this.pageCount() - 4));
    return Array.from({ length: Math.min(5, this.pageCount()) }, (_, i) => start + i);
  });
  readonly showingFrom = computed(() => (this.filtered().length ? (this.page() - 1) * PAGE_SIZE + 1 : 0));
  readonly showingTo = computed(() => Math.min(this.page() * PAGE_SIZE, this.filtered().length));
  readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));

  // ===== Schedules / distribution / templates =====
  readonly schedules = signal<Schedule[]>(SCHEDULES.map((s) => ({ ...s })));
  readonly distributions = signal<Distribution[]>(DISTRIBUTIONS.map((d) => ({ ...d })));
  readonly templates = signal<ReportTemplate[]>(TEMPLATES.map((t) => ({ ...t })));
  readonly customSearch = signal('');
  readonly customRows = computed(() => {
    const q = this.customSearch().trim().toLowerCase();
    return this.reports().filter((r) => r.type === 'Custom' && (!q || `${r.name} ${r.module} ${r.owner}`.toLowerCase().includes(q)));
  });

  readonly kpis = computed<Kpi[]>(() => {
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
  builder: BuilderForm = blankBuilder();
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
  distForm: DistributionForm = { name: '', channel: 'Email', recipients: null };

  // ----- library -----
  setLibType(t: ReportType): void {
    this.libType.set(t);
    this.page.set(1);
  }

  setSearch(v: string): void {
    this.search.set(v);
    this.page.set(1);
  }

  setModule(v: string): void {
    this.moduleFilter.set(v);
    this.page.set(1);
  }

  goPage(p: number): void {
    this.page.set(Math.min(this.pageCount(), Math.max(1, p)));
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
    const rows = this.reports().filter((r) => this.checked().has(r.id));
    downloadCsv('selected-reports', ['ID', 'Report Name', 'Module', 'Type', 'Owner', 'Updated', 'Runs'], rows.map((r) => [r.id, r.name, r.module, r.type, r.owner, r.updated, r.runs]));
    this.toast.show(`${rows.length} report(s) exported`);
  }

  /** Eye icon / "Open in Builder": loads the report into the builder and refreshes the preview */
  openReport(r: ReportRow): void {
    this.menuFor.set(null);
    this.builder = {
      ...blankBuilder(),
      name: r.name,
      description: `${r.type} report from ${r.module}`,
      module: r.module,
      source: DATA_SOURCES[r.module][0],
      fields: FIELDS[r.module].slice(0, 5),
      filters: []
    };
    this.step.set(0);
    this.preview.set(buildPreview(this.builder));
    this.toast.show(`Preview loaded: ${r.name}`);
  }

  duplicate(r: ReportRow): void {
    this.menuFor.set(null);
    const copy: ReportRow = { ...r, id: nextId(this.reports().map((x) => x.id), 'RPT-', 4), name: `${r.name} (Copy)`, type: 'Custom', owner: 'Demo Admin', updated: '01 Dec 2026', runs: 0 };
    this.reports.update((list) => [copy, ...list]);
    this.toast.show(`Custom copy created: ${copy.name}`);
  }

  remove(r: ReportRow): void {
    this.menuFor.set(null);
    this.reports.update((list) => list.filter((x) => x.id !== r.id));
    const next = new Set(this.checked());
    next.delete(r.id);
    this.checked.set(next);
    this.goPage(this.page());
    this.toast.show(`${r.name} deleted`);
  }

  runReport(r: ReportRow): void {
    this.reports.update((list) => list.map((x) => (x.id === r.id ? { ...x, runs: x.runs + 1 } : x)));
    this.toast.show(`${r.name} queued to run`);
  }

  // ----- builder -----
  get detailsInvalid(): boolean {
    return !this.builder.name.trim() || !this.builder.module;
  }

  moduleChanged(m: ReportModule | ''): void {
    this.builder.module = m;
    if (!m) return;
    this.builder.source = DATA_SOURCES[m][0];
    this.builder.fields = FIELDS[m].slice(0, 5);
    this.builder.filters = [];
  }

  fieldsFor(): string[] {
    return this.builder.module ? FIELDS[this.builder.module] : [];
  }

  toggleField(f: string): void {
    const has = this.builder.fields.includes(f);
    this.builder.fields = has ? this.builder.fields.filter((x) => x !== f) : [...this.builder.fields, f];
  }

  addFilter(): void {
    this.builder.filters = [...this.builder.filters, { field: this.fieldsFor()[0] ?? '', operator: 'equals', value: '' }];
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
    if (!this.builder.fields.length) {
      this.step.set(2);
      this.toast.show('Select at least one field');
      return false;
    }
    return true;
  }

  generate(): void {
    if (!this.validateBuilder()) return;
    this.preview.set(buildPreview(this.builder));
    this.toast.show(`Report generated: ${this.builder.name}`);
  }

  saveTemplate(): void {
    if (!this.validateBuilder()) return;
    const t: ReportTemplate = { name: this.builder.name.trim(), module: this.builder.module as ReportModule, kind: this.builder.kind, fields: this.builder.fields.length, createdBy: 'Demo Admin' };
    this.templates.update((list) => [t, ...list.filter((x) => x.name !== t.name)]);
    this.toast.show(`Template saved: ${t.name}`);
  }

  resetBuilder(): void {
    this.builder = blankBuilder();
    this.builderSubmitted.set(false);
    this.step.set(0);
    this.preview.set(buildPreview(this.builder));
  }

  /** Step 7: adds a schedule for the report being built */
  scheduleBuilt(): void {
    if (!this.validateBuilder()) return;
    const recipients = this.builder.recipients.split(/[,;]/).map((s) => s.trim()).filter(Boolean);
    if (!recipients.length) {
      this.toast.show('Add at least one recipient');
      return;
    }
    this.addSchedule({ report: this.builder.name.trim(), frequency: this.builder.frequency as Schedule['frequency'], format: this.builder.format, recipients: recipients.length });
  }

  useTemplate(t: ReportTemplate): void {
    this.builder = { ...blankBuilder(), name: t.name, description: `Based on template “${t.name}”`, module: t.module, kind: t.kind, source: DATA_SOURCES[t.module][0], fields: FIELDS[t.module].slice(0, t.fields), filters: [] };
    this.step.set(0);
    this.preview.set(buildPreview(this.builder));
    this.tab.set('builder');
    this.toast.show(`Template loaded into the builder`);
  }

  removeTemplate(t: ReportTemplate): void {
    this.templates.update((list) => list.filter((x) => x !== t));
    this.toast.show(`Template removed: ${t.name}`);
  }

  // ----- schedules -----
  private blankSchedule(): ScheduleForm {
    return { report: '', frequency: 'Weekly', format: 'PDF', recipients: null };
  }

  saveScheduleForm(): void {
    this.scheduleSubmitted.set(true);
    const f = this.scheduleForm;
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
    this.schedules.update((list) => list.map((x) => (x.id === s.id ? { ...x, active: !x.active } : x)));
    this.toast.show(`${s.id} ${s.active ? 'paused' : 'resumed'}`);
  }

  removeSchedule(s: Schedule): void {
    this.schedules.update((list) => list.filter((x) => x.id !== s.id));
    this.toast.show(`${s.id} deleted`);
  }

  // ----- distribution -----
  saveDistribution(): void {
    this.distSubmitted.set(true);
    const f = this.distForm;
    if (!f.name.trim() || !f.recipients || f.recipients < 1) return;
    this.distributions.update((list) => [{ name: f.name.trim(), channel: f.channel, recipients: f.recipients ?? 0, reports: 0, lastSent: '—' }, ...list]);
    this.toast.show(`Distribution list added: ${f.name.trim()}`);
    this.cancelDistribution();
  }

  cancelDistribution(): void {
    this.distForm = { name: '', channel: 'Email', recipients: null };
    this.distSubmitted.set(false);
    this.distOpen.set(false);
  }

  sendNow(d: Distribution): void {
    this.distributions.update((list) => list.map((x) => (x === d ? { ...x, lastSent: dateTimeLabel() } : x)));
    this.toast.show(`Reports sent to ${d.name}`);
  }
}
