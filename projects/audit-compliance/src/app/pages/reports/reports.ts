import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Calendar, CalendarClock, CalendarDays, ChartColumn, ChartLine, CircleCheck, CircleX, ClipboardList, Download, EllipsisVertical, Eye, FileText,
  Layers, LayoutGrid, LoaderCircle, LucideAngularModule, LucideIconData, Plus, Scale, Search, Settings, ShieldCheck, Award, TriangleAlert,
  User, UserSearch, Cog, RefreshCw
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num } from '../../kit';
import { AC_CRUMB, Aa2Modal, Aa2Pager, downloadPdf, isoDateLabel, pageRows } from '../asset-audit/aa2-common';
import {
  FREQUENCIES, GROUPS, GroupKey, ME, OVERDUE_ITEMS, Report, ReportStatus, ReportType, ReportsTab, STATUSES, TEMPLATES, TREND_LABELS, TYPES, buildReports
} from './reports.data';
import { sampleDay } from 'shared-ui';
import { AcApi, LIVE, seg, withDefaults } from '../../api/ac-api';

type SentReport = Report & { periodApplies: boolean };
const FILE_TYPES: Record<string, string> = { PDF: 'pdf', Excel: 'xlsx', CSV: 'csv' };

function reportOf(sent: object): Report {
  const r = withDefaults({ owner: '–', schedule: null, nextDue: null } as unknown as SentReport, sent);
  // Registers without dates of their own are reported as they stand on the day
  return { ...r, period: r.periodApplies ? r.period : `As of ${isoDateLabel(r.lastGenerated)}` };
}

const GROUP_ICONS: Record<GroupKey, LucideIconData> = {
  audit: ClipboardList, compliance: ShieldCheck, certification: Award, permit: TriangleAlert, inspection: UserSearch, capa: Cog,
  nc: TriangleAlert, expiry: CalendarDays, analytics: ChartLine
};

const STATUS_TONES: Record<ReportStatus, string> = { Generated: 'green', Scheduled: 'amber', 'In Progress': 'blue', Failed: 'red' };

function todayIso(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

interface GenerateForm {
  name: string;
  group: GroupKey;
  type: ReportType;
  from: string;
  to: string;
}

interface ScheduleForm {
  id: string;
  frequency: string;
  nextDue: string;
  recipients: string;
}

@Component({
  selector: 'ac-reports',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, CartesianChart, Aa2Pager, Aa2Modal],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', '../asset-audit/aa2-common.css', './reports.css'],
  templateUrl: './reports.html'
})
export class AcReportsPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = [AC_CRUMB, { label: 'Reports' }];
  protected readonly icons = {
    ChartColumn, Plus, CalendarClock, Settings, Search, Download, EllipsisVertical, Eye, FileText, LayoutGrid, CircleCheck, LoaderCircle, CircleX,
    Calendar, User, Layers, Scale, RefreshCw
  };
  protected readonly groups = GROUPS;
  protected readonly groupIcons = GROUP_ICONS;
  protected readonly statuses = STATUSES;
  protected readonly types = TYPES;
  protected readonly frequencies = FREQUENCIES;
  protected readonly templates = TEMPLATES;
  protected readonly isoDateLabel = isoDateLabel;
  /** Months of the previewed report that have a rate */
  private readonly liveTrend = computed(() => (this.selected()?.trend ?? []).filter((t) => t.percent !== null));
  protected get trendLabels(): string[] {
    return LIVE ? this.liveLabels() : TREND_LABELS;
  }
  private readonly liveLabels = computed(() => this.liveTrend().map((t) => new Date(`${t.month}-01T00:00:00`).toLocaleDateString('en-GB', { month: 'short' })));

  protected readonly reports = signal<Report[]>(LIVE ? [] : buildReports());

  protected readonly tabs: { key: ReportsTab; label: string; icon: LucideIconData }[] = [
    { key: 'library', label: 'Report Library', icon: Layers },
    { key: 'scheduled', label: 'Scheduled Reports', icon: CalendarClock },
    { key: 'mine', label: 'My Reports', icon: User },
    { key: 'templates', label: 'Report Templates', icon: FileText }
  ];
  protected readonly tab = signal<ReportsTab>('library');

  /* ----- list ----- */
  protected readonly group = signal<GroupKey | 'all'>('all');
  protected readonly search = signal('');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(8);
  protected readonly menuId = signal<string | null>(null);
  protected readonly selectedId = signal(LIVE ? '' : 'RPT-1001');
  /** Whose reports My Reports shows */
  private readonly me = signal(ME);

  constructor() {
    if (!LIVE) return;
    void this.api.read(async () => this.reports.set((await this.api.all<object>('reports')).map(reportOf)));
    void this.api.read(async () => this.me.set((await this.api.get<{ me: string }>('reports/options')).me));
    void this.api.read(() => this.loadConfig());
    effect(() => {
      if (this.modal() === 'settings') untracked(() => void this.api.read(() => this.loadConfig()));
    });
  }

  private async loadConfig(): Promise<void> {
    this.config.set(await this.api.get('reports/settings'));
  }

  /** Puts a report the service answered with in the list, a new one on top */
  private put(sent: object): Report {
    const row = reportOf(sent);
    this.reports.update((rows) => (rows.some((r) => r.id === row.id) ? rows.map((r) => (r.id === row.id ? row : r)) : [row, ...rows]));
    return row;
  }

  private async saveFile(r: Report, format: string): Promise<void> {
    await this.api.download(`reports/${seg(r.id)}/download`, `${r.name.replace(/\W+/g, '-')}.${FILE_TYPES[format] ?? 'pdf'}`, { format });
  }

  /** Reports of the current tab before the category / search / status filters */
  protected readonly tabRows = computed(() => {
    const t = this.tab();
    return this.reports().filter((r) => (t === 'scheduled' ? !!r.schedule : t === 'mine' ? r.owner === this.me() : true));
  });
  protected readonly groupCounts = computed(() => {
    const m = new Map<string, number>();
    for (const r of this.tabRows()) m.set(r.group, (m.get(r.group) ?? 0) + 1);
    return m;
  });
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const g = this.group();
    return this.tabRows().filter((r) =>
      (g === 'all' || r.group === g) &&
      (this.status() === 'All' || r.status === this.status()) &&
      (!q || `${r.name} ${r.id} ${this.groupOf(r.group).tag} ${r.type}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly listTitle = computed(() => {
    const g = this.group();
    const base = g === 'all' ? ({ library: 'All Reports', scheduled: 'Scheduled Reports', mine: 'My Reports', templates: '' })[this.tab()] : this.groupOf(g).label;
    return `${base} (${this.filtered().length})`;
  });

  protected readonly selected = computed<Report | null>(() => this.reports().find((r) => r.id === this.selectedId()) ?? this.paged()[0] ?? null);

  /* ----- KPIs ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.reports();
    const monthStart = LIVE ? `${todayIso().slice(0, 7)}-01` : sampleDay(-24);
    const thisMonth = rows.filter((r) => r.lastGenerated >= monthStart).length;
    const dues = rows.map((r) => r.nextDue).filter((d): d is string => !!d).sort();
    const next = LIVE ? dues.find((d) => d >= todayIso()) : dues[0];
    // Live: scheduled reports whose day has passed
    const overdue = LIVE ? dues.filter((d) => d < todayIso()).length : OVERDUE_ITEMS;
    return [
      { label: 'Total Reports', value: num(rows.length), icon: ClipboardList, tone: 'purple' },
      { label: 'Scheduled Reports', value: num(rows.filter((r) => r.schedule).length), icon: CircleCheck, tone: 'green' },
      { label: 'Generated (This Month)', value: num(thisMonth), icon: FileText, tone: 'purple' },
      { label: 'Overdue Items', value: num(overdue), icon: TriangleAlert, tone: 'red' },
      { label: 'Next Report Due', value: next ? isoDateLabel(next) : '–', icon: CalendarDays, tone: 'purple' }
    ];
  });

  /* ----- preview ----- */
  protected readonly previewPct = computed(() => {
    const p = this.selected()?.preview;
    return p && p.compliant + p.nonCompliant ? Math.floor((p.compliant / (p.compliant + p.nonCompliant)) * 100) : 0;
  });
  /** "–" when nothing could be judged */
  protected readonly previewText = computed(() => {
    const p = this.selected()?.preview;
    return LIVE && p && !(p.compliant + p.nonCompliant) ? '–' : `${this.previewPct()}%`;
  });
  protected readonly previewSlices = computed(() => {
    const p = this.selected()?.preview;
    if (!p) return [];
    return [
      { name: 'Compliant', value: p.compliant, color: '#16a34a' },
      { name: 'In Progress', value: p.inProgress, color: '#fbbf24' },
      { name: 'Non-Compliant', value: p.nonCompliant, color: '#ef4444' },
      { name: 'Not Applicable', value: p.na, color: '#a3a3ad' }
    ];
  });
  protected readonly trendSeries = computed(() => {
    const pct = this.previewPct();
    return [{ name: 'Compliance %', color: '#6d28d9', type: 'line' as const, area: true, values: LIVE ? this.liveTrend().map((t) => t.percent!) : [-6, -3, -2, -1.5, -0.5, 0].map((d) => Math.max(0, pct + d)) }];
  });
  protected readonly trendMin = computed(() => Math.max(0, Math.floor((Math.min(this.previewPct(), ...(LIVE ? this.liveTrend().map((t) => t.percent!) : [])) - 12) / 5) * 5));
  protected readonly pctFormat = (v: number) => `${v}%`;

  /* ----- modals ----- */
  protected readonly modal = signal<'generate' | 'schedule' | 'settings' | 'full' | 'delete' | null>(null);
  protected readonly genForm = signal<GenerateForm>(this.emptyGen());
  protected readonly schedForm = signal<ScheduleForm>({ id: 'RPT-1001', frequency: 'Weekly', nextDue: sampleDay(7), recipients: LIVE ? '' : 'compliance@asset360.local' });
  protected readonly config = signal({ format: 'PDF', logo: true, emailOnGenerate: true, keep: '12 months' });
  protected readonly deleteId = signal<string | null>(null);

  protected groupOf(key: GroupKey) {
    return GROUPS.find((g) => g.key === key)!;
  }

  protected statusTone(s: ReportStatus): string {
    return STATUS_TONES[s];
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setGroup(g: GroupKey | 'all'): void {
    this.group.set(g);
    this.page.set(1);
  }

  protected setTab(t: ReportsTab): void {
    this.tab.set(t);
    this.page.set(1);
    this.group.set('all');
  }

  protected select(r: Report): void {
    this.selectedId.set(r.id);
    this.menuId.set(null);
  }

  private update(id: string, change: (r: Report) => Report): void {
    this.reports.update((rows) => rows.map((r) => (r.id === id ? change(r) : r)));
  }

  protected download(r: Report): void {
    this.menuId.set(null);
    if (r.status === 'In Progress' || r.status === 'Failed') {
      this.toast.show(`${r.name} has no generated file yet – generate it first`);
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        await this.saveFile(r, this.config().format);
        return `${r.name} downloaded`;
      });
      return;
    }
    downloadPdf(r.name.replace(/\W+/g, '-'), r.name, this.reportLines(r));
    this.toast.show(`Downloading ${r.name}`);
  }

  protected generateNow(r: Report): void {
    this.menuId.set(null);
    if (LIVE) {
      void this.api.run(async () => {
        this.put(await this.api.post<object>(`reports/${seg(r.id)}/generate`));
        this.selectedId.set(r.id);
        return `${r.name} generated on ${dateLabel()}`;
      });
      return;
    }
    this.update(r.id, (x) => ({ ...x, status: 'Generated', lastGenerated: todayIso() }));
    this.selectedId.set(r.id);
    this.toast.show(`${r.name} generated on ${dateLabel()}`);
  }

  protected unschedule(r: Report): void {
    this.menuId.set(null);
    if (LIVE) {
      void this.api.run(async () => {
        this.put((await this.api.delete(`reports/${seg(r.id)}/schedule`)) as object);
        return `Schedule removed from ${r.name}`;
      });
      return;
    }
    this.update(r.id, (x) => ({ ...x, schedule: null, nextDue: null, status: x.status === 'Scheduled' ? 'Generated' : x.status }));
    this.toast.show(`Schedule removed from ${r.name}`);
  }

  protected askDelete(r: Report): void {
    this.menuId.set(null);
    this.deleteId.set(r.id);
    this.modal.set('delete');
  }

  protected confirmDelete(): void {
    const id = this.deleteId();
    const r = this.reports().find((x) => x.id === id);
    if (LIVE) {
      if (!r) return;
      void this.api.run(async () => {
        await this.api.delete(`reports/${seg(r.id)}`);
        this.reports.update((rows) => rows.filter((x) => x.id !== r.id));
        this.modal.set(null);
        return `${r.name} deleted`;
      });
      return;
    }
    this.reports.update((rows) => rows.filter((x) => x.id !== id));
    this.modal.set(null);
    if (r) this.toast.show(`${r.name} deleted`);
  }

  protected deleteName(): string {
    return this.reports().find((x) => x.id === this.deleteId())?.name ?? '';
  }

  /* Generate */
  private emptyGen(): GenerateForm {
    return { name: '', group: 'compliance', type: 'Summary', from: sampleDay(-24), to: todayIso() };
  }

  protected openGenerate(t?: { name: string; group: GroupKey; type: ReportType }): void {
    this.genForm.set({ ...this.emptyGen(), ...(t ? { name: `${t.name} Report`, group: t.group, type: t.type } : {}) });
    this.modal.set('generate');
  }

  protected patchGen<K extends keyof GenerateForm>(key: K, value: GenerateForm[K]): void {
    this.genForm.update((f) => ({ ...f, [key]: value }));
  }

  protected saveGenerate(): void {
    const f = this.genForm();
    if (!f.name.trim()) {
      this.toast.show('Report name is required');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const made = this.put(await this.api.post<object>('reports', { ...f, name: f.name.trim() }));
        this.selectedId.set(made.id);
        this.setTab('library');
        this.modal.set(null);
        return `${made.name} generated`;
      });
      return;
    }
    const max = this.reports().reduce((m, r) => Math.max(m, Number(r.id.replace(/\D/g, '')) || 0), 0);
    const i = this.reports().length;
    const report: Report = {
      id: `RPT-${max + 1}`, name: f.name.trim(), group: f.group, type: f.type, lastGenerated: todayIso(), status: 'Generated', schedule: null, nextDue: null,
      owner: ME, period: `${isoDateLabel(f.from)} – ${isoDateLabel(f.to)}`,
      preview: { compliant: 200 + ((i * 37) % 180), inProgress: 10 + ((i * 7) % 30), nonCompliant: 5 + ((i * 11) % 25), na: 3 + (i % 7) }
    };
    this.reports.update((rows) => [report, ...rows]);
    this.selectedId.set(report.id);
    this.tab.set('library');
    this.group.set('all');
    this.page.set(1);
    this.modal.set(null);
    this.toast.show(`${report.name} generated`);
  }

  /* Schedule */
  protected openSchedule(r?: Report): void {
    this.menuId.set(null);
    const target = r ?? this.selected();
    if (!target && !this.reports().length) return this.toast.show('Generate a report first');
    this.schedForm.set({
      id: target?.id ?? this.reports()[0].id, frequency: target?.schedule ?? 'Weekly', nextDue: target?.nextDue ?? sampleDay(7), recipients: LIVE ? target?.recipients ?? '' : 'compliance@asset360.local'
    });
    this.modal.set('schedule');
  }

  protected patchSched<K extends keyof ScheduleForm>(key: K, value: ScheduleForm[K]): void {
    this.schedForm.update((f) => ({ ...f, [key]: value }));
  }

  protected saveSchedule(): void {
    const f = this.schedForm();
    if (!f.nextDue || !f.recipients.trim()) {
      this.toast.show('Next run date and recipients are required');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const saved = this.put(await this.api.put<object>(`reports/${seg(f.id)}/schedule`, f));
        this.modal.set(null);
        return `${saved.name}: ${f.frequency.toLowerCase()} schedule from ${isoDateLabel(f.nextDue)} saved`;
      });
      return;
    }
    this.update(f.id, (r) => ({ ...r, schedule: f.frequency, nextDue: f.nextDue, status: r.status === 'Generated' ? 'Scheduled' : r.status }));
    this.modal.set(null);
    const r = this.reports().find((x) => x.id === f.id);
    this.toast.show(`${r?.name} scheduled ${f.frequency.toLowerCase()} from ${isoDateLabel(f.nextDue)}`);
  }

  /* Settings */
  protected patchConfig(key: 'format' | 'logo' | 'emailOnGenerate' | 'keep', value: string | boolean): void {
    this.config.update((c) => ({ ...c, [key]: value }));
  }

  protected saveConfig(): void {
    if (LIVE) {
      void this.api.run(async () => {
        this.config.set(await this.api.put('reports/settings', this.config()));
        this.modal.set(null);
        return 'Report settings saved';
      });
      return;
    }
    this.modal.set(null);
    this.toast.show('Report settings saved');
  }

  /* Preview / export */
  private reportLines(r: Report): string[] {
    const p = r.preview;
    return [
      `Report ID: ${r.id}`, `Category: ${this.groupOf(r.group).tag}`, `Type: ${r.type}`, `Period: ${r.period}`,
      `Last generated: ${isoDateLabel(r.lastGenerated)}`, `Owner: ${r.owner}`, '',
      `Compliant: ${p.compliant}`, `In Progress: ${p.inProgress}`, `Non-Compliant: ${p.nonCompliant}`, `Not Applicable: ${p.na}`,
      `Compliance rate: ${Math.floor((p.compliant / (p.compliant + p.nonCompliant)) * 100)}%`, '',
      'Compliance trend (last 6 months):',
      ...this.trendLabels.map((m, i) => `  ${m}: ${this.trendSeries()[0].values[i]}%`),
      '', 'Generated by Asset360 - Audit & Compliance'
    ];
  }

  protected exportPreview(): void {
    const r = this.selected();
    if (!r) return;
    if (LIVE) {
      void this.api.run(async () => {
        await this.saveFile(r, 'PDF');
        return `${r.name} exported as PDF`;
      });
      return;
    }
    downloadPdf(r.name.replace(/\W+/g, '-'), r.name, this.reportLines(r));
    this.toast.show(`${r.name} exported as PDF`);
  }

  protected exportList(): void {
    if (LIVE) {
      const codes = this.filtered().map((r) => r.id);
      void this.api.run(async () => {
        await this.api.exportRows('reports/export', 'audit-compliance-reports.csv', codes);
        return `${codes.length} reports exported`;
      });
      return;
    }
    downloadCsv('audit-compliance-reports', ['Report ID', 'Report Name', 'Category', 'Type', 'Last Generated', 'Status', 'Schedule', 'Next Due', 'Owner'],
      this.filtered().map((r) => [r.id, r.name, this.groupOf(r.group).tag, r.type, isoDateLabel(r.lastGenerated), r.status, r.schedule ?? '', r.nextDue ? isoDateLabel(r.nextDue) : '', r.owner]));
    this.toast.show(`${this.filtered().length} reports exported`);
  }
}
