import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, isMockMode } from 'shared-ui';
import { apiErrorMessage } from '../../shared/maintenance-api';
import { AssetMaintenanceStatusDto, DowntimeRecordDto, MntRecordsApi } from '../../shared/mnt-records-api';
import { MntRecordTable } from '../../shared/mnt-record-table';
import { DOWNTIME_RECORD_FIELDS } from '../../shared/mnt-record-fields';
import {
  ArrowRight, Building2, CalendarDays, ChartColumn, ChartNoAxesColumn, ChartPie, ChevronLeft, ChevronRight, CircleCheck, Clock,
  Cog, Container, Fan, Hourglass, ListChecks, LucideAngularModule, LucideIconData, Plus, Search, Settings, ShieldCheck, Snowflake,
  Target, Timer, TriangleAlert, Upload, Wrench, X, Zap
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, Crumb, DonutChart, Kpi, MkCard, MkInsights, MkKpis, MkPageHead, MkToast, Toast,
  dateTimeLabel, downloadCsv, nextId, num, sum, toneOf
} from '../../kit';
import {
  DT_ASSETS, DT_ASSET_SITE, DT_AVAILABILITY, DT_CAUSES, DT_DEFAULT_SETTINGS, DT_EVENTS, DT_PERIODS, DT_PRIOR, DT_RELIABILITY, DowntimeEvent, dtDate, dtDayOf,
  DowntimeSettings
} from './downtime-tracking.data';

interface LogForm {
  asset: string;
  /** api mode: asset id (the asset field holds the name) */
  assetId?: string;
  start: string;
  end: string;
  cause: string;
}

const EMPTY_LOG: LogForm = { asset: '', start: '', end: '', cause: '' };
const DAY_MS = 86_400_000;

const pad = (n: number) => String(n).padStart(2, '0');
/** "YYYY-MM-DDTHH:mm" (local) of an API date-time */
function localStamp(value: string | Date): string {
  const d = new Date(value);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** Hours between two "YYYY-MM-DDTHH:mm" strings */
function hoursBetween(start: string, end: string): number {
  return (new Date(end).getTime() - new Date(start).getTime()) / 3_600_000;
}

@Component({
  selector: 'mnt-downtime-tracking',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkInsights, MkToast, CartesianChart, DonutChart, MntRecordTable],
  templateUrl: './downtime-tracking.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './downtime-tracking.css']
})
export class DowntimeTrackingPage {
  private readonly toast = inject(Toast);
  /** Date range chosen in the header: downtime events that started in it (the page's own period also applies). */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);
  private readonly records = inject(MntRecordsApi);
  /** api mode: events come from /api/downtime-tracking; an open record (no end) runs until now */
  protected readonly live = !isMockMode();
  protected readonly downtimeStore = this.records.downtime;
  protected readonly downtimeFields = DOWNTIME_RECORD_FIELDS;
  readonly saving = signal(false);
  /** api mode: GET /api/maintenance-status for the assets in the log (in maintenance now, open work orders, next PM) */
  readonly assetStatus = signal<AssetMaintenanceStatusDto[]>([]);
  private statusKey = '';

  protected readonly crumbs: Crumb[] = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Downtime Tracking' }];
  protected readonly icons = {
    Timer, CalendarDays, ChevronLeft, ChevronRight, Plus, Upload, Settings, X, ChartColumn, ChartPie, ListChecks, ArrowRight, Search,
    Building2, ChartNoAxesColumn, Target, Wrench, Clock, ShieldCheck
  };
  protected readonly assetIcons: Record<string, LucideIconData> = {
    chiller: Snowflake, ahu: Fan, pump: Cog, compressor: Container, generator: Zap
  };
  protected readonly periods = DT_PERIODS;
  /** Causes of the design; api mode adds any other reason found in the records */
  protected get causes(): { name: string; color: string }[] {
    if (!this.live) return DT_CAUSES;
    const extra = [...new Set(this.events().map((e) => e.cause))].filter((c) => c && !DT_CAUSES.some((d) => d.name === c));
    return [...DT_CAUSES, ...extra.map((name) => ({ name, color: '#d4d4d8' }))];
  }
  protected readonly assets = DT_ASSETS;
  protected readonly reliability = DT_RELIABILITY;
  protected readonly toneOf = toneOf;
  protected readonly dateTime = (s: string) => (s ? dateTimeLabel(new Date(s)) : '–');

  readonly events = signal<DowntimeEvent[]>([...DT_EVENTS]);
  readonly periodKey = signal('mtd');
  readonly viewAll = signal(false);
  readonly search = signal('');
  readonly settings = signal<DowntimeSettings>({ ...DT_DEFAULT_SETTINGS });

  readonly settingsOpen = signal(false);
  protected settingsDraft: DowntimeSettings = { ...DT_DEFAULT_SETTINGS };
  protected settingsError = '';

  readonly logOpen = signal(false);
  protected log: LogForm = { ...EMPTY_LOG };
  protected logErrors: Partial<Record<keyof LogForm, string>> = {};

  readonly period = computed(() => this.periods.find((p) => p.key === this.periodKey()) ?? this.periods[0]);
  readonly days = computed(() => this.period().toDay - this.period().fromDay + 1);
  readonly rangeLabel = computed(() => {
    const d = (n: number) => String(n).padStart(2, '0');
    void d;
    const f = (n: number) => dtDate(n).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
    return `${f(this.period().fromDay)} – ${f(this.period().toDay)}`;
  });

  /** Events that start inside the selected period, newest first */
  readonly inRange = computed(() => {
    const from = dtDate(this.period().fromDay).getTime();
    const to = dtDate(this.period().toDay).getTime() + DAY_MS;
    return this.events()
      .filter((e) => {
        const t = new Date(e.start).getTime();
        return t >= from && t < to && this.dateScope.matches(e.start) && this.siteScope.matches(DT_ASSET_SITE[e.asset]);
      })
      .sort((a, b) => b.start.localeCompare(a.start));
  });
  readonly totalHours = computed(() => sum(this.inRange().map((e) => this.duration(e))));
  readonly avgHours = computed(() => (this.inRange().length ? this.totalHours() / this.inRange().length : 0));

  /** api mode: uptime, MTTR and MTBF worked out from the loaded records, as the sample figures are */
  private readonly liveReliability = computed(() => {
    const list = this.inRange();
    const closed = list.filter((e) => e.status === 'Closed');
    const hours = sum(list.map((e) => this.duration(e)));
    const fleet = Math.max(1, new Set(list.map((e) => e.asset)).size * this.days() * 24);
    return {
      uptime: list.length ? +(100 - (hours / fleet) * 100).toFixed(1) : 100,
      mttr: +(sum(closed.map((e) => this.duration(e))) / (closed.length || 1)).toFixed(2),
      mtbf: list.length ? +((fleet - hours) / list.length).toFixed(1) : 0
    };
  });

  readonly kpis = computed<Kpi[]>(() => {
    if (this.live) {
      const r = this.liveReliability();
      return [
        { label: 'Total Downtime', value: this.hours(this.totalHours()), icon: Clock, tone: 'purple' },
        { label: 'Asset Uptime', value: `${r.uptime}%`, icon: CircleCheck, tone: 'green', sub: 'assets in the log' },
        { label: 'No. of Downtime Events', value: String(this.inRange().length), icon: Wrench, tone: 'blue', sub: `${this.inRange().filter((e) => e.status === 'Open').length} open` },
        { label: 'Avg. Downtime / Event', value: `${num(this.avgHours(), 2)} h`, icon: Hourglass, tone: 'amber' },
        { label: 'MTTR', value: `${r.mttr} h`, icon: TriangleAlert, tone: 'red' },
        { label: 'MTBF', value: `${r.mtbf} h`, icon: ChartNoAxesColumn, tone: 'blue' }
      ];
    }
    const scale = this.days() / 28;
    const priorHours = DT_PRIOR.hours * scale;
    const priorEvents = Math.round(DT_PRIOR.events * scale);
    const change = (cur: number, prev: number) => (prev ? ((cur - prev) / prev) * 100 : 0);
    const signed = (v: number, suffix: string) => `${v > 0 ? '+' : ''}${num(v, suffix ? 1 : 0)}${suffix}`;
    const dHours = change(this.totalHours(), priorHours);
    const dEvents = this.inRange().length - priorEvents;
    const dAvg = change(this.avgHours(), DT_PRIOR.avg);
    const r = this.reliability;
    return [
      { label: 'Total Downtime', value: this.hours(this.totalHours()), icon: Clock, tone: 'purple', delta: signed(dHours, '%'), deltaGood: dHours <= 0, deltaNote: 'vs. prior period' },
      { label: 'Asset Uptime', value: `${r.uptime}%`, icon: CircleCheck, tone: 'green', delta: r.uptimeDelta, deltaGood: true },
      { label: 'No. of Downtime Events', value: String(this.inRange().length), icon: Wrench, tone: 'blue', delta: signed(dEvents, ''), deltaGood: dEvents <= 0 },
      { label: 'Avg. Downtime / Event', value: `${num(this.avgHours(), 2)} h`, icon: Hourglass, tone: 'amber', delta: signed(dAvg, '%'), deltaGood: dAvg <= 0 },
      { label: 'MTTR', value: `${r.mttr} h`, icon: TriangleAlert, tone: 'red', delta: r.mttrDelta, deltaGood: true },
      { label: 'MTBF', value: `${r.mtbf} h`, icon: ChartNoAxesColumn, tone: 'blue', delta: r.mtbfDelta, deltaGood: true }
    ];
  });

  /** Trend buckets: 3-day steps for a month, 2-day for two weeks, daily for a week */
  readonly trend = computed(() => {
    const { fromDay, toDay } = this.period();
    const step = this.days() > 14 ? 3 : this.days() > 7 ? 2 : 1;
    const starts: number[] = [];
    for (let d = fromDay; d <= toDay; d += step) starts.push(d);
    const buckets = starts.map((d, i) => {
      const end = i === starts.length - 1 ? toDay : starts[i + 1] - 1;
      const list = this.inRange().filter((e) => {
        const day = dtDayOf(e.start);
        return day >= d && day <= end;
      });
      return { label: dtDate(d).toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }), hours: sum(list.map((e) => this.duration(e))), count: list.length };
    });
    const series: ChartSeries[] = [
      { name: 'Downtime (Hours)', values: buckets.map((b) => +b.hours.toFixed(2)), color: '#c4b5fd', type: 'bar' },
      { name: 'No. of Events', values: buckets.map((b) => b.count), color: '#7c3aed', type: 'line', axis: 'right' }
    ];
    return { labels: buckets.map((b) => b.label), series, rightMax: Math.max(5, ...buckets.map((b) => b.count)) };
  });

  readonly byCause = computed(() =>
    this.causes.map((c) => {
      const hours = sum(this.inRange().filter((e) => e.cause === c.name).map((e) => this.duration(e)));
      return { ...c, hours, share: this.totalHours() ? (hours / this.totalHours()) * 100 : 0 };
    })
  );
  readonly slices = computed<ChartSlice[]>(() => this.byCause().map((c) => ({ name: c.name, value: c.hours, color: c.color })));

  readonly visibleEvents = computed(() => {
    if (!this.viewAll()) return this.inRange().slice(0, 5);
    const q = this.search().trim().toLowerCase();
    return this.inRange().filter((e) => !q || `${e.id} ${e.asset} ${e.cause} ${e.status}`.toLowerCase().includes(q));
  });

  readonly availability = computed(() =>
    DT_AVAILABILITY.map((a) => ({ ...a, onTarget: a.value >= this.settings().availabilityTarget }))
  );

  readonly insights = computed(() => {
    if (this.live) {
      const list = this.inRange();
      if (!list.length) return ['No downtime recorded in this period.'];
      const top = [...this.byCause()].sort((a, b) => b.hours - a.hours)[0];
      const open = list.filter((e) => e.status === 'Open');
      const r = this.liveReliability();
      return [
        `${list.length} downtime event${list.length === 1 ? '' : 's'} totalling ${this.hours(this.totalHours())} in this period.`,
        top && top.hours ? `${top.name} accounts for ${num(top.share, 1)}% of total downtime.` : 'No closed downtime in this period.',
        `MTTR is ${r.mttr} h and MTBF ${r.mtbf} h over the assets in the log.`,
        open.length ? `${open.length} asset${open.length === 1 ? ' is' : 's are'} still down (${open.slice(0, 4).map((e) => e.asset).join(', ')}).` : 'No asset is down right now.',
        ...this.statusInsights()
      ];
    }
    const prior = DT_PRIOR.hours * (this.days() / 28);
    const d = prior ? ((this.totalHours() - prior) / prior) * 100 : 0;
    const top = [...this.byCause()].sort((a, b) => b.hours - a.hours)[0];
    const below = this.availability().filter((a) => !a.onTarget).map((a) => a.name);
    return [
      `Total downtime ${d <= 0 ? 'reduced' : 'increased'} by ${num(Math.abs(d), 1)}% compared to the previous period.`,
      top && top.hours ? `${top.name} accounts for ${num(top.share, 1)}% of total downtime.` : 'No downtime recorded in this period.',
      `MTTR improved to ${this.reliability.mttr} h (22.0% better) and MTBF increased to ${this.reliability.mtbf} h.`,
      below.length
        ? `${below.join(', ')} below the ${this.settings().availabilityTarget}% availability target – focus on spare parts readiness and recurring failures.`
        : 'Focus on spare parts readiness and recurring equipment failures to further reduce downtime.'
    ];
  });

  /** api mode: lines from GET /api/maintenance-status */
  private statusInsights(): string[] {
    const rows = this.assetStatus();
    if (!rows.length) return [];
    const busy = rows.filter((r) => r.inMaintenance);
    const openWo = rows.reduce((n, r) => n + r.openWorkOrders.length, 0);
    const nextPm = rows.filter((r) => r.nextPmDue).sort((a, b) => a.nextPmDue!.localeCompare(b.nextPmDue!))[0];
    return [
      busy.length
        ? `In maintenance now: ${busy.slice(0, 3).map((r) => `${r.assetId} (${r.inMaintenanceBecause ?? 'open work'})`).join(', ')}${busy.length > 3 ? ` and ${busy.length - 3} more` : ''}.`
        : 'None of these assets is in maintenance right now.',
      `${openWo} open work order${openWo === 1 ? '' : 's'} on these assets${nextPm ? `; next PM due ${new Date(nextPm.nextPmDue!).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })} (${nextPm.assetId})` : ''}.`
    ];
  }

  /** Duration preview in the Log Downtime drawer */
  get logDuration(): number | null {
    if (!this.log.start || !this.log.end) return null;
    const h = hoursBetween(this.log.start, this.log.end);
    return h > 0 ? h : null;
  }

  duration(e: DowntimeEvent): number {
    if (!this.live) return hoursBetween(e.start, e.end);
    return Math.max(0, hoursBetween(e.start, e.end || localStamp(new Date())));
  }

  constructor() {
    if (!this.live) return;
    const store = this.downtimeStore;
    store.load(true);
    effect(() => this.events.set(store.items().filter((d) => d.downtimeStart).map((d) => this.fromApi(d))));
    effect(() => {
      const ids = [...new Set(this.events().map((e) => e.assetId ?? '').filter(Boolean))].sort();
      const key = ids.join(',');
      if (key === this.statusKey) return;
      this.statusKey = key;
      if (!ids.length) return this.assetStatus.set([]);
      this.records.status(ids).subscribe({ next: (rows) => this.assetStatus.set(rows), error: () => this.assetStatus.set([]) });
    });
  }

  private fromApi(d: DowntimeRecordDto): DowntimeEvent {
    return {
      id: d.id.slice(-6).toUpperCase(),
      apiId: d.id,
      assetId: d.assetId,
      asset: d.assetName || d.assetId,
      start: localStamp(d.downtimeStart!),
      end: d.downtimeEnd ? localStamp(d.downtimeEnd) : '',
      cause: d.reasonForDowntime || 'Other',
      status: d.downtimeEnd ? 'Closed' : 'Open'
    };
  }

  hours(value: number): string {
    return `${num(value, this.settings().hourDecimals)} h`;
  }

  shiftPeriod(step: number): void {
    const i = this.periods.findIndex((p) => p.key === this.periodKey());
    this.periodKey.set(this.periods[(i + step + this.periods.length) % this.periods.length].key);
  }

  exportCsv(): void {
    const rows = this.inRange().map((e) => [e.id, e.asset, this.dateTime(e.start), this.dateTime(e.end), num(this.duration(e), 2), e.cause, e.status]);
    downloadCsv(`downtime-events-${this.periodKey()}`, ['Event ID', 'Asset / Equipment', 'Start Time', 'End Time', 'Duration (h)', 'Cause', 'Status'], rows);
    this.toast.show(`Exported ${rows.length} downtime events`);
  }

  openLog(): void {
    this.log = { ...EMPTY_LOG };
    this.logErrors = {};
    this.logOpen.set(true);
  }

  saveLog(): void {
    const f = this.log;
    const errors: Partial<Record<keyof LogForm, string>> = {};
    if (this.live && !f.assetId?.trim()) errors.asset = 'Enter the asset ID';
    else if (!f.asset) errors.asset = 'Select an asset';
    if (!f.start) errors.start = 'Enter the start time';
    if (!f.end) errors.end = 'Enter the end time';
    else if (f.start && hoursBetween(f.start, f.end) <= 0) errors.end = 'End time must be after the start time';
    if (!f.cause) errors.cause = 'Select a cause';
    this.logErrors = errors;
    if (Object.keys(errors).length) return;
    if (this.live) {
      // POST /api/downtime-tracking (AssetId is required by the server)
      if (this.saving()) return;
      const h = hoursBetween(f.start, f.end);
      this.saving.set(true);
      this.downtimeStore.save({
        assetId: f.assetId!.trim(),
        assetName: f.asset.trim() || f.assetId!.trim(),
        downtimeStart: new Date(f.start).toISOString(),
        downtimeEnd: new Date(f.end).toISOString(),
        totalDowntime: `${Math.floor(h)}h ${pad(Math.round((h % 1) * 60))}m`,
        reasonForDowntime: f.cause,
        impactLevel: null,
        status: 'Closed'
      }).subscribe({
        next: () => {
          this.saving.set(false);
          this.logOpen.set(false);
          this.toast.show(`Downtime logged for ${f.assetId} (${num(h, 2)} h)`);
        },
        error: (e) => {
          this.saving.set(false);
          this.toast.show(apiErrorMessage(e));
        }
      });
      return;
    }
    const id = nextId(this.events().map((e) => e.id), 'DT-', 5);
    this.events.update((list) => [...list, { id, ...f, status: 'Closed' }]);
    this.logOpen.set(false);
    this.toast.show(`${id} logged (${num(hoursBetween(f.start, f.end), 2)} h)`);
  }

  openSettings(): void {
    this.settingsDraft = { ...this.settings() };
    this.settingsError = '';
    this.settingsOpen.set(true);
  }

  saveSettings(): void {
    const target = Number(this.settingsDraft.availabilityTarget);
    if (!(target > 0 && target <= 100)) {
      this.settingsError = 'Enter a target between 0 and 100';
      return;
    }
    this.settings.set({ hourDecimals: Number(this.settingsDraft.hourDecimals) === 2 ? 2 : 1, availabilityTarget: target });
    this.settingsOpen.set(false);
    this.toast.show('Downtime settings saved');
  }

  resetSettings(): void {
    this.settingsDraft = { ...DT_DEFAULT_SETTINGS };
    this.settingsError = '';
  }
}
