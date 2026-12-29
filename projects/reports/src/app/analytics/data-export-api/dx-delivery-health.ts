import { Component, Input, OnChanges, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Info, LucideAngularModule } from 'lucide-angular';
import { LIVE } from '../shared/analytics-common';
import { CartesianChart, ChartSeries, RA_COLORS } from '../shared/charts';
import { DataExportService } from './data-export-api.service';

/** Data Delivery & Integration Health: export run success rate and API request volume. */
@Component({
  standalone: true,
  selector: 'dx-delivery-health',
  imports: [FormsModule, LucideAngularModule, CartesianChart],
  styleUrls: ['../shared/analytics-page.css', './data-export-api.css'],
  template: `
    <section class="widget dx-health">
      <div class="widget__head">
        <h2>
          Data Delivery &amp; Integration Health
          <lucide-icon class="widget__info" [img]="icons.Info" [size]="14" title="Export runs and reporting API calls per day (Asia/Dubai)"></lucide-icon>
        </h2>
        <select class="select dx-select-sm" [(ngModel)]="range" (ngModelChange)="build()" aria-label="Range">
          <option value="" disabled>Select Range</option>
          <option value="7">Last 7 days</option>
          <option value="30">Last 30 days</option>
        </select>
      </div>
      <div class="dx-health-grid">
        <div>
          <h3 class="dx-h3">Export Run Success Rate</h3>
          @if (labels.length) {
          <ra-cartesian-chart
            [labels]="labels"
            [series]="runSeries"
            kind="bar"
            [stacked]="true"
            [height]="210"
            [rightMin]="rateMin"
            [rightMax]="100"
            [rightFormat]="pct"
            yTitle="Number of runs"
            ariaLabel="Export runs per day with success rate"
          ></ra-cartesian-chart>
          } @else {
          <p class="empty">No data</p>
          }
        </div>
        <div>
          <h3 class="dx-h3">API Request Volume</h3>
          @if (labels.length) {
          <ra-cartesian-chart
            [labels]="labels"
            [series]="apiSeries"
            kind="line"
            [height]="210"
            ariaLabel="Reporting API requests per day"
          ></ra-cartesian-chart>
          } @else {
          <p class="empty">No data</p>
          }
        </div>
      </div>
    </section>
  `
})
export class DeliveryHealth implements OnChanges {
  private readonly service = inject(DataExportService);
  /** Bumped by the page after a run so the charts pick up the new counts */
  @Input() version = 0;

  readonly icons = { Info };
  range: '7' | '30' = '7';
  labels: string[] = [];
  runSeries: ChartSeries[] = [];
  apiSeries: ChartSeries[] = [];
  /** Lower end of the success rate axis; lowered when a day is below it */
  rateMin = 80;

  pct(v: number): string {
    return `${Math.round(v)}%`;
  }

  constructor() {
    this.build();
  }

  ngOnChanges(): void {
    this.build();
  }

  build(): void {
    const s = this.range === '7' ? this.service.stats7 : this.service.stats30;
    this.labels = this.range === '7' ? s.labels.slice() : s.labels.map((l, i) => (i % 5 === 4 || i === 0 ? l : l.slice(0, 2)));
    // A day without runs has no success rate
    const rate = s.success.map((v, i) => LIVE && v + s.failed[i] === 0 ? NaN : Number(((v / Math.max(1, v + s.failed[i])) * 100).toFixed(1)));
    if (LIVE) this.rateMin = Math.min(80, ...rate.filter((v) => Number.isFinite(v)).map((v) => Math.floor(v / 10) * 10));
    this.runSeries = [
      { name: 'Successful', values: s.success.slice(), color: RA_COLORS.green, type: 'bar' },
      { name: 'Failed', values: s.failed.slice(), color: RA_COLORS.red, type: 'bar' },
      { name: 'Success rate', values: rate, color: RA_COLORS.purple, type: 'line', axis: 'right' }
    ];
    this.apiSeries = [
      { name: 'Successful', values: s.apiOk.slice(), color: RA_COLORS.blue, type: 'line', area: true },
      { name: 'Failed', values: s.apiFailed.slice(), color: RA_COLORS.red, type: 'line' }
    ];
  }
}
