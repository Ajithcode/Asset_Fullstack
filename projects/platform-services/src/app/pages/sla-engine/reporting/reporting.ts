import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Calendar, ChartColumn, ChartPie, CircleCheck, Download, EllipsisVertical, FileSpreadsheet, FileText, Hourglass, Layers, LucideAngularModule,
  Target, Timer, TriangleAlert
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, initials, nextId, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaPriorityBars, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import { rangeDates, reportKindToApi } from '../common/sla-api';
import { BUSINESS_SERVICES, COMPLIANCE_BY_PRIORITY, COMPLIANCE_TRENDS, changeText, hoursText, percentMin, percentText } from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
import { SlaStore } from '../common/sla-store';
import {
  AGING_ROWS, BREACHES_BY_SERVICE, BREACH_AXIS, CURRENT_USER, REPORT_FORMATS, REPORT_KPIS, REPORT_TYPES, RecentReport, ReportFormat, ReportKind,
  ReportType, SEED_RECENT, SERVICE_TOTALS, STANDARD_REPORTS, StandardReport
} from './reporting.data';

interface CustomForm {
  name: string;
  type: ReportType | '';
  /** null: all of them */
  services: string[] | null;
  range: string;
  format: ReportFormat;
}

const EMPTY_CUSTOM: CustomForm = { name: '', type: '', services: null, range: '30d', format: 'PDF' };
const BAR_COLORS = BREACHES_BY_SERVICE.map((b) => b.color);

@Component({
  selector: 'sps-sla-reporting',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart, SlaTabs, SlaRange, SlaExport, SlaPriorityBars, SlaConfig],
  templateUrl: './reporting.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/sla-common.css', './reporting.css']
})
export class ReportingPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(SlaStore);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Reporting' }
  ];
  protected readonly icons = { Calendar, ChartColumn, ChartPie, Download, EllipsisVertical, FileSpreadsheet, FileText, Layers, Target };
  /** Headline figures of the period */
  protected readonly k = computed(() => {
    if (!this.store.api) return REPORT_KPIS;
    const now = this.store.overview()?.status;
    return {
      compliance: percentText(now?.compliancePercent), delta: changeText(now?.compliancePercent, this.store.overview()?.previous.compliancePercent, 'pts'), within: now?.withinSla ?? 0,
      breaches: now?.breached ?? 0, atRisk: now?.atRisk ?? 0, avgResolution: hoursText(now?.averageResolutionHours), total: now?.total ?? 0
    };
  });
  protected readonly num = num;
  protected readonly initials = initials;
  protected readonly breachesByService = computed(() => (this.store.api
    ? (this.store.overview()?.byBusinessService ?? []).map((b) => ({ service: b.label, value: b.breached })).sort((a, b) => b.value - a.value)
      .map((b, i) => ({ ...b, color: BAR_COLORS[Math.min(i, BAR_COLORS.length - 1)]! }))
    : BREACHES_BY_SERVICE));
  protected readonly breachAxis = computed(() => {
    if (!this.store.api) return BREACH_AXIS;
    const step = Math.max(1, Math.ceil(Math.max(0, ...this.breachesByService().map((b) => b.value)) / 4));
    return [0, 1, 2, 3, 4].map((n) => n * step);
  });
  protected readonly axisMax = computed(() => this.breachAxis().at(-1)!);
  protected readonly byPriority = computed<{ priority: string; value: number }[]>(() => (this.store.api
    ? (this.store.overview()?.byPriority ?? []).map((p) => ({ priority: p.label, value: p.compliancePercent ?? 0 })) : COMPLIANCE_BY_PRIORITY));
  protected readonly standard = STANDARD_REPORTS;
  protected readonly services = this.store.services;
  protected readonly ranges = this.store.ranges;
  protected readonly formats = REPORT_FORMATS;
  protected readonly reportTypes = REPORT_TYPES.map((r) => r.type);
  protected readonly exportOptions: ExportOption[] = [
    { key: 'recent', label: 'Recent reports list (CSV)' },
    { key: 'summary', label: 'SLA summary (CSV)' },
    { key: 'trend', label: 'Compliance trend (CSV)' }
  ];

  protected readonly view = signal<SlaView | null>(null);
  protected readonly range = signal('30d');

  protected readonly kpis = computed<Kpi[]>(() => [
    { label: 'SLA Compliance', value: this.k().compliance, icon: Target, tone: 'white', delta: this.k().delta, deltaGood: !this.k().delta?.startsWith('-') },
    { label: 'Within SLA', value: num(this.k().within), icon: CircleCheck, tone: 'white' },
    { label: 'Breaches', value: num(this.k().breaches), icon: TriangleAlert, tone: 'white' },
    { label: 'At Risk', value: num(this.k().atRisk), icon: Hourglass, tone: 'white' },
    { label: 'Avg. Resolution Time', value: this.k().avgResolution, icon: Timer, tone: 'white' },
    { label: 'Total Records', value: num(this.k().total), icon: ChartColumn, tone: 'white' }
  ]);

  // ===== Charts =====
  protected readonly trend = computed(() => (this.store.api ? this.store.complianceTrend() : COMPLIANCE_TRENDS[this.range()] ?? COMPLIANCE_TRENDS['30d']!));
  protected readonly trendMin = computed(() => percentMin(this.trend().values));
  protected readonly trendSeries = computed(() => [{ name: 'SLA Compliance', values: this.trend().values, color: RA_COLORS.purple, type: 'line' as const, area: true }]);
  protected readonly latest = computed(() => percentText(this.trend().values.at(-1)));
  protected readonly pctFmt = (v: number) => `${v}%`;
  protected readonly statusSlices = computed(() => [
    { name: 'Within SLA', value: this.k().within, color: '#16a34a' },
    { name: 'Breached', value: this.k().breaches, color: RA_COLORS.red },
    { name: 'At Risk', value: this.k().atRisk, color: '#f5c542' }
  ]);
  protected readonly share = (v: number) => pct((v / Math.max(1, this.k().total)) * 100);

  // ===== Generate report =====
  protected readonly genTab = signal<'standard' | 'custom'>('standard');
  protected readonly custom = signal<CustomForm>({ ...EMPTY_CUSTOM });
  protected readonly picked = computed(() => this.custom().services ?? this.services());
  protected readonly customSubmitted = signal(false);
  protected readonly customErrors = computed(() => {
    const f = this.custom();
    return {
      name: !f.name.trim() ? 'Report name is required' : '',
      type: !f.type ? 'Select a report type' : '',
      services: !this.picked().length ? 'Select at least one business service' : ''
    };
  });

  patchCustom(patch: Partial<CustomForm>): void {
    this.custom.update((f) => ({ ...f, ...patch }));
  }

  toggleService(s: string): void {
    const cur = this.picked();
    this.patchCustom({ services: cur.includes(s) ? cur.filter((x) => x !== s) : [...cur, s] });
  }

  generateStandard(r: StandardReport): void {
    if (this.store.api) {
      return this.store.generate({ type: reportKindToApi(r.kind), ...rangeDates(this.range()), format: 'CSV', name: `${r.name.replace(' Report', '')} – ${this.periodName()}` }, this.generated);
    }
    const report = this.addRecent(`${r.name.replace(' Report', '')} – ${this.periodName()}`, r.type, r.kind, this.periodOf(this.range()), 'CSV');
    this.download(report);
  }

  generateCustom(): void {
    this.customSubmitted.set(true);
    const e = this.customErrors();
    if (e.name || e.type || e.services) return;
    const f = this.custom();
    const kind = REPORT_TYPES.find((t) => t.type === f.type)?.kind ?? 'compliance';
    if (this.store.api) {
      // Every service ticked means all records, also those of a service that isn't in the list
      const some = this.services().some((s) => !this.picked().includes(s)) ? this.picked() : undefined;
      return this.store.generate({ type: reportKindToApi(kind), ...rangeDates(f.range), format: f.format, name: f.name.trim(), businessServices: some }, (run) => {
        this.generated(run);
        this.resetCustom();
      });
    }
    const report = this.addRecent(f.name.trim(), f.type || 'Compliance', kind, this.periodOf(f.range), f.format);
    this.download(report, this.picked());
    this.resetCustom();
  }

  private readonly generated = (run: { name: string }): void => this.toast.show(`"${run.name}" generated`);

  resetCustom(): void {
    this.custom.set({ ...EMPTY_CUSTOM });
    this.customSubmitted.set(false);
  }

  // ===== Recent reports =====
  private readonly samples = signal<RecentReport[]>(SEED_RECENT.map((r) => ({ ...r })));
  protected readonly recent = computed(() => (this.store.api ? this.store.recentRuns() : this.samples()));
  protected readonly menuFor = signal<string | null>(null);
  protected readonly typeTone: Record<ReportType, string> = { Compliance: 'green', Breach: 'rose', Performance: 'lilac', Aging: 'amber' };

  regenerate(r: RecentReport): void {
    this.menuFor.set(null);
    if (this.store.api) return this.store.regenerate(r.id, this.generated);
    this.download(this.addRecent(r.name, r.type, r.kind, r.period, r.format));
  }

  remove(r: RecentReport): void {
    this.menuFor.set(null);
    if (this.store.api) return this.store.removeRun(r.id, () => this.toast.show(`"${r.name}" removed`));
    this.samples.update((list) => list.filter((x) => x.id !== r.id));
    this.toast.show(`"${r.name}" removed`);
  }

  /** The generated file; for the sample reports a CSV of the sample data */
  download(r: RecentReport, services: string[] = BUSINESS_SERVICES): void {
    if (this.store.api) return this.store.download(r.id, () => this.toast.show(`"${r.name}" downloaded`));
    const { headers, rows } = this.reportData(r.kind, services);
    downloadCsv(r.name.toLowerCase().replace(/[^a-z0-9]+/g, '-'), headers, rows);
    this.toast.show(`"${r.name}" downloaded`);
  }

  exportCsv(key: string): void {
    if (key === 'trend') {
      const t = this.trend();
      downloadCsv('sla-compliance-trend', ['Period', 'Compliance %'], t.labels.map((l, i) => [l, t.values[i] ?? '']));
    } else if (key === 'summary') {
      downloadCsv('sla-summary', ['Metric', 'Value'], [
        ['Period', this.rangeLabel(this.range())], ['SLA Compliance', this.k().compliance], ['Within SLA', this.k().within], ['Breaches', this.k().breaches],
        ['At Risk', this.k().atRisk], ['Avg. Resolution Time', this.k().avgResolution], ['Total Records', this.k().total]
      ]);
    } else {
      downloadCsv('sla-recent-reports', ['Report Name', 'Type', 'Period', 'Generated On', 'Generated By', 'Format'], this.recent().map((r) => [r.name, r.type, r.period, r.generatedOn, r.generatedBy, r.format]));
    }
    this.toast.show('Export downloaded');
  }

  setRange(key: string): void {
    this.range.set(key);
    if (this.store.api) this.store.setRange(key);
    this.toast.show(`Showing ${this.rangeLabel(key)}`);
  }

  constructor() {
    this.store.open(['runs'], this.range());
  }

  // ===== Helpers =====
  private rangeLabel(key: string): string {
    return this.ranges.find((r) => r.key === key)?.label ?? key;
  }

  private addRecent(name: string, type: ReportType, kind: ReportKind, period: string, format: ReportFormat): RecentReport {
    const now = new Date();
    const report: RecentReport = {
      id: nextId(this.recent().map((r) => r.id), 'RPT-', 3),
      name, type, kind, period, format,
      generatedOn: `${now.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })} ${now.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`,
      generatedBy: CURRENT_USER
    };
    this.samples.update((list) => [report, ...list]);
    return report;
  }

  /** "Last 30 Days (28 Oct – 27 Nov 2026)" → "28 Oct – 27 Nov 2026" */
  private periodOf(key: string): string {
    return this.rangeLabel(key).replace(/^.*\(|\)$/g, '');
  }

  private periodName(): string {
    return this.rangeLabel(this.range()).replace(/\s*\(.*$/, '');
  }

  private reportData(kind: ReportKind, services: string[]): { headers: string[]; rows: (string | number)[][] } {
    const svc = BREACHES_BY_SERVICE.filter((b) => services.includes(b.service));
    switch (kind) {
      case 'breach':
        return { headers: ['Business Service', 'Breaches', 'Share of Breaches %'], rows: svc.map((b) => [b.service, b.value, ((b.value / REPORT_KPIS.breaches) * 100).toFixed(1)]) };
      case 'performance':
      case 'priority':
        return { headers: ['Priority', 'Compliance %'], rows: COMPLIANCE_BY_PRIORITY.map((p) => [p.priority, p.value]) };
      case 'aging':
        return { headers: ['Aging Bucket', 'Open Items'], rows: AGING_ROWS.map((a) => [a.bucket, a.open]) };
      case 'service':
      case 'compliance':
      default: {
        const rows = svc.map((b) => {
          const total = SERVICE_TOTALS[b.service] ?? 0;
          return [b.service, total, total - b.value, b.value, total ? (((total - b.value) / total) * 100).toFixed(1) : '0'];
        });
        return { headers: ['Business Service', 'Total Records', 'Not Breached', 'Breached', 'Compliance %'], rows };
      }
    }
  }
}
