import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { AuthService } from 'shared-ui';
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
import { KpiCategory, KpiHealth, KpiStatus } from './kpi.model';
import { ApiKpi, KpiConfigurationApiService, KpiForm, KpiSummary } from './kpi-configuration-api.service';

type Tab = 'dashboard' | 'library' | 'configuration' | 'targets' | 'assignments' | 'calculations' | 'alerts' | 'reports';

/** Default categories and teams; the API adds the rest (filter-options). */
const CATEGORIES: KpiCategory[] = ['Production / Output', 'Maintenance', 'Operations (WIP)', 'Asset Performance', 'SLA & Service'];
const TEAMS = ['Operations', 'Maintenance', 'Service', 'Asset Team', 'Quality'];
const CATEGORY_COLOR: Record<KpiCategory, string> = {
  'Production / Output': '#7c3aed', Maintenance: '#2563eb', 'Operations (WIP)': '#16a34a', 'Asset Performance': '#f5a524', 'SLA & Service': '#f472b6',
};

/** Colours for categories outside CATEGORY_COLOR. */
const EXTRA_COLORS = ['#0ea5e9', '#14b8a6', '#a855f7', '#ef4444', '#84cc16', '#64748b'];

const PAGE_SIZE = 5;

@Component({
  selector: 'app-kpi-configuration',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './kpi-configuration.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './kpi-configuration.css', '../shared/wip-purple-theme.css'],
})
export class KpiConfiguration implements OnDestroy {
  private readonly api = inject(KpiConfigurationApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly icons = {
    ChartColumn, ChevronLeft, ChevronRight, CircleCheck, CirclePause, CircleX, ClipboardList, Copy, Download, Package, Pencil, Plus, Search, Settings, ShieldCheck,
    Target, TrendingUp, Upload, User, Users, Wrench, X,
  };

  categories: string[] = [...CATEGORIES];
  teams: string[] = [...TEAMS];
  readonly statuses: KpiStatus[] = ['Active', 'Paused', 'Inactive'];
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'dashboard', label: 'KPI Dashboard' }, { key: 'library', label: 'KPI Library' }, { key: 'configuration', label: 'KPI Configuration' },
    { key: 'targets', label: 'Targets & Thresholds' }, { key: 'assignments', label: 'Assignments' }, { key: 'calculations', label: 'Calculations' },
    { key: 'alerts', label: 'Alerts' }, { key: 'reports', label: 'Reports' },
  ];

  kpis: ApiKpi[] = [];
  /** Performance, trend and category scores from GET /api/kpi-masters/summary. */
  summary: KpiSummary | null = null;
  loading = false;
  error = '';
  /** A write is running; action buttons are disabled. */
  busy = false;
  tab: Tab = 'dashboard';
  get overallPerformance(): number { return this.summary?.overallPerformance ?? 0; }
  get vsPrevious(): number { return this.summary?.changeVsPrevious ?? 0; }
  /** Daily overall score (last 30 days); days without readings are skipped. */
  get trendData(): { d: string; v: number }[] {
    return (this.summary?.trend ?? []).filter((t) => t.score != null).map((t) => ({ d: t.label, v: Math.round((t.score as number) * 10) / 10 }));
  }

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

  private defaults = { target: 90, amberFrom: 80 };

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.categories = merge(this.categories, o.categories);
        this.teams = merge(this.teams, o.assignedTo);
        if (o.defaultTarget != null) this.defaults.target = o.defaultTarget;
        if (o.defaultAmberFrom != null) this.defaults.amberFrom = o.defaultAmberFrom;
      },
      error: () => undefined,
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the KPIs (GET /api/kpi-masters) and the dashboard summary. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => {
        this.kpis = list;
        this.loading = false;
      },
      error: (err) => {
        this.kpis = [];
        this.error = this.auth.errorMessage(err, 'Could not load KPIs. Check that the WIP service is running.');
        this.loading = false;
      },
    });
    this.loadSummary();
  }

  private loadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.summary = s), error: () => (this.summary = null) });
  }

  /** Runs a write, puts the API's copy in the list, refreshes the summary and shows a toast. */
  private run(call: Observable<ApiKpi>, done: (k: ApiKpi) => string, fail: string, after?: () => void): void {
    if (this.busy) return;
    this.busy = true;
    this.menuFor = '';
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        const at = this.kpis.findIndex((x) => x.uid === saved.uid);
        this.kpis = at >= 0 ? this.kpis.map((x, i) => (i === at ? saved : x)) : [saved, ...this.kpis];
        if (at < 0) this.page = 1;
        this.loadSummary();
        after?.();
        this.showToast(done(saved));
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      },
    });
  }

  // ===== Summary =====

  get total(): number { return this.kpis.length; }
  countStatus(s: KpiStatus): number { return this.kpis.filter((k) => k.status === s).length; }
  countHealth(h: KpiHealth): number { return this.kpis.filter((k) => k.health === h).length; }
  share(n: number): number { return this.total ? Math.round((n / this.total) * 100) : 0; }

  /** The default categories plus any other category in use. */
  get byCategory(): { name: string; count: number; color: string; pct: number }[] {
    const names = [...CATEGORIES as string[], ...new Set(this.kpis.map((k) => k.category).filter((c) => !(CATEGORIES as string[]).includes(c)))];
    return names.map((name, i) => {
      const count = this.kpis.filter((k) => k.category === name).length;
      const color = (CATEGORY_COLOR as Record<string, string>)[name] ?? EXTRA_COLORS[(i - CATEGORIES.length) % EXTRA_COLORS.length];
      return { name, count, color, pct: this.share(count) };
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
  yOf(v: number): number { return this.chart.y1 - ((Math.max(80, Math.min(100, v)) - 80) / 20) * (this.chart.y1 - this.chart.y0); }
  xOf(i: number, n: number): number { return this.chart.x0 + (n > 1 ? i / (n - 1) : 0) * (this.chart.x1 - this.chart.x0); }
  get trendPoints(): { x: number; y: number; d: string; v: number }[] { const t = this.trendData; return t.map((p, i) => ({ x: this.xOf(i, t.length), y: this.yOf(p.v), d: p.d, v: p.v })); }
  get trendLine(): string { return this.trendPoints.map((t) => `${t.x},${t.y}`).join(' '); }
  get trendArea(): string { return `${this.chart.x0},${this.chart.y1} ${this.trendLine} ${this.chart.x1},${this.chart.y1}`; }

  // ===== Table =====

  get filtered(): ApiKpi[] {
    const q = this.search.trim().toLowerCase();
    return this.kpis.filter(
      (k) =>
        (!this.fCategory || k.category === this.fCategory) && (!this.fStatus || k.status === this.fStatus) && (!this.fAssigned || k.assignedTo === this.fAssigned) &&
        (!q || `${k.code} ${k.name} ${k.category}`.toLowerCase().includes(q)),
    );
  }

  get pages(): number { return Math.max(1, Math.ceil(this.filtered.length / PAGE_SIZE)); }
  get pageNumbers(): number[] { return Array.from({ length: this.pages }, (_, i) => i + 1); }
  get rows(): ApiKpi[] {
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
  catClass(c: string): string { return 'cat--' + c.split(/[\s/&()]+/)[0].toLowerCase(); }
  catIcon(c: string) {
    return ({ 'Production / Output': Users, Maintenance: Wrench, 'Operations (WIP)': Settings, 'Asset Performance': Package, 'SLA & Service': ShieldCheck } as Record<string, typeof Users>)[c] ?? ChartColumn;
  }
  teamIcon(t: string) { return t === 'Operations' ? Settings : t === 'Service' ? ClipboardList : Users; }
  amberRange(k: ApiKpi): string { return `${k.amberFrom} – ${this.prev(k.target)}%`; }
  private prev(t: number): string { return (t - 0.1).toFixed(1).replace(/\.0$/, ''); }

  // ===== Actions =====

  /** PATCH /{id}/status. */
  setStatus(k: ApiKpi, s: KpiStatus): void {
    if (!k.uid) return;
    this.run(this.api.setStatus(k.uid, s), (x) => `${x.code} marked as ${x.status}.`, 'Could not change the KPI status.');
  }

  /** DELETE /{id} (refused while a job template uses the KPI). */
  remove(k: ApiKpi): void {
    if (!k.uid || this.busy || !confirm(`Delete ${k.code} – ${k.name}?`)) return;
    this.busy = true;
    this.menuFor = '';
    this.api.remove(k.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.kpis = this.kpis.filter((x) => x.uid !== k.uid);
        this.selected.delete(k.code);
        this.loadSummary();
        this.showToast(`${k.code} deleted.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not delete the KPI.'), true);
      },
    });
  }

  toggleMenu(code: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === code ? '' : code; }

  private blank(): KpiForm {
    return { name: '', category: CATEGORIES[0], metric: '', target: this.defaults?.target ?? 90, amberFrom: this.defaults?.amberFrom ?? 80, assignedTo: TEAMS[0], status: 'Active', description: '' };
  }

  openAdd(): void {
    this.form = this.blank();
    this.editingCode = null;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  openEdit(k: ApiKpi): void {
    this.form = { name: k.name, category: k.category, metric: k.metric, target: k.target, amberFrom: k.amberFrom, assignedTo: k.assignedTo, status: k.status, description: k.description };
    this.editingCode = k.code;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  save(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.name.trim() || !f.metric.trim() || f.target < 0 || f.target > 100 || f.amberFrom >= f.target || f.amberFrom < 0) return;
    const close = () => (this.dialogOpen = false);
    const uid = this.editingCode ? this.kpis.find((x) => x.code === this.editingCode)?.uid : undefined;
    if (this.editingCode && uid) this.run(this.api.update(uid, f), (k) => `${k.code} saved.`, 'Could not save the KPI.', close);
    else if (!this.editingCode) this.run(this.api.create(f), (k) => `${k.code} added.`, 'Could not add the KPI.', close);
  }

  /** POST /{id}/duplicate; the API assigns the new code. */
  clone(k: ApiKpi): void {
    if (!k.uid) return;
    this.run(this.api.duplicate(k.uid), (c) => `${c.code} created as a copy of ${k.code}.`, 'Could not clone the KPI.');
  }

  importFile(e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!file.name.toLowerCase().endsWith('.csv')) return this.showToast('Import takes a CSV file.', true);
    if (this.busy) return;
    this.busy = true;
    this.api.importCsv(file).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.busy = false;
        this.showToast(`Import: ${r.created} created, ${r.updated} updated, ${r.skipped} skipped, ${r.failed} failed.`, r.failed > 0);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not import the file.'), true);
      },
    });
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

function merge(base: string[], extra: string[]): string[] {
  return [...base, ...extra.filter((x) => !!x && !base.some((b) => b.toLowerCase() === x.toLowerCase()))];
}
