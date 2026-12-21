import { Component, HostListener, OnDestroy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ChartColumn,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  CirclePause,
  CircleX,
  ClipboardList,
  Copy,
  Download,
  Package,
  Pencil,
  Plus,
  Search,
  Settings,
  ShieldCheck,
  Target,
  TrendingUp,
  Upload,
  User,
  Users,
  Wrench,
  X,
} from 'lucide-angular';
import { Kpi, KpiCategory, KpiHealth, KpiStatus } from './kpi.model';

type Tab = 'dashboard' | 'library' | 'configuration' | 'targets' | 'assignments' | 'calculations' | 'alerts' | 'reports';

const CATEGORIES: KpiCategory[] = ['Production / Output', 'Maintenance', 'Operations (WIP)', 'Asset Performance', 'SLA & Service'];
const TEAMS = ['Operations', 'Maintenance', 'Service', 'Asset Team', 'Quality'];
const CATEGORY_COLOR: Record<KpiCategory, string> = {
  'Production / Output': '#7c3aed', Maintenance: '#2563eb', 'Operations (WIP)': '#16a34a', 'Asset Performance': '#f5a524', 'SLA & Service': '#f472b6',
};

function kpi(code: string, name: string, category: KpiCategory, metric: string, target: number, amberFrom: number, assignedTo: string): Kpi {
  return { code, name, category, metric, target, amberFrom, assignedTo, status: 'Active', health: 'on-track', description: `${name} measured against a ${target}% target.` };
}

/** Demo KPI definitions, kept in memory until the KPI API is wired up. */
function seed(): Kpi[] {
  const list: Kpi[] = [
    kpi('KPI-PRO-001', 'Production Yield', 'Production / Output', '(Actual Output ÷ Planned Output) × 100', 98, 95, 'Operations'),
    kpi('KPI-MNT-002', 'Asset Availability', 'Maintenance', '(Uptime ÷ Total Time) × 100', 95, 90, 'Maintenance'),
    kpi('KPI-WIP-003', 'Job Completion Rate', 'Operations (WIP)', '(Completed Jobs ÷ Total Jobs) × 100', 90, 80, 'Operations'),
    kpi('KPI-SLA-004', 'SLA Compliance', 'SLA & Service', '(Jobs within SLA ÷ Total Jobs) × 100', 98, 95, 'Service'),
    kpi('KPI-AST-005', 'Asset Utilization', 'Asset Performance', '(Active Usage Hrs ÷ Available Hrs) × 100', 85, 75, 'Asset Team'),
    kpi('KPI-PRO-006', 'First Pass Yield', 'Production / Output', '(Units Passed ÷ Units Produced) × 100', 96, 92, 'Quality'),
    kpi('KPI-MNT-007', 'Preventive Maintenance Compliance', 'Maintenance', '(PM Done ÷ PM Planned) × 100', 95, 88, 'Maintenance'),
    kpi('KPI-WIP-008', 'On-Time Job Start', 'Operations (WIP)', '(Jobs Started on Time ÷ Total Jobs) × 100', 92, 85, 'Operations'),
    kpi('KPI-SLA-009', 'Response SLA Adherence', 'SLA & Service', '(Responses within SLA ÷ Total Requests) × 100', 97, 93, 'Service'),
    kpi('KPI-AST-010', 'Overall Equipment Effectiveness', 'Asset Performance', '(Availability × Performance × Quality) × 100', 85, 75, 'Asset Team'),
    kpi('KPI-PRO-011', 'Schedule Adherence', 'Production / Output', '(Jobs on Schedule ÷ Total Jobs) × 100', 94, 88, 'Operations'),
    kpi('KPI-MNT-012', 'Mean Time to Repair Target', 'Maintenance', '(Target MTTR ÷ Actual MTTR) × 100', 90, 80, 'Maintenance'),
    kpi('KPI-WIP-013', 'Task Completion Rate', 'Operations (WIP)', '(Completed Tasks ÷ Total Tasks) × 100', 92, 85, 'Operations'),
    kpi('KPI-PRO-014', 'Scrap Control', 'Production / Output', '(1 − Scrap Units ÷ Units Produced) × 100', 97, 94, 'Quality'),
    kpi('KPI-MNT-015', 'Breakdown Reduction', 'Maintenance', '(1 − Breakdowns ÷ Baseline) × 100', 85, 75, 'Maintenance'),
    kpi('KPI-WIP-016', 'Permit Compliance', 'Operations (WIP)', '(Compliant Permits ÷ Total Permits) × 100', 98, 95, 'Operations'),
    kpi('KPI-SLA-017', 'Resolution SLA Adherence', 'SLA & Service', '(Resolved within SLA ÷ Total Issues) × 100', 95, 90, 'Service'),
    kpi('KPI-AST-018', 'Asset Condition Index', 'Asset Performance', '(Assets in Good Condition ÷ Total Assets) × 100', 90, 82, 'Asset Team'),
    kpi('KPI-PRO-019', 'Throughput Rate', 'Production / Output', '(Actual Rate ÷ Rated Rate) × 100', 92, 85, 'Operations'),
    kpi('KPI-PRO-020', 'Rework Rate', 'Production / Output', '(1 − Reworked ÷ Produced) × 100', 95, 90, 'Quality'),
    kpi('KPI-PRO-021', 'Delivery Fulfilment', 'Production / Output', '(Delivered ÷ Ordered) × 100', 96, 92, 'Operations'),
    kpi('KPI-MNT-022', 'Spare Parts Availability', 'Maintenance', '(Parts in Stock ÷ Parts Required) × 100', 93, 85, 'Maintenance'),
    kpi('KPI-PRO-023', 'Line Balance', 'Production / Output', '(Min Cycle ÷ Max Cycle) × 100', 88, 80, 'Operations'),
    kpi('KPI-MNT-024', 'Inspection Coverage', 'Maintenance', '(Inspected ÷ Scheduled) × 100', 95, 90, 'Maintenance'),
  ];
  // Counts shown on the dashboard: 18 active / 3 paused / 3 inactive; 18 on track / 3 within tolerance / 3 below target
  list.forEach((k, i) => {
    k.status = i < 18 ? 'Active' : i < 21 ? 'Paused' : 'Inactive';
    k.health = i < 18 ? 'on-track' : i < 21 ? 'within' : 'below';
  });
  return list;
}

const TREND = [
  { d: '18-Oct', v: 85.6 }, { d: '22-Oct', v: 86.1 }, { d: '26-Oct', v: 88.2 }, { d: '30-Oct', v: 88.6 }, { d: '03-Nov', v: 89.9 },
  { d: '07-Nov', v: 88.8 }, { d: '11-Nov', v: 91.1 }, { d: '15-Nov', v: 91.0 }, { d: '17-Nov', v: 92.4 },
];

const PAGE_SIZE = 5;

@Component({
  selector: 'app-kpi-configuration',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './kpi-configuration.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './kpi-configuration.css', '../shared/wip-purple-theme.css'],
})
export class KpiConfiguration implements OnDestroy {
  readonly icons = {
    ChartColumn, ChevronLeft, ChevronRight, CircleCheck, CirclePause, CircleX, ClipboardList, Copy, Download, Package, Pencil, Plus, Search, Settings, ShieldCheck,
    Target, TrendingUp, Upload, User, Users, Wrench, X,
  };

  readonly categories = CATEGORIES;
  readonly teams = TEAMS;
  readonly statuses: KpiStatus[] = ['Active', 'Paused', 'Inactive'];
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'dashboard', label: 'KPI Dashboard' }, { key: 'library', label: 'KPI Library' }, { key: 'configuration', label: 'KPI Configuration' },
    { key: 'targets', label: 'Targets & Thresholds' }, { key: 'assignments', label: 'Assignments' }, { key: 'calculations', label: 'Calculations' },
    { key: 'alerts', label: 'Alerts' }, { key: 'reports', label: 'Reports' },
  ];

  kpis: Kpi[] = seed();
  tab: Tab = 'dashboard';
  readonly trendData = TREND;
  readonly overallPerformance = 92.4;
  readonly vsPrevious = 6.8;

  search = '';
  fCategory = '';
  fStatus = '';
  fAssigned = '';
  page = 1;
  selected = new Set<string>();
  menuFor = '';

  dialogOpen = false;
  editingCode: string | null = null;
  showErrors = false;
  form = this.blank();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Summary =====

  get total(): number { return this.kpis.length; }
  countStatus(s: KpiStatus): number { return this.kpis.filter((k) => k.status === s).length; }
  countHealth(h: KpiHealth): number { return this.kpis.filter((k) => k.health === h).length; }
  share(n: number): number { return this.total ? Math.round((n / this.total) * 100) : 0; }

  get byCategory(): { name: KpiCategory; count: number; color: string; pct: number }[] {
    return CATEGORIES.map((name) => {
      const count = this.kpis.filter((k) => k.category === name).length;
      return { name, count, color: CATEGORY_COLOR[name], pct: this.share(count) };
    });
  }

  // ===== Charts =====

  /** Gauge: 270° arc, r=70. */
  readonly gaugeLen = 2 * Math.PI * 70;
  get gaugeArc(): number { return this.gaugeLen * 0.75; }
  get gaugeFill(): number { return this.gaugeArc * (this.overallPerformance / 100); }

  /** Donut segments, r=48. */
  readonly donutLen = 2 * Math.PI * 48;
  get donut(): { color: string; len: number; offset: number }[] {
    let acc = 0;
    return this.byCategory.map((c) => {
      const len = this.total ? (c.count / this.total) * this.donutLen : 0;
      const seg = { color: c.color, len, offset: -acc };
      acc += len;
      return seg;
    });
  }

  readonly chart = { x0: 40, x1: 290, y0: 10, y1: 120 };
  readonly yTicks = [80, 85, 90, 95, 100];
  yOf(v: number): number { return this.chart.y1 - ((v - 80) / 20) * (this.chart.y1 - this.chart.y0); }
  xOf(i: number): number { return this.chart.x0 + (i / (TREND.length - 1)) * (this.chart.x1 - this.chart.x0); }
  get trendPoints(): { x: number; y: number; d: string; v: number }[] { return TREND.map((t, i) => ({ x: this.xOf(i), y: this.yOf(t.v), d: t.d, v: t.v })); }
  get trendLine(): string { return this.trendPoints.map((t) => `${t.x},${t.y}`).join(' '); }
  get trendArea(): string { return `${this.chart.x0},${this.chart.y1} ${this.trendLine} ${this.chart.x1},${this.chart.y1}`; }

  // ===== Table =====

  get filtered(): Kpi[] {
    const q = this.search.trim().toLowerCase();
    return this.kpis.filter(
      (k) =>
        (!this.fCategory || k.category === this.fCategory) && (!this.fStatus || k.status === this.fStatus) && (!this.fAssigned || k.assignedTo === this.fAssigned) &&
        (!q || `${k.code} ${k.name} ${k.category}`.toLowerCase().includes(q)),
    );
  }

  get pages(): number { return Math.max(1, Math.ceil(this.filtered.length / PAGE_SIZE)); }
  get pageNumbers(): number[] { return Array.from({ length: this.pages }, (_, i) => i + 1); }
  get rows(): Kpi[] {
    const p = Math.min(this.page, this.pages);
    return this.filtered.slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  }
  get rangeText(): string {
    const n = this.filtered.length;
    if (!n) return 'Showing 0 KPIs';
    const p = Math.min(this.page, this.pages);
    return `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n} KPIs`;
  }
  go(p: number): void { this.page = Math.max(1, Math.min(this.pages, p)); }
  onFilter(): void { this.page = 1; }

  get allSelected(): boolean { return this.rows.length > 0 && this.rows.every((k) => this.selected.has(k.code)); }
  toggleAll(on: boolean): void { this.rows.forEach((k) => (on ? this.selected.add(k.code) : this.selected.delete(k.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Display helpers =====

  statusClass(s: KpiStatus): string { return 'ks--' + s.toLowerCase(); }
  catClass(c: KpiCategory): string { return 'cat--' + c.split(/[\s/&()]+/)[0].toLowerCase(); }
  catIcon(c: KpiCategory) {
    return ({ 'Production / Output': Users, Maintenance: Wrench, 'Operations (WIP)': Settings, 'Asset Performance': Package, 'SLA & Service': ShieldCheck } as Record<KpiCategory, typeof Users>)[c];
  }
  teamIcon(t: string) { return t === 'Operations' ? Settings : t === 'Service' ? ClipboardList : Users; }
  amberRange(k: Kpi): string { return `${k.amberFrom} – ${this.prev(k.target)}%`; }
  private prev(t: number): string { return (t - 0.1).toFixed(1).replace(/\.0$/, ''); }

  // ===== Actions =====

  setStatus(k: Kpi, s: KpiStatus): void {
    k.status = s;
    this.menuFor = '';
    this.showToast(`${k.code} marked as ${s}.`);
  }

  toggleMenu(code: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === code ? '' : code; }

  private blank() {
    return { name: '', category: CATEGORIES[0] as KpiCategory, metric: '', target: 90, amberFrom: 80, assignedTo: TEAMS[0], status: 'Active' as KpiStatus, description: '' };
  }

  private nextCode(c: KpiCategory): string {
    const n = Math.max(0, ...this.kpis.map((k) => Number(k.code.split('-')[2]) || 0)) + 1;
    const tag = ({ 'Production / Output': 'PRO', Maintenance: 'MNT', 'Operations (WIP)': 'WIP', 'Asset Performance': 'AST', 'SLA & Service': 'SLA' } as Record<KpiCategory, string>)[c];
    return `KPI-${tag}-${String(n).padStart(3, '0')}`;
  }

  openAdd(): void {
    this.form = this.blank();
    this.editingCode = null;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  openEdit(k: Kpi): void {
    this.form = { name: k.name, category: k.category, metric: k.metric, target: k.target, amberFrom: k.amberFrom, assignedTo: k.assignedTo, status: k.status, description: k.description };
    this.editingCode = k.code;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  save(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.name.trim() || !f.metric.trim() || f.target < 0 || f.target > 100 || f.amberFrom >= f.target || f.amberFrom < 0) return;
    if (this.editingCode) {
      const k = this.kpis.find((x) => x.code === this.editingCode);
      if (k) Object.assign(k, { ...f, name: f.name.trim(), metric: f.metric.trim() });
      this.showToast(`${this.editingCode} saved.`);
    } else {
      const k: Kpi = { code: this.nextCode(f.category), ...f, name: f.name.trim(), metric: f.metric.trim(), health: 'on-track' };
      this.kpis = [k, ...this.kpis];
      this.page = 1;
      this.showToast(`${k.code} added.`);
    }
    this.dialogOpen = false;
  }

  clone(k: Kpi): void {
    const copy: Kpi = { ...k, code: this.nextCode(k.category), name: `${k.name} (Copy)`, status: 'Inactive' };
    this.kpis = [copy, ...this.kpis];
    this.page = 1;
    this.showToast(`${copy.code} created as an inactive copy of ${k.code}.`);
  }

  importFile(e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (file) this.showToast(`${file.name} selected. Import runs once the KPI service is connected.`);
  }

  exportCsv(): void {
    const head = ['KPI Code', 'KPI Name', 'Category', 'Metric & Calculation', 'Target %', 'Amber From %', 'Assigned To', 'Status'];
    const rows = this.filtered.map((k) => [k.code, k.name, k.category, k.metric, k.target, k.amberFrom, k.assignedTo, k.status]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = 'kpis.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialogOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
