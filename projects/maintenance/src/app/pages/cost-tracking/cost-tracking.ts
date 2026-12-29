import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService } from 'shared-ui';
import {
  ArrowUpDown, CalendarDays, ChartColumn, ChartNoAxesColumn, ChartPie, ChevronLeft, ChevronRight, Cog, Database,
  Ellipsis, FileText, Fan, LayoutGrid, LucideAngularModule, LucideIconData, MapPin, Settings, Snowflake, Upload, Wrench, X, Zap
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, Crumb, DonutChart, Kpi, MkCard, MkInsights, MkKpis, MkPageHead, MkToast, Toast,
  inr, downloadCsv, num, pct, sum
} from '../../kit';
import {
  COST_CATEGORIES, COST_DEFAULT_SETTINGS, COST_MONTHS, COST_PERIODS, COST_SCOPES, COST_YEAR, CostCategoryKey, CostSettings
} from './cost-tracking.data';

const MONTH_DAYS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30];

@Component({
  selector: 'mnt-cost-tracking',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkInsights, MkToast, CartesianChart, DonutChart],
  templateUrl: './cost-tracking.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './cost-tracking.css']
})
export class CostTrackingPage {
  private readonly toast = inject(Toast);
  private readonly siteScope = inject(SiteScopeService);
  /** Cost series of the header's site scope (all sites, or the selected one) */
  private readonly scope = computed(() => COST_SCOPES[this.siteScope.selected()] ?? COST_SCOPES['all']);

  protected readonly crumbs: Crumb[] = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Cost Tracking' }];
  protected readonly icons = {
    Database, CalendarDays, ChevronLeft, ChevronRight, Upload, Settings, X, ChartColumn, ChartPie, LayoutGrid, MapPin, ChartNoAxesColumn
  };
  protected readonly assetIcons: Record<string, LucideIconData> = {
    hvac: Snowflake, chiller: Fan, elevator: ArrowUpDown, generator: Zap, pump: Cog, others: Ellipsis
  };
  protected readonly periods = COST_PERIODS;
  protected readonly categories = COST_CATEGORIES;

  readonly periodKey = signal('ytd');
  /** Categories switched off in the trend chart */
  readonly hidden = signal<Set<CostCategoryKey>>(new Set());
  readonly settings = signal<CostSettings>({ ...COST_DEFAULT_SETTINGS });
  readonly settingsOpen = signal(false);
  protected draft: CostSettings = { ...COST_DEFAULT_SETTINGS };
  protected draftError = '';

  readonly period = computed(() => this.periods.find((p) => p.key === this.periodKey()) ?? this.periods[0]);
  readonly rangeLabel = computed(() => {
    const p = this.period();
    const day = (d: number) => String(d).padStart(2, '0');
    return `01 ${COST_MONTHS[p.from]} ${COST_YEAR} – ${day(MONTH_DAYS[p.to])} ${COST_MONTHS[p.to]} ${COST_YEAR}`;
  });
  readonly months = computed(() => COST_MONTHS.slice(this.period().from, this.period().to + 1));

  private slice(values: number[]): number[] {
    return values.slice(this.period().from, this.period().to + 1);
  }

  /** Per-category totals for the selected period, current and previous year */
  readonly totals = computed(() =>
    this.categories.map((c) => {
      const cost = sum(this.slice(this.scope().monthly[c.key]));
      const prev = sum(this.slice(this.scope().prev[c.key]));
      return { ...c, cost, prev };
    })
  );
  readonly total = computed(() => sum(this.totals().map((t) => t.cost)));
  readonly totalPrev = computed(() => sum(this.totals().map((t) => t.prev)));
  /** Share of the year-to-date spend that falls in the selected period (scales the asset / location splits) */
  private readonly ytdShare = computed(() => this.total() / (sum(this.categories.map((c) => sum(this.scope().monthly[c.key]))) || 1));

  readonly kpis = computed<Kpi[]>(() => {
    const t = (k: CostCategoryKey) => this.totals().find((x) => x.key === k) ?? { cost: 0, prev: 0 }; // categories are empty in api mode
    const delta = (cur: number, prev: number) => (prev ? ((cur - prev) / prev) * 100 : 0);
    const make = (label: string, cur: number, prev: number, icon: LucideIconData, tone: Kpi['tone'], note = ''): Kpi => {
      const d = delta(cur, prev);
      return { label, value: this.money(cur), icon, tone, delta: `${d > 0 ? '+' : ''}${num(d, 1)}%`, deltaGood: d <= 0, deltaNote: note };
    };
    return [
      make('Total Maintenance Cost', this.total(), this.totalPrev(), Database, 'purple', 'vs. previous period'),
      make('Corrective Cost', t('corrective').cost, t('corrective').prev, Wrench, 'green'),
      make('Preventive Cost', t('preventive').cost, t('preventive').prev, CalendarDays, 'blue'),
      make('AMC / Vendor Cost', t('amc').cost, t('amc').prev, FileText, 'amber'),
      make('Other Cost', t('other').cost, t('other').prev, Cog, 'red')
    ];
  });

  readonly trendSeries = computed<ChartSeries[]>(() => {
    const bars = this.trendLegend
      .filter((c) => !this.hidden().has(c.key))
      .map((c) => ({ name: c.short, values: this.slice(this.scope().monthly[c.key]), color: c.color, type: 'bar' as const }));
    if (!this.settings().showTotalLine) return bars;
    const totalLine = this.months().map((_, i) => sum(bars.map((b) => b.values[i])));
    return [...bars, { name: 'Total Cost', values: totalLine, color: '#6d28d9', type: 'line' as const }];
  });
  // Stack order bottom → top as in the design
  protected readonly trendLegend = (['corrective', 'preventive', 'amc', 'other'] as CostCategoryKey[])
    .map((k) => this.categories.find((c) => c.key === k))
    .filter((c): c is NonNullable<typeof c> => !!c); // categories are empty in api mode

  readonly slices = computed<ChartSlice[]>(() => this.totals().map((t) => ({ name: t.name, value: t.cost, color: t.color })));

  readonly byAssetType = computed(() => {
    const rows = this.scope().byType.map((a) => ({ ...a, cost: Math.round(a.cost * this.ytdShare()) }));
    const max = Math.max(1, ...rows.map((r) => r.cost));
    return rows.map((r) => ({ ...r, width: (r.cost / max) * 100 }));
  });
  readonly byLocation = computed(() => {
    const rows = this.scope().byLocation.map((l) => ({ ...l, cost: Math.round(l.cost * this.ytdShare()) }));
    const total = sum(rows.map((r) => r.cost)) || 1;
    return rows.map((r) => ({ ...r, share: (r.cost / total) * 100 }));
  });

  readonly insights = computed(() => {
    const d = this.totalPrev() ? ((this.total() - this.totalPrev()) / this.totalPrev()) * 100 : 0;
    const prev = this.totals().find((t) => t.key === 'preventive') ?? { cost: 0 };
    const amc = this.totals().find((t) => t.key === 'amc') ?? { cost: 0 };
    const top = [...this.byAssetType()].filter((a) => a.icon !== 'others').sort((a, b) => b.cost - a.cost)[0];
    const months = this.period().to - this.period().from + 1;
    const budget = (this.settings().amcBudget * months) / COST_MONTHS.length;
    return [
      `Total maintenance cost is ${num(Math.abs(d), 1)}% ${d <= 0 ? 'lower' : 'higher'} than previous period.`,
      `Preventive maintenance accounts for ${pct(this.share(prev.cost))} of total cost.`,
      top ? `${top.name} assets contribute the highest cost (${inr(top.cost)}).` : 'No cost recorded yet.',
      amc.cost <= budget
        ? `AMC costs are within the ${months === COST_MONTHS.length ? 'annual' : 'pro-rata'} budget (${inr(budget)}).`
        : `AMC costs exceed the ${months === COST_MONTHS.length ? 'annual' : 'pro-rata'} budget (${inr(budget)}) by ${inr(amc.cost - budget)}.`
    ];
  });


  money(value: number): string {
    return inr(value, this.settings().decimals);
  }

  amount(value: number): string {
    return num(value, this.settings().decimals);
  }

  share(value: number): number {
    return this.total() ? (value / this.total()) * 100 : 0;
  }

  shiftPeriod(step: number): void {
    const i = this.periods.findIndex((p) => p.key === this.periodKey());
    this.periodKey.set(this.periods[(i + step + this.periods.length) % this.periods.length].key);
  }

  toggleCategory(key: CostCategoryKey): void {
    const next = new Set(this.hidden());
    if (next.has(key)) next.delete(key);
    else if (next.size < this.categories.length - 1) next.add(key);
    else {
      this.toast.show('At least one category must stay visible');
      return;
    }
    this.hidden.set(next);
  }

  exportCsv(): void {
    const rows = this.months().map((m, i) => {
      const values = this.categories.map((c) => this.slice(this.scope().monthly[c.key])[i]);
      return [`${m} ${COST_YEAR}`, ...values, sum(values)];
    });
    downloadCsv(`maintenance-cost-${this.periodKey()}`, ['Month', ...this.categories.map((c) => `${c.name} (INR)`), 'Total (INR)'], rows);
    this.toast.show(`Exported ${rows.length} months of cost data`);
  }

  openSettings(): void {
    this.draft = { ...this.settings() };
    this.draftError = '';
    this.settingsOpen.set(true);
  }

  saveSettings(): void {
    if (!(Number(this.draft.amcBudget) > 0)) {
      this.draftError = 'Enter an AMC budget greater than 0';
      return;
    }
    this.settings.set({ ...this.draft, decimals: Number(this.draft.decimals) === 2 ? 2 : 0, amcBudget: Number(this.draft.amcBudget) });
    this.settingsOpen.set(false);
    this.toast.show('Cost settings saved');
  }

  resetSettings(): void {
    this.draft = { ...COST_DEFAULT_SETTINGS };
    this.draftError = '';
  }
}
