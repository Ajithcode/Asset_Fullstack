import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowDown, ArrowUp, CalendarDays, ChartColumn, ChartLine, ChevronLeft, ChevronRight, ClipboardCheck, ClipboardList, Funnel, Gauge,
  Lightbulb, LucideAngularModule, Search, Settings, ShieldCheck, Target, Timer, Trophy, Upload, Wrench, X
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, Crumb, DonutChart, GaugeChart, Kpi, MkCard, MkInsights, MkKpis, MkPageHead, MkToast,
  Toast, downloadCsv, sum, toneOf
} from '../../kit';
import { SiteScopeService, isMockMode } from 'shared-ui';
import { MntRecordsApi, PerformanceMetricDto } from '../../shared/mnt-records-api';
import { MntRecordTable } from '../../shared/mnt-record-table';
import { PERFORMANCE_RECORD_FIELDS } from '../../shared/mnt-record-fields';
import {
  AssetHealth, AssetPerformance, PR_ASSETS, PR_COMPLIANCE, PR_DEFAULT_SETTINGS, PR_HEADLINE, PR_PERIODS, PR_TREND, PR_WORK_ORDERS,
  ReliabilitySettings
} from './performance-reliability.data';

@Component({
  selector: 'mnt-performance-reliability',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkInsights, MkToast, CartesianChart, DonutChart, GaugeChart, MntRecordTable],
  templateUrl: './performance-reliability.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './performance-reliability.css']
})
export class PerformanceReliabilityPage {
  private readonly toast = inject(Toast);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  private readonly records = inject(MntRecordsApi);
  /** api mode: per-asset MTBF / MTTR / uptime from /api/performance-metrics */
  protected readonly live = !isMockMode();
  protected readonly perfStore = this.records.performance;
  protected readonly perfFields = PERFORMANCE_RECORD_FIELDS;
  /** api mode: the records as page rows. The service keeps no reliability figure, so uptime stands in for it (health, ranking). */
  private readonly liveAssets = computed<AssetPerformance[]>(() =>
    this.perfStore.items().map((m: PerformanceMetricDto) => ({
      id: m.assetId, name: m.assetName || m.assetId, category: m.maintenanceFrequency ?? '', location: '',
      availability: m.assetUptimePercent || 0, reliability: m.assetUptimePercent || 0, mtbf: m.mtbfHrs || 0, mttr: m.mttrHrs || 0,
      pmCompliance: 0, workOrders: 0
    }))
  );

  protected readonly crumbs: Crumb[] = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Performance / Reliability' }];
  protected readonly icons = {
    ChartColumn, CalendarDays, ChevronLeft, ChevronRight, Upload, Settings, X, ChartLine, Gauge, Trophy, ClipboardList, ClipboardCheck,
    Lightbulb, Search, Funnel, ArrowUp, ArrowDown
  };
  protected readonly periods = PR_PERIODS;
  protected readonly toneOf = toneOf;
  protected readonly head = PR_HEADLINE;
  protected readonly trendLabels = PR_TREND.labels;
  protected readonly trendSeries: ChartSeries[] = [
    { name: 'Asset Availability', values: PR_TREND.availability, color: '#7c3aed', type: 'line', area: true },
    { name: 'Reliability', values: PR_TREND.reliability, color: '#2563eb', type: 'line' }
  ];
  protected readonly pctFormat = (v: number) => `${+v.toFixed(1)}%`;
  protected readonly woSlices: ChartSlice[] = PR_WORK_ORDERS;
  protected readonly woTotal = sum(PR_WORK_ORDERS.map((w) => w.value));

  private readonly mockKpis: Kpi[] = [
    { label: 'Asset Availability', value: `${this.head.availability.value}%`, icon: Settings, tone: 'purple', delta: this.head.availability.delta },
    { label: 'Reliability', value: `${this.head.reliability.value}%`, icon: ShieldCheck, tone: 'green', delta: this.head.reliability.delta },
    { label: 'MTBF', value: `${this.head.mtbf.value} h`, icon: Timer, tone: 'blue', delta: this.head.mtbf.delta },
    { label: 'MTTR', value: `${this.head.mttr.value} h`, icon: Wrench, tone: 'amber', delta: this.head.mttr.delta, deltaGood: true },
    { label: 'PM Compliance', value: `${this.head.pmCompliance.value}%`, icon: ClipboardCheck, tone: 'blue', delta: this.head.pmCompliance.delta },
    { label: 'First-Time Fix Rate', value: `${this.head.firstTimeFix.value}%`, icon: Target, tone: 'red', delta: this.head.firstTimeFix.delta }
  ];

  readonly kpis = computed<Kpi[]>(() => {
    if (!this.live) return this.mockKpis;
    const list = this.liveAssets();
    const avg = (pick: (a: AssetPerformance) => number) => (list.length ? sum(list.map(pick)) / list.length : 0);
    return [
      { label: 'Asset Uptime', value: `${avg((a) => a.availability).toFixed(1)}%`, icon: Settings, tone: 'purple', sub: `avg of ${list.length} asset${list.length === 1 ? '' : 's'}` },
      { label: 'MTBF', value: `${avg((a) => a.mtbf).toFixed(1)} h`, icon: Timer, tone: 'blue' },
      { label: 'MTTR', value: `${avg((a) => a.mttr).toFixed(1)} h`, icon: Wrench, tone: 'amber' },
      { label: 'Assets Needing Attention', value: String(this.assets().filter((a) => a.status === 'Attention').length), icon: Target, tone: 'red' }
    ];
  });

  readonly periodKey = signal('nov');
  readonly rangeLabel = computed(() => this.periods.find((p) => p.key === this.periodKey())?.label ?? '');
  readonly rankMode = signal<'top' | 'bottom'>('top');
  readonly search = signal('');
  readonly filtersOpen = signal(false);
  readonly categoryFilter = signal('');
  readonly statusFilter = signal<AssetHealth | ''>('');
  readonly selectedId = signal<string | null>(null);
  readonly settings = signal<ReliabilitySettings>({ ...PR_DEFAULT_SETTINGS });

  readonly settingsOpen = signal(false);
  protected draft: ReliabilitySettings = { ...PR_DEFAULT_SETTINGS };
  protected draftError = '';

  protected get categories(): string[] {
    return [...new Set((this.live ? this.liveAssets() : PR_ASSETS).map((a) => a.category))].filter(Boolean).sort();
  }
  protected readonly statuses: AssetHealth[] = ['Healthy', 'Monitor', 'Attention'];

  /** Assets in the header's site scope, with their status derived from the reliability thresholds */
  readonly assets = computed(() =>
    (this.live ? this.liveAssets() : PR_ASSETS).filter((a) => !a.location || this.siteScope.matches(a.location)).map((a) => ({ ...a, status: this.health(a) }))
  );

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.assets().filter(
      (a) =>
        (!q || `${a.id} ${a.name} ${a.category} ${a.location}`.toLowerCase().includes(q)) &&
        (!this.categoryFilter() || a.category === this.categoryFilter()) &&
        (!this.statusFilter() || a.status === this.statusFilter())
    );
  });

  readonly ranked = computed(() => {
    const sorted = [...this.assets()].sort((a, b) => b.reliability - a.reliability || b.mtbf - a.mtbf);
    return this.rankMode() === 'top' ? sorted.slice(0, 3) : sorted.reverse().slice(0, 3);
  });

  readonly compliance = computed(() => PR_COMPLIANCE.map((c) => ({ ...c, onTarget: c.value >= this.settings().complianceTarget })));

  readonly insights = computed(() => {
    if (this.live) {
      const list = this.assets();
      if (!list.length) return ['No performance metrics recorded yet. Add them in Performance Metrics below.'];
      const worst = [...list].sort((a, b) => a.availability - b.availability)[0];
      const slowest = [...list].sort((a, b) => b.mttr - a.mttr)[0];
      const flagged = list.filter((a) => a.status !== 'Healthy').length;
      return [
        `${worst.name} has the lowest uptime (${worst.availability.toFixed(1)}%).`,
        `${slowest.name} has the longest MTTR (${slowest.mttr.toFixed(1)} h).`,
        flagged ? `${flagged} asset${flagged === 1 ? ' is' : 's are'} below the healthy uptime threshold of ${this.settings().healthyAt}%.` : 'All assets are within the healthy band.'
      ];
    }
    const flagged = this.assets().filter((a) => a.status !== 'Healthy').length;
    const pm = this.head.pmCompliance.value;
    const target = this.settings().complianceTarget;
    return [
      `Asset availability improved to ${this.head.availability.value}% (${this.head.availability.delta}).`,
      `MTBF increased by 12.5% to ${this.head.mtbf.value} hours.`,
      `MTTR reduced by 18.6% to ${this.head.mttr.value} hours.`,
      `PM compliance at ${pm}% (${pm >= target ? 'above' : 'below'} target of ${target}%).`,
      flagged ? `Focus on ${flagged} assets with repeated failures.` : 'All assets are within the healthy reliability band.'
    ];
  });

  constructor() {
    if (this.live) this.perfStore.load(true);
  }

  health(a: AssetPerformance): AssetHealth {
    const s = this.settings();
    return a.reliability >= s.healthyAt ? 'Healthy' : a.reliability >= s.monitorAt ? 'Monitor' : 'Attention';
  }

  shiftPeriod(step: number): void {
    const i = this.periods.findIndex((p) => p.key === this.periodKey());
    this.periodKey.set(this.periods[(i + step + this.periods.length) % this.periods.length].key);
  }

  clearFilters(): void {
    this.search.set('');
    this.categoryFilter.set('');
    this.statusFilter.set('');
  }

  exportCsv(): void {
    const rows = this.filtered().map((a) => [
      a.id, a.name, a.category, a.location, `${a.availability}%`, `${a.reliability}%`, a.mtbf, a.mttr, `${a.pmCompliance}%`, a.workOrders, a.status
    ]);
    downloadCsv('asset-performance', ['Asset ID', 'Asset / Equipment', 'Category', 'Location', 'Availability', 'Reliability', 'MTBF (h)', 'MTTR (h)', 'PM Compliance', 'Work Orders', 'Status'], rows);
    this.toast.show(`Exported ${rows.length} assets`);
  }

  openSettings(): void {
    this.draft = { ...this.settings() };
    this.draftError = '';
    this.settingsOpen.set(true);
  }

  saveSettings(): void {
    const d = { healthyAt: Number(this.draft.healthyAt), monitorAt: Number(this.draft.monitorAt), complianceTarget: Number(this.draft.complianceTarget) };
    const valid = (v: number) => v > 0 && v <= 100;
    if (!valid(d.healthyAt) || !valid(d.monitorAt) || !valid(d.complianceTarget)) {
      this.draftError = 'All values must be between 0 and 100';
      return;
    }
    if (d.monitorAt >= d.healthyAt) {
      this.draftError = 'The Monitor threshold must be below the Healthy threshold';
      return;
    }
    this.settings.set(d);
    this.settingsOpen.set(false);
    this.toast.show('Reliability settings saved');
  }

  resetSettings(): void {
    this.draft = { ...PR_DEFAULT_SETTINGS };
    this.draftError = '';
  }
}
