import { Component, computed, inject, input, signal } from '@angular/core';
import { Bell, ChartColumn, ChartNoAxesColumn, LucideAngularModule, LucideIconData, MapPin, Table, Target, X } from 'lucide-angular';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, RA_COLORS, num, sumBy } from '../../kit';
import { ApiResult, ApiValues, ApiWidgetData, ReportingStore, cellText, figure, groupsOf } from './reporting-store';

const COLORS = ['#16a34a', RA_COLORS.sky, '#facc15', RA_COLORS.purple, RA_COLORS.orange, RA_COLORS.teal, RA_COLORS.pink, RA_COLORS.blue, RA_COLORS.lavender, RA_COLORS.grey];
const ICONS: Record<string, LucideIconData> = { Donut: ChartNoAxesColumn, Pie: ChartNoAxesColumn, Bar: Bell, HorizontalBar: Bell, KpiTable: Target, Kpi: Target, Map: MapPin, Table };

/**
 * One dashboard widget with the server's data, drawn by its type. With `dashboard` (its id) a bar, slice or site opens
 * the records behind it.
 */
@Component({
  selector: 'sps-report-widget',
  standalone: true,
  imports: [LucideAngularModule, CartesianChart, DonutChart],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './report-widget.css'],
  template: `
    <section class="card widget">
      <h2 class="w-title"><lucide-icon [img]="icon()" [size]="22" />{{ data().title || data().reportName || 'Widget' }}</h2>
      @if (data().error; as error) {
        <p class="empty">{{ error }}</p>
      } @else {
        @switch (shape()) {
          @case ('kpi') { <p class="figure">{{ kpiValue() }}<small>{{ data().valueLabel }}</small></p> }
          @case ('kpis') {
            <table class="tbl tbl-compact">
              <thead><tr><th>KPI</th><th>Current</th><th>Target</th><th>Status</th></tr></thead>
              <tbody>
                @for (k of data().kpis ?? []; track k.code) {
                  <tr>
                    <td>{{ k.name }}</td><td>{{ k.error ? '—' : k.display }}</td><td>{{ k.targetDisplay ?? '—' }}</td>
                    <td><span class="status" [class.status--green]="k.status === 'On Track'" [class.status--amber]="k.status === 'At Risk'" [class.status--red]="k.status === 'Off Track'">{{ k.status }}</span></td>
                  </tr>
                } @empty { <tr><td colspan="4" class="empty">No KPIs.</td></tr> }
              </tbody>
            </table>
          }
          @case ('table') {
            <div class="table-scroll w-scroll">
              <table class="tbl tbl-compact">
                <thead><tr>@for (c of data().columns ?? []; track c.key) { <th [class.num]="c.type === 'Number'">{{ c.label }}</th> }</tr></thead>
                <tbody>
                  @for (r of data().rows ?? []; track $index) {
                    <tr>@for (c of data().columns ?? []; track c.key) { <td [class.num]="c.type === 'Number'">{{ cell(r, c) }}</td> }</tr>
                  } @empty { <tr><td [attr.colspan]="data().columns?.length ?? 1" class="empty">No records.</td></tr> }
                </tbody>
              </table>
            </div>
          }
          @default {
            @if (!groups().length) { <p class="empty">No records.</p> }
            @else {
              @if (shape() === 'donut') {
                <ra-donut-chart [slices]="slices()" [centerValue]="total()" [centerLabel]="found().measure?.label ?? ''" legend="none" [showPercent]="false" [size]="150" [thickness]="26" />
              }
              @if (shape() === 'columns') { <ra-cartesian-chart [labels]="labels()" [series]="series()" [stacked]="true" [showValues]="!line()" [legend]="false" [height]="200" /> }
              @if (shape() !== 'columns' || canOpen()) {
                <div class="groups" [class.groups--bars]="shape() === 'bars'">
                  @for (g of groups(); track g.raw; let i = $index) {
                    <button type="button" class="group" [class.on]="opened()?.raw === g.raw" [disabled]="!canOpen()" (click)="open(g)" [attr.aria-label]="g.label + ': ' + fig(g.value) + (canOpen() ? ', show records' : '')">
                      <span class="group-name"><i [style.background]="color(i)"></i>{{ g.label }}</span>
                      @if (shape() === 'bars') { <span class="track"><span [style.width.%]="(g.value / max()) * 100" [style.background]="color(i)"></span></span> }
                      <b>{{ fig(g.value) }}</b>
                    </button>
                  }
                </div>
              }
              @if (opened(); as g) {
                <div class="drill">
                  <div class="between"><strong>{{ g.label }}@if (records()?.total; as n) { ({{ fig(n) }}) }</strong>
                    <button type="button" class="icon-btn" aria-label="Close" (click)="opened.set(null)"><lucide-icon [img]="icons.X" [size]="14" /></button></div>
                  @for (r of records()?.rows ?? []; track $index) {
                    <div class="drill-row"><b>{{ first(r) }}</b><span class="cell-sub">{{ others(r) }}</span></div>
                  } @empty { <p class="muted">{{ store.emptyText('drill', 'No records.') }}</p> }
                  @if ((records()?.total ?? 0) > (records()?.rows?.length ?? 0)) { <p class="muted">The first {{ records()!.rows.length }} are shown.</p> }
                </div>
              }
            }
          }
        }
      }
    </section>
  `
})
export class ReportWidget {
  protected readonly store = inject(ReportingStore);
  protected readonly icons = { X };
  readonly data = input.required<ApiWidgetData>();
  /** The dashboard the widget is on; without it (builder) nothing opens */
  readonly dashboard = input<string | null>(null);

  readonly opened = signal<{ raw: string; label: string } | null>(null);
  readonly records = signal<ApiResult | null>(null);

  protected readonly icon = computed(() => ICONS[this.data().type] ?? ChartColumn);
  protected readonly shape = computed(() => {
    const type = this.data().type;
    if (type === 'Kpi') return 'kpi';
    if (type === 'KpiTable') return 'kpis';
    if (type === 'Donut' || type === 'Pie') return 'donut';
    if (type === 'Bar' || type === 'HorizontalBar' || type === 'Map') return 'bars';
    return ['Column', 'Line', 'Area'].includes(type) ? 'columns' : 'table';
  });
  protected readonly line = computed(() => this.data().type === 'Line' || this.data().type === 'Area');
  protected readonly found = computed(() => groupsOf(this.data()));
  protected readonly groups = computed(() => this.found().groups);
  /** Periods (a month, a week) and drafts have no list of records to open */
  protected readonly canOpen = computed(() => !!this.dashboard() && !/_(day|week|month|quarter|year)$/.test(this.found().column?.key ?? ''));
  protected readonly max = computed(() => Math.max(1, ...this.groups().map((g) => g.value)));
  /** Counts and sums add up; averages, minimums and maximums don't */
  protected readonly total = computed(() => (/^(avg|min|max)_/.test(this.found().measure?.key ?? '') ? '' : figure(sumBy(this.groups(), (g) => g.value))));
  protected readonly slices = computed<ChartSlice[]>(() => this.groups().map((g, i) => ({ name: g.label, value: g.value, color: this.color(i) })));
  protected readonly labels = computed(() => this.groups().map((g) => g.label));
  protected readonly series = computed<ChartSeries[]>(() => {
    const groups = this.groups();
    if (this.line()) return [{ name: this.found().measure?.label ?? 'Value', values: groups.map((g) => g.value), color: RA_COLORS.purple, type: 'line', area: this.data().type === 'Area' }];
    return groups.map((g, i) => ({ name: g.label, values: groups.map((_, k) => (k === i ? g.value : 0)), color: this.color(i), type: 'bar' }));
  });
  protected readonly kpiValue = computed(() => (typeof this.data().value === 'number' ? figure(this.data().value as number) : cellText(this.data().value, 'Text')));
  protected readonly fig = figure;
  protected readonly num = num;

  protected color(i: number): string { return COLORS[i % COLORS.length]!; }
  protected cell(row: ApiValues, c: { key: string; type: string }): string { return cellText(row[c.key], c.type); }
  protected first(row: ApiValues): string {
    const c = this.records()?.columns[0];
    return c ? cellText(row[c.key], c.type) : '';
  }
  protected others(row: ApiValues): string {
    return (this.records()?.columns ?? []).slice(1).map((c) => ({ c, text: cellText(row[c.key], c.type) })).filter((x) => x.text !== '—').map((x) => `${x.c.label}: ${x.text}`).join(' · ');
  }

  protected open(group: { raw: string; label: string }): void {
    if (this.opened()?.raw === group.raw) { this.opened.set(null); return; }
    this.opened.set(group);
    this.records.set(null);
    this.store.read<ApiResult>('drill', `dashboards/${this.dashboard()}/widgets/${encodeURIComponent(this.data().key)}/records`, (r) => this.records.set(r), { value: group.raw });
  }
}
