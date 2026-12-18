import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Calendar, ChartColumn, ChartPie, CircleCheck, Download, EllipsisVertical, FileSpreadsheet, FileText, Hourglass, Layers, LucideAngularModule,
  Target, Timer, TriangleAlert
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, initials, nextId, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaPriorityBars, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import { BUSINESS_SERVICES, COMPLIANCE_BY_PRIORITY, COMPLIANCE_TRENDS, DATE_RANGES, rangeLabel } from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
import {
  AGING_ROWS, BREACHES_BY_SERVICE, BREACH_AXIS, CURRENT_USER, REPORT_FORMATS, REPORT_KPIS, REPORT_TYPES, RecentReport, ReportFormat, ReportKind,
  ReportType, SEED_RECENT, SERVICE_TOTALS, STANDARD_REPORTS, StandardReport
} from './reporting.data';

interface CustomForm {
  name: string;
  type: ReportType | '';
  services: string[];
  range: string;
  format: ReportFormat;
}

const EMPTY_CUSTOM: CustomForm = { name: '', type: '', services: [...BUSINESS_SERVICES], range: '30d', format: 'PDF' };

@Component({
  selector: 'sps-sla-reporting',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart, SlaTabs, SlaRange, SlaExport, SlaPriorityBars, SlaConfig],
  templateUrl: './reporting.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/sla-common.css', './reporting.css']
})
export class ReportingPage {
  private readonly toast = inject(Toast);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Reporting' }
  ];
  protected readonly icons = { Calendar, ChartColumn, ChartPie, Download, EllipsisVertical, FileSpreadsheet, FileText, Layers, Target };
  protected readonly k = REPORT_KPIS;
  protected readonly num = num;
  protected readonly initials = initials;
  protected readonly breachesByService = BREACHES_BY_SERVICE;
  protected readonly breachAxis = BREACH_AXIS;
  protected readonly axisMax = BREACH_AXIS.at(-1) ?? 20;
  protected readonly byPriority = COMPLIANCE_BY_PRIORITY;
  protected readonly standard = STANDARD_REPORTS;
  protected readonly services = BUSINESS_SERVICES;
  protected readonly ranges = DATE_RANGES;
  protected readonly formats = REPORT_FORMATS;
  protected readonly reportTypes = REPORT_TYPES.map((r) => r.type);
  protected readonly exportOptions: ExportOption[] = [
    { key: 'recent', label: 'Recent reports list (CSV)' },
    { key: 'summary', label: 'SLA summary (CSV)' },
    { key: 'trend', label: 'Compliance trend (CSV)' }
  ];

  protected readonly view = signal<SlaView | null>(null);
  protected readonly range = signal('30d');

  protected readonly kpis: Kpi[] = [
    { label: 'SLA Compliance', value: REPORT_KPIS.compliance, icon: Target, tone: 'white', delta: REPORT_KPIS.delta, deltaGood: true },
    { label: 'Within SLA', value: num(REPORT_KPIS.within), icon: CircleCheck, tone: 'white' },
    { label: 'Breaches', value: num(REPORT_KPIS.breaches), icon: TriangleAlert, tone: 'white' },
    { label: 'At Risk', value: num(REPORT_KPIS.atRisk), icon: Hourglass, tone: 'white' },
    { label: 'Avg. Resolution Time', value: REPORT_KPIS.avgResolution, icon: Timer, tone: 'white' },
    { label: 'Total Records', value: num(REPORT_KPIS.total), icon: ChartColumn, tone: 'white' }
  ];

  // ===== Charts =====
  protected readonly trend = computed(() => COMPLIANCE_TRENDS[this.range()] ?? COMPLIANCE_TRENDS['30d']!);
  protected readonly trendSeries = computed(() => [{ name: 'SLA Compliance', values: this.trend().values, color: RA_COLORS.purple, type: 'line' as const, area: true }]);
  protected readonly latest = computed(() => this.trend().values.at(-1) ?? 0);
  protected readonly pctFmt = (v: number) => `${v}%`;
  protected readonly statusSlices = [
    { name: 'Within SLA', value: REPORT_KPIS.within, color: '#16a34a' },
    { name: 'Breached', value: REPORT_KPIS.breaches, color: RA_COLORS.red },
    { name: 'At Risk', value: REPORT_KPIS.atRisk, color: '#f5c542' }
  ];
  protected readonly share = (v: number) => pct((v / REPORT_KPIS.total) * 100);

  // ===== Generate report =====
  protected readonly genTab = signal<'standard' | 'custom'>('standard');
  protected readonly custom = signal<CustomForm>({ ...EMPTY_CUSTOM, services: [...EMPTY_CUSTOM.services] });
  protected readonly customSubmitted = signal(false);
  protected readonly customErrors = computed(() => {
    const f = this.custom();
    return {
      name: !f.name.trim() ? 'Report name is required' : '',
      type: !f.type ? 'Select a report type' : '',
      services: !f.services.length ? 'Select at least one business service' : ''
    };
  });

  patchCustom(patch: Partial<CustomForm>): void {
    this.custom.update((f) => ({ ...f, ...patch }));
  }

  toggleService(s: string): void {
    const cur = this.custom().services;
    this.patchCustom({ services: cur.includes(s) ? cur.filter((x) => x !== s) : [...cur, s] });
  }

  generateStandard(r: StandardReport): void {
    const report = this.addRecent(`${r.name.replace(' Report', '')} – ${this.periodName()}`, r.type, r.kind, this.periodOf(this.range()), 'CSV');
    this.download(report);
  }

  generateCustom(): void {
    this.customSubmitted.set(true);
    const e = this.customErrors();
    if (e.name || e.type || e.services) return;
    const f = this.custom();
    const kind = REPORT_TYPES.find((t) => t.type === f.type)?.kind ?? 'compliance';
    const report = this.addRecent(f.name.trim(), f.type || 'Compliance', kind, this.periodOf(f.range), f.format);
    this.download(report, f.services);
    this.resetCustom();
  }

  resetCustom(): void {
    this.custom.set({ ...EMPTY_CUSTOM, services: [...EMPTY_CUSTOM.services] });
    this.customSubmitted.set(false);
  }

  // ===== Recent reports =====
  protected readonly recent = signal<RecentReport[]>(SEED_RECENT.map((r) => ({ ...r })));
  protected readonly menuFor = signal<string | null>(null);
  protected readonly typeTone: Record<ReportType, string> = { Compliance: 'green', Breach: 'rose', Performance: 'lilac', Aging: 'amber' };

  regenerate(r: RecentReport): void {
    this.menuFor.set(null);
    this.download(this.addRecent(r.name, r.type, r.kind, r.period, r.format));
  }

  remove(r: RecentReport): void {
    this.menuFor.set(null);
    this.recent.update((list) => list.filter((x) => x.id !== r.id));
    this.toast.show(`"${r.name}" removed`);
  }

  /** Downloads the report's data as CSV (PDF / XLSX rendering happens server side) */
  download(r: RecentReport, services: string[] = BUSINESS_SERVICES): void {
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
        ['Period', rangeLabel(this.range())], ['SLA Compliance', REPORT_KPIS.compliance], ['Within SLA', REPORT_KPIS.within], ['Breaches', REPORT_KPIS.breaches],
        ['At Risk', REPORT_KPIS.atRisk], ['Avg. Resolution Time', REPORT_KPIS.avgResolution], ['Total Records', REPORT_KPIS.total]
      ]);
    } else {
      downloadCsv('sla-recent-reports', ['Report Name', 'Type', 'Period', 'Generated On', 'Generated By', 'Format'], this.recent().map((r) => [r.name, r.type, r.period, r.generatedOn, r.generatedBy, r.format]));
    }
    this.toast.show('Export downloaded');
  }

  setRange(key: string): void {
    this.range.set(key);
    this.toast.show(`Showing ${rangeLabel(key)}`);
  }

  // ===== Helpers =====
  private addRecent(name: string, type: ReportType, kind: ReportKind, period: string, format: ReportFormat): RecentReport {
    const now = new Date();
    const report: RecentReport = {
      id: nextId(this.recent().map((r) => r.id), 'RPT-', 3),
      name, type, kind, period, format,
      generatedOn: `${now.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })} ${now.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`,
      generatedBy: CURRENT_USER
    };
    this.recent.update((list) => [report, ...list]);
    return report;
  }

  /** "Last 30 Days (28 Oct – 27 Nov 2026)" → "28 Oct – 27 Nov 2026" */
  private periodOf(key: string): string {
    return rangeLabel(key).replace(/^.*\(|\)$/g, '');
  }

  private periodName(): string {
    return rangeLabel(this.range()).replace(/\s*\(.*$/, '');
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
