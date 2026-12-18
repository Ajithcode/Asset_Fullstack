import { Injectable, inject } from '@angular/core';
import { Observable, defer, delay, of, throwError } from 'rxjs';
import { AuthService, SAMPLE_ASSETS, SAMPLE_SITES, mockOnly } from 'shared-ui';
import { CURRENT_USER, money, percent } from '../shared/analytics-common';
import {
  ReportFrequency, ReportModule, ReportPeriod, ReportSchedule, ReportStatus, SR_FORMATS, SR_MODULES, SR_STATUSES, SR_TODAY, StandardReport,
  defaultReportPeriod
} from './standard-reports.data';
import { WEEKDAYS, formatPeriod, nextRun } from './standard-reports.util';

// STATIC DEMO: Standard Reports are kept in memory (no Report Analytics API). The service keeps the API-shaped methods
// (list, options, summary, calendar, details, generate, edit, delete, export, report period, schedule) and answers them
// from the sample reports below. Asset Movement reports carry tag readings generated for their reporting period.

export interface PreviewRow {
  label: string;
  value: number;
  display: string;
  /** Share of the total (count / money / hours), or the gap to the average (percent) */
  share: string;
}

/** Filters, sorting and paging for the report list. */
export interface StandardReportQuery {
  search?: string;
  category?: string;
  frequency?: string;
  status?: string;
  periodFrom?: string;
  periodTo?: string;
  timeZone?: string;
  includeTime?: boolean;
  sortBy?: string;
  sortDirection?: 'asc' | 'desc';
  page?: number;
  pageSize?: number;
}

/** Report fields in the shape the API uses. */
export interface CreateStandardReportRequest {
  reportName: string;
  description: string;
  category: string;
  reportPeriodFrom: string | null;
  reportPeriodTo: string | null;
  timeZone: string;
  includeTime: boolean;
  frequency: string;
  nextScheduledOn: string | null;
  reviewDueOn: string | null;
  status: string;
  createdBy: string;
  tenantId: string;
  clientId: string;
  reportType: string;
}

/** Schedule fields in the shape the API uses. */
export interface ScheduleStandardReportRequest {
  frequency: string;
  nextScheduledOn: string | null;
  timeZone: string;
  updatedBy: string;
  days: (string | number)[];
  time: string;
  format: string;
  recipients: string[];
}

/** What the "New report" dialog collects. Dates are wall-clock 'YYYY-MM-DD' / 'YYYY-MM-DDTHH:mm'. */
export interface NewStandardReport {
  name: string;
  description: string;
  module: ReportModule;
  reportType: string;
  period: ReportPeriod;
  frequency: ReportFrequency;
  status: ReportStatus;
  nextScheduled: string | null;
  reviewDue: string | null;
}

/** Report record in the shape the API uses (every field optional). */
type StandardReportDto = Record<string, unknown>;

/** Category / report type dropdowns. */
export interface StandardReportOptions {
  categories: string[];
  reportTypes: string[];
}

/** The four tiles. */
export interface StandardReportSummary {
  totalReports: number;
  withDateFilters: number;
  scheduled: number;
  updatedThisMonth: number;
}

/** Marker counts on one calendar day. */
export interface CalendarMarks {
  generated: number;
  scheduled: number;
  review: number;
}

/** One reading of an Asset Movement report. */
export interface MovementRecord {
  timestamp: string;
  localTime: string;
  tagId: string;
  assetId: string | null;
  assetRegistrationId: string | null;
  assetName: string | null;
  category: string | null;
  subCategory: string | null;
  deviceId: string | null;
  zoneName: string | null;
  zoneCode: string | null;
}

/** A report plus its rows for the saved period, mapped for the viewer. */
export interface StandardReportDetails {
  report: StandardReport;
  /** False for a report type without data behind it */
  hasData: boolean;
  /** Readings per date */
  rows: PreviewRow[];
  records: MovementRecord[];
  truncated: boolean;
}

const FREQUENCIES: ReportFrequency[] = ['Daily', 'Weekly', 'Monthly', 'Quarterly', 'On demand'];
const SCHEDULE_FREQUENCIES = FREQUENCIES.filter((f) => f !== 'On demand');

/** Table column key → API sortBy field. */
export const SR_SORT_FIELDS: Record<string, string> = {
  name: 'reportName',
  module: 'category',
  period: 'reportPeriod',
  generatedOn: 'generatedOn',
  nextScheduled: 'nextScheduled',
  frequency: 'frequency',
  status: 'status'
};

/** The report type with readings behind it (the viewer and CSV export show its rows). */
const MOVEMENT_TYPE = 'Asset Movement';

const REPORT_TYPES = [
  MOVEMENT_TYPE, 'Asset Register', 'Work Orders', 'Inspection Findings', 'Depreciation', 'Stock Levels', 'Certificates', 'Throughput',
  'Device Health', 'Warranties'
];

/** Readings shown per report at most (the API truncates the same way). */
const MAX_RECORDS = 2000;

function pad(n: number): string {
  return String(n).padStart(2, '0');
}

/** 'YYYY-MM-DDTHH:mm', n days from today, so the demo list always looks current. */
function daysFromToday(n: number, time = '08:00'): string {
  const d = new Date(`${SR_TODAY}T00:00`);
  d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${time}`;
}

/** Current local wall clock 'YYYY-MM-DDTHH:mm'. */
function nowStamp(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** Sample reports. */
const SEED_REPORTS: StandardReportDto[] = [
  { reportId: 'SR-1001', reportName: 'Asset Register Summary', description: 'All registered assets by category, site and status.', category: 'Assets', reportType: 'Asset Register', frequency: 'Monthly', status: 'Ready', createdBy: 'isha.verma@example.com', reportPeriodFrom: daysFromToday(-30, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-1, '07:30'), nextScheduledOn: daysFromToday(29), createdAt: daysFromToday(-90), updatedAt: daysFromToday(-1, '07:30') },
  { reportId: 'SR-1002', reportName: 'Preventive Maintenance Compliance', description: 'PM work orders completed on time vs. scheduled.', category: 'Maintenance', reportType: 'Work Orders', frequency: 'Weekly', status: 'Scheduled', createdBy: 'aarav.mehta@example.com', reportPeriodFrom: daysFromToday(-7, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-7, '06:00'), nextScheduledOn: daysFromToday(1, '06:00'), createdAt: daysFromToday(-60), updatedAt: daysFromToday(-7), schedule: { frequency: 'Weekly', days: ['Monday'], time: '06:00', format: 'PDF', recipients: ['maintenance.leads@example.com'] } },
  { reportId: 'SR-1003', reportName: 'Inspection Findings by Site', description: 'Open and closed findings with severity breakdown.', category: 'Inspection', reportType: 'Inspection Findings', frequency: 'Monthly', status: 'Needs review', createdBy: 'neha.kulkarni@example.com', reportPeriodFrom: daysFromToday(-30, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-2, '09:15'), reviewDueOn: daysFromToday(3, '00:00'), createdAt: daysFromToday(-45), updatedAt: daysFromToday(-2) },
  { reportId: 'SR-1004', reportName: 'Asset Depreciation Schedule', description: 'Book value and depreciation by asset class.', category: 'Financial', reportType: 'Depreciation', frequency: 'Quarterly', status: 'Ready', createdBy: 'sanjay.patil@example.com', reportPeriodFrom: daysFromToday(-90, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-5, '10:00'), nextScheduledOn: daysFromToday(85), createdAt: daysFromToday(-180), updatedAt: daysFromToday(-40) },
  { reportId: 'SR-1005', reportName: 'Spare Parts Stock Levels', description: 'Stock on hand, reorder points and stock-outs.', category: 'Inventory', reportType: 'Stock Levels', frequency: 'Weekly', status: 'Scheduled', createdBy: 'vikram.joshi@example.com', reportPeriodFrom: daysFromToday(-7, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-7, '05:30'), nextScheduledOn: daysFromToday(2, '05:30'), createdAt: daysFromToday(-30), updatedAt: daysFromToday(-7), schedule: { frequency: 'Weekly', days: ['Wednesday'], time: '05:30', format: 'Excel', recipients: ['stores@example.com'] } },
  { reportId: 'SR-1006', reportName: 'Certificate Expiry Tracker', description: 'Compliance certificates expiring in the next 90 days.', category: 'Audit & Compliance', reportType: 'Certificates', frequency: 'Monthly', status: 'Ready', createdBy: 'kabir.shah@example.com', reportPeriodFrom: daysFromToday(0, '00:00'), reportPeriodTo: daysFromToday(90, '23:59'), generatedOn: daysFromToday(-3, '08:45'), nextScheduledOn: daysFromToday(27), createdAt: daysFromToday(-120), updatedAt: daysFromToday(-3) },
  { reportId: 'SR-1007', reportName: 'Production Throughput', description: 'Jobs completed, cycle time and delays by line.', category: 'WIP / Operations', reportType: 'Throughput', frequency: 'Daily', status: 'Ready', createdBy: 'rohan.desai@example.com', reportPeriodFrom: daysFromToday(-1, '00:00'), reportPeriodTo: daysFromToday(-1, '23:59'), generatedOn: daysFromToday(0, '06:00'), nextScheduledOn: daysFromToday(1, '06:00'), createdAt: daysFromToday(-20), updatedAt: daysFromToday(0) },
  { reportId: 'SR-1008', reportName: 'IoT Device Health', description: 'Offline devices, battery levels and signal quality.', category: 'Tracking & IoT', reportType: 'Device Health', frequency: 'Daily', status: 'Scheduled', createdBy: 'ananya.rao@example.com', reportPeriodFrom: daysFromToday(-1, '00:00'), reportPeriodTo: daysFromToday(-1, '23:59'), generatedOn: daysFromToday(0, '05:00'), nextScheduledOn: daysFromToday(1, '05:00'), createdAt: daysFromToday(-15), updatedAt: daysFromToday(0), schedule: { frequency: 'Daily', days: [], time: '05:00', format: 'CSV', recipients: ['iot.ops@example.com'] } },
  { reportId: 'SR-1009', reportName: 'Asset Movement Log', description: 'Tag readings and zone changes for tracked assets.', category: 'Movement & Custody', reportType: MOVEMENT_TYPE, frequency: 'Weekly', status: 'Ready', createdBy: 'aarav.mehta@example.com', reportPeriodFrom: daysFromToday(-7, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-1, '18:00'), nextScheduledOn: daysFromToday(6, '18:00'), createdAt: daysFromToday(-25), updatedAt: daysFromToday(-1) },
  { reportId: 'SR-1010', reportName: 'Warranty Expiry Summary', description: 'Contracts and warranties ending this quarter.', category: 'Contracts & Warranty', reportType: 'Warranties', frequency: 'On demand', status: 'Ready', createdBy: 'isha.verma@example.com', reportPeriodFrom: daysFromToday(-14, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-1, '16:20'), createdAt: daysFromToday(-10), updatedAt: daysFromToday(-1) },
  { reportId: 'SR-1011', reportName: 'Warehouse Zone Movements', description: 'Asset movements between zones at Central Warehouse.', category: 'Tracking & IoT', reportType: MOVEMENT_TYPE, frequency: 'Daily', status: 'Ready', createdBy: 'ananya.rao@example.com', reportPeriodFrom: daysFromToday(-2, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(0, '07:00'), nextScheduledOn: daysFromToday(1, '07:00'), createdAt: daysFromToday(-12), updatedAt: daysFromToday(0) },
  { reportId: 'SR-1012', reportName: 'High-Value Asset Trail', description: 'Movement trail of IT and electrical equipment above INR 5,00,000.', category: 'Assets', reportType: MOVEMENT_TYPE, frequency: 'Monthly', status: 'Needs review', createdBy: 'kabir.shah@example.com', reportPeriodFrom: daysFromToday(-30, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), generatedOn: daysFromToday(-2, '11:40'), reviewDueOn: daysFromToday(2, '00:00'), createdAt: daysFromToday(-70), updatedAt: daysFromToday(-2) },
  { reportId: 'SR-1013', reportName: 'Breakdown & Reliability', description: 'Breakdowns, downtime, MTBF and MTTR by asset class.', category: 'Maintenance', reportType: 'Work Orders', frequency: 'Monthly', status: 'Draft', createdBy: 'aarav.mehta@example.com', reportPeriodFrom: daysFromToday(-30, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), createdAt: daysFromToday(-4), updatedAt: daysFromToday(-4) },
  { reportId: 'SR-1014', reportName: 'Custody Check-out Register', description: 'Assets checked out to staff, with return dates.', category: 'Movement & Custody', reportType: MOVEMENT_TYPE, frequency: 'On demand', status: 'Draft', createdBy: 'vikram.joshi@example.com', reportPeriodFrom: daysFromToday(-14, '00:00'), reportPeriodTo: daysFromToday(0, '23:59'), createdAt: daysFromToday(-3), updatedAt: daysFromToday(-3) }
];

// ----- Asset Movement readings -----

/** Tracked assets of the shared register (those carrying an IoT tag), plus untagged readings. */
interface Tagged { assetId: string | null; reg: string | null; name: string | null; category: string | null; sub: string | null; tagId: string | null; siteId: string | null; gateway: string | null }
const TAGGED_ASSETS: Tagged[] = mockOnly(
  () => [
    ...SAMPLE_ASSETS.filter((a) => a.device).map((a): Tagged => ({
      assetId: a.tag, reg: a.registrationId, name: a.name, category: a.category, sub: a.subCategory, tagId: a.device!.tagId, siteId: a.siteId, gateway: a.device!.gateway
    })),
    { assetId: null, reg: null, name: null, category: null, sub: null, tagId: null, siteId: null, gateway: null }
  ],
  []
);

/** Zones of the sample sites, as "Zone A" with a code per site. */
const ZONES = SAMPLE_SITES.flatMap((site) => site.zones.map((zone) => ({ name: zone, code: `Z-${site.code}-${zone.replace(/\s+/g, '').toUpperCase()}`, siteId: site.id })));

function noise(k: number, salt: number): number {
  const x = Math.sin((k + 1) * 12.9898 + salt * 78.233) * 43758.5453;
  return x - Math.floor(x);
}

function seedOf(id: string): number {
  let h = 0;
  for (const c of id) h = (h * 31 + c.charCodeAt(0)) % 100_003;
  return h;
}

/** Tag readings for each day of the report period (deterministic per report). */
function movementData(report: StandardReport): { totalRecords: number; truncated: boolean; dates: { date: string; recordCount: number; records: MovementRecord[] }[] } {
  const seed = seedOf(report.id);
  const start = new Date(`${report.period.start}T00:00:00Z`);
  const end = new Date(`${report.period.end}T00:00:00Z`);
  const days = Math.min(92, Math.max(1, Math.round((end.getTime() - start.getTime()) / 86_400_000) + 1));
  const dates: { date: string; recordCount: number; records: MovementRecord[] }[] = [];
  let total = 0;
  let kept = 0;
  for (let d = 0; d < days; d++) {
    const day = new Date(start.getTime() + d * 86_400_000);
    const date = day.toISOString().slice(0, 10);
    const weekend = day.getUTCDay() === 0 || day.getUTCDay() === 6;
    const count = Math.round((weekend ? 6 : 18) + noise(seed + d, 1) * (weekend ? 8 : 22));
    const records: MovementRecord[] = [];
    for (let i = 0; i < count; i++) {
      const k = seed * 7 + d * 97 + i;
      if (!TAGGED_ASSETS.length) break;
      const asset = TAGGED_ASSETS[Math.floor(noise(k, 2) * TAGGED_ASSETS.length)];
      const siteZones = ZONES.filter((z) => !asset.siteId || z.siteId === asset.siteId);
      const zone = siteZones[Math.floor(noise(k, 3) * siteZones.length)];
      const minutes = Math.floor(((i + noise(k, 4)) / count) * 24 * 60);
      const local = `${date} ${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}:${pad(Math.floor(noise(k, 5) * 60))}`;
      // Asia/Kolkata is UTC+5:30
      const utc = new Date(Date.parse(`${local.replace(' ', 'T')}Z`) - 5.5 * 3_600_000).toISOString();
      if (kept < MAX_RECORDS) {
        records.push({
          timestamp: utc,
          localTime: local,
          tagId: asset.tagId ?? `TAG-${String(9000 + (k % 40)).padStart(4, '0')}`,
          assetId: asset.assetId,
          assetRegistrationId: asset.reg,
          assetName: asset.name,
          category: asset.category,
          subCategory: asset.sub,
          deviceId: asset.gateway ?? `GW-0${1 + (k % 3)}`,
          zoneName: zone.name,
          zoneCode: zone.code
        });
        kept++;
      }
    }
    total += count;
    dates.push({ date, recordCount: count, records });
  }
  return { totalRecords: total, truncated: kept < total, dates };
}

/** The filtered list as a workbook (xlsx) or CSV text. */
async function listFile(reports: StandardReport[], format: 'xlsx' | 'csv'): Promise<Blob> {
  const XLSX = await import('xlsx');
  const rows = reports.map((r) => ({
    'Report ID': r.id,
    'Report Name': r.name,
    Category: r.module,
    'Report Type': r.reportType,
    'Reporting Period': formatPeriod(r.period),
    'Generated On': r.generatedOn.replace('T', ' '),
    'Next Scheduled': (r.nextScheduled ?? '').replace('T', ' '),
    Frequency: r.frequency,
    Status: r.status,
    Owner: r.owner
  }));
  const sheet = XLSX.utils.json_to_sheet(rows);
  if (format === 'csv') return new Blob([XLSX.utils.sheet_to_csv(sheet)], { type: 'text/csv;charset=utf-8' });
  const book = XLSX.utils.book_new();
  XLSX.utils.book_append_sheet(book, sheet, 'Standard Reports');
  const data = XLSX.write(book, { bookType: 'xlsx', type: 'array' }) as ArrayBuffer;
  return new Blob([data], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
}

function notFound(): Observable<never> {
  return throwError(() => ({ status: 404, message: 'This report no longer exists.' }));
}

/** Standard reports (static demo data, kept in memory). */
@Injectable({ providedIn: 'root' })
export class StandardReportsService {
  private readonly auth = inject(AuthService);

  /** Reports on the current page. */
  reports: StandardReport[] = [];
  /** Total matching reports (all pages). */
  totalCount = 0;
  /** The applied reporting period (sent as periodFrom / periodTo). */
  period: ReportPeriod = defaultReportPeriod();
  /** Every demo report (all pages); `reports` holds the current page. Built after `period`, which toReport uses. */
  private all: StandardReport[] = SEED_REPORTS.map((dto) => this.toReport(dto));
  private seq = 1000 + SEED_REPORTS.length;

  get today(): string {
    return SR_TODAY;
  }

  find(id: string): StandardReport | undefined {
    return this.all.find((r) => r.id === id);
  }

  /** Every report matching the filters (all pages), sorted. */
  private matching(query: StandardReportQuery): StandardReport[] {
    const q = (query.search ?? '').trim().toLowerCase();
    const from = (query.periodFrom ?? '').slice(0, 10);
    const to = (query.periodTo ?? '').slice(0, 10);
    let list = this.all.filter(
      (r) =>
        (!q || r.name.toLowerCase().includes(q) || r.description.toLowerCase().includes(q) || r.id.toLowerCase().includes(q)) &&
        (!query.category || r.module === query.category) &&
        (!query.frequency || r.frequency === query.frequency) &&
        (!query.status || r.status === query.status) &&
        // Reporting period overlaps the applied period
        (!from || !r.hasDateFilter || r.period.end >= from) &&
        (!to || !r.hasDateFilter || r.period.start <= to)
    );
    const field = Object.entries(SR_SORT_FIELDS).find(([, api]) => api === query.sortBy)?.[0] as keyof StandardReport | undefined;
    if (field) {
      const dir = query.sortDirection === 'desc' ? -1 : 1;
      const key = (r: StandardReport) => (field === 'period' ? r.period.start : String(r[field] ?? ''));
      list = [...list].sort((x, y) => key(x).localeCompare(key(y)) * dir);
    }
    return list;
  }

  /** Filters, sorts and pages the report list. */
  load(query: StandardReportQuery): Observable<StandardReport[]> {
    return defer(() => {
      const list = this.matching(query);
      this.totalCount = list.length;
      const size = query.pageSize ?? list.length;
      const page = Math.max(1, query.page ?? 1);
      this.reports = list.slice((page - 1) * size, page * size);
      return of(this.reports);
    }).pipe(delay(150));
  }

  /** Category / report type dropdowns. */
  options(): Observable<StandardReportOptions> {
    return of({ categories: [...SR_MODULES], reportTypes: [...REPORT_TYPES] });
  }

  /** The four tiles, across every report (not just the current page). */
  summary(_timeZone: string): Observable<StandardReportSummary> {
    return defer(() => {
      const month = SR_TODAY.slice(0, 7);
      return of({
        totalReports: this.all.length,
        withDateFilters: this.all.filter((r) => r.hasDateFilter).length,
        scheduled: this.all.filter((r) => r.status === 'Scheduled' || !!r.schedule).length,
        updatedThisMonth: this.all.filter((r) => r.updatedOn.startsWith(month)).length
      });
    });
  }

  /** Calendar markers for a month (1-12), keyed by 'YYYY-MM-DD'. */
  calendar(year: number, month: number, _timeZone: string): Observable<Record<string, CalendarMarks>> {
    return defer(() => {
      const prefix = `${year}-${pad(month)}`;
      const marks: Record<string, CalendarMarks> = {};
      const mark = (day: string | null | undefined, key: keyof CalendarMarks) => {
        if (!day || !day.startsWith(prefix)) return;
        const d = day.slice(0, 10);
        marks[d] ??= { generated: 0, scheduled: 0, review: 0 };
        marks[d][key]++;
      };
      for (const r of this.all) {
        mark(r.generatedOn, 'generated');
        mark(r.nextScheduled, 'scheduled');
        mark(r.reviewDue, 'review');
      }
      return of(marks);
    });
  }

  /** Apply Dates: saves the period on the given reports. */
  applyPeriodTo(reportIds: string[], period: ReportPeriod): Observable<{ updatedCount: number; notFound: string[] }> {
    return defer(() => {
      const ids = new Set(reportIds);
      let updatedCount = 0;
      this.all = this.all.map((r) => {
        if (!ids.has(r.id)) return r;
        updatedCount++;
        return { ...r, period: { ...period }, hasDateFilter: true, updatedOn: SR_TODAY };
      });
      const notFound = reportIds.filter((id) => !this.all.some((r) => r.id === id));
      return of({ updatedCount, notFound });
    }).pipe(delay(150));
  }

  /** The report plus its rows for the saved period (rows only for Asset Movement reports). */
  details(report: StandardReport): Observable<StandardReportDetails> {
    return defer(() => {
      const fresh = this.find(report.id);
      if (!fresh) return notFound();
      const data = fresh.reportType === MOVEMENT_TYPE ? movementData(fresh) : null;
      const total = data?.totalRecords ?? 0;
      const rows: PreviewRow[] = (data?.dates ?? []).map((d) => ({
        label: d.date,
        value: d.recordCount,
        display: d.recordCount.toLocaleString('en-US'),
        share: total ? `${((d.recordCount / total) * 100).toFixed(1)}%` : '0%'
      }));
      const records = (data?.dates ?? []).flatMap((d) => d.records);
      const withPreview: StandardReport = {
        ...fresh,
        preview: { dimension: 'date', measure: data ? 'Readings' : fresh.preview.measure, unit: 'count', total }
      };
      return of({ report: withPreview, hasData: !!data, rows, records, truncated: !!data?.truncated });
    }).pipe(delay(150));
  }

  /** Records a run (Generated On = now, status Ready). */
  generate(report: StandardReport): Observable<StandardReport> {
    return defer(() => {
      const updated = this.update(report.id, (r) => ({
        ...r,
        generatedOn: nowStamp(),
        status: r.status === 'Needs review' ? r.status : 'Ready',
        updatedOn: SR_TODAY
      }));
      return updated ? of(updated) : notFound();
    }).pipe(delay(300));
  }

  /** Saves the edited definition. */
  edit(report: StandardReport, form: NewStandardReport): Observable<StandardReport> {
    return defer(() => {
      const request = this.toRequest(form);
      const current = this.find(report.id);
      if (!current) return notFound();
      const fresh = this.toReport({
        ...request,
        reportId: current.id,
        createdBy: current.owner,
        generatedOn: current.generatedOn || null,
        updatedAt: nowStamp(),
        schedule: current.schedule ? { ...current.schedule, days: this.scheduleDays(current.schedule) } : null
      });
      const updated = this.update(report.id, () => ({ ...fresh, schedule: current.schedule }));
      return of(updated ?? fresh);
    }).pipe(delay(150));
  }

  /** Deletes the report. */
  remove(report: StandardReport): Observable<void> {
    return defer(() => {
      if (!this.find(report.id)) return notFound();
      this.all = this.all.filter((r) => r.id !== report.id);
      this.reports = this.reports.filter((r) => r.id !== report.id);
      return of(undefined);
    }).pipe(delay(150));
  }

  /** The whole filtered table (every page) as xlsx or csv. */
  exportList(query: StandardReportQuery, format: 'xlsx' | 'csv'): Observable<Blob> {
    return defer(async () => listFile(this.matching(query), format));
  }

  private userEmail(): string {
    return this.auth.getUserEmail() || CURRENT_USER.email || 'demo.user@example.com';
  }

  /** Adds a new report; emits the created report. */
  create(form: NewStandardReport): Observable<StandardReport> {
    return defer(() => {
      const report = this.toReport({ ...this.toRequest(form), reportId: `SR-${++this.seq}`, createdAt: nowStamp(), updatedAt: nowStamp() });
      this.all = [report, ...this.all];
      return of(report);
    }).pipe(delay(150));
  }

  private toRequest(form: NewStandardReport): CreateStandardReportRequest {
    const p = form.period;
    const includeTime = !!(p.startTime && p.endTime);
    return {
      reportName: form.name.trim(),
      description: form.description.trim(),
      category: form.module,
      reportPeriodFrom: `${p.start}T${p.startTime ?? '00:00'}`,
      reportPeriodTo: `${p.end}T${p.endTime ?? '23:59'}`,
      timeZone: p.timeZone,
      includeTime,
      frequency: form.frequency,
      nextScheduledOn: form.nextScheduled ? `${form.nextScheduled.slice(0, 10)}T${form.nextScheduled.slice(11, 16) || '00:00'}` : '',
      reviewDueOn: form.reviewDue ? `${form.reviewDue}T00:00` : '',
      status: form.status,
      createdBy: this.userEmail(),
      tenantId: 'demo',
      clientId: 'demo',
      reportType: form.reportType.trim()
    };
  }

  private scheduleDays(schedule: ReportSchedule): (string | number)[] {
    return schedule.frequency === 'Daily' ? [] : schedule.frequency === 'Weekly' ? [WEEKDAYS[schedule.day]] : [schedule.day];
  }

  /** Remember the applied reporting period; the page reloads with it. */
  applyPeriod(period: ReportPeriod): void {
    this.period = { ...period };
  }

  /**
   * Saves the schedule; emits the updated report.
   * days: weekday name for Weekly, day of month for Monthly / Quarterly, empty for Daily.
   */
  saveSchedule(report: StandardReport, schedule: ReportSchedule): Observable<StandardReport> {
    return defer(() => {
      const next = nextRun(schedule, SR_TODAY);
      const updated = this.update(report.id, (r) => ({
        ...r,
        schedule: { ...schedule, recipients: [...schedule.recipients] },
        frequency: schedule.frequency,
        nextScheduled: `${next}T${schedule.time}`,
        status: r.status === 'Needs review' ? r.status : 'Scheduled',
        updatedOn: SR_TODAY
      }));
      return updated ? of(updated) : notFound();
    }).pipe(delay(150));
  }

  formatValue(report: StandardReport, value: number): string {
    switch (report.preview.unit) {
      case 'money':
        return money(value);
      case 'percent':
        return percent(value);
      case 'hours':
        return `${value.toLocaleString('en-US')} h`;
      default:
        return value.toLocaleString('en-US');
    }
  }

  /** Changes the stored report and the copy on the current page. */
  private update(id: string, change: (r: StandardReport) => StandardReport): StandardReport | undefined {
    const current = this.find(id);
    if (!current) return undefined;
    const updated = change(current);
    this.all = this.all.map((r) => (r.id === id ? updated : r));
    this.reports = this.reports.map((r) => (r.id === id ? updated : r));
    return updated;
  }

  /** Saved schedule from the report record (schedule object or top-level fields); null when it has none. */
  private toSchedule(dto: StandardReportDto): ReportSchedule | null {
    const src = (dto['schedule'] && typeof dto['schedule'] === 'object' ? dto['schedule'] : dto) as StandardReportDto;
    const recipients = Array.isArray(src['recipients']) ? (src['recipients'] as unknown[]).filter((x): x is string => typeof x === 'string') : [];
    const time = str(src, 'time', 'scheduleTime').slice(0, 5);
    const frequency = SCHEDULE_FREQUENCIES.find((f) => f.toLowerCase() === str(src, 'frequency').toLowerCase());
    if (!frequency || !time || !recipients.length) return null;
    const first = Array.isArray(src['days']) ? (src['days'] as unknown[])[0] : undefined;
    let day = 1;
    if (frequency === 'Weekly') {
      const i = typeof first === 'number' ? first : WEEKDAYS.findIndex((w) => w.toLowerCase() === String(first ?? '').toLowerCase());
      day = i >= 0 && i <= 6 ? i : 1;
    } else if (frequency !== 'Daily') {
      const n = Number(first);
      day = Number.isInteger(n) && n >= 1 && n <= 28 ? n : 1;
    }
    const format = SR_FORMATS.find((f) => f.toLowerCase() === str(src, 'format').toLowerCase()) ?? 'PDF';
    return { frequency, day, time, recipients, format };
  }

  private toReport(dto: StandardReportDto): StandardReport {
    const from = str(dto, 'reportPeriodFrom', 'periodFrom');
    const to = str(dto, 'reportPeriodTo', 'periodTo');
    const includeTime = dto['includeTime'] === true;
    const updatedOn = str(dto, 'updatedAt', 'updatedOn', 'modifiedAt', 'createdAt', 'createdOn');
    return {
      id: str(dto, 'reportId', 'id', 'standardReportId'),
      name: str(dto, 'reportName', 'name') || 'Untitled report',
      module: str(dto, 'category', 'categoryName') || '—',
      description: str(dto, 'description'),
      reportType: str(dto, 'reportType'),
      owner: str(dto, 'owner', 'createdBy') || '—',
      period: {
        start: (from || this.period.start).slice(0, 10),
        end: (to || this.period.end).slice(0, 10),
        startTime: includeTime && from.length > 10 ? from.slice(11, 16) : null,
        endTime: includeTime && to.length > 10 ? to.slice(11, 16) : null,
        timeZone: str(dto, 'timeZone') || this.period.timeZone
      },
      generatedOn: wallClock(str(dto, 'generatedOn', 'lastGeneratedOn', 'generatedAt')) ?? '',
      nextScheduled: wallClock(str(dto, 'nextScheduledOn', 'nextScheduled')),
      reviewDue: wallClock(str(dto, 'reviewDueOn', 'reviewDue'))?.slice(0, 10) ?? null,
      frequency: pick(FREQUENCIES, str(dto, 'frequency'), 'On demand'),
      status: pick(SR_STATUSES, str(dto, 'status'), 'Draft'),
      hasDateFilter: !!(from || to),
      updatedOn: (wallClock(updatedOn) ?? '').slice(0, 10),
      schedule: this.toSchedule(dto),
      preview: { dimension: 'category', measure: str(dto, 'reportType') || 'Records', unit: 'count', total: 0 }
    };
  }
}

function str(dto: StandardReportDto, ...keys: string[]): string {
  for (const k of keys) {
    const v = dto[k];
    if (typeof v === 'string' && v) return v;
  }
  return '';
}

/** Case-insensitive match against a known list ("needs_review" / "NeedsReview" → "Needs review"). */
function pick<T extends string>(list: readonly T[], value: string, fallback: T): T {
  const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
  return list.find((x) => norm(x) === norm(value)) ?? fallback;
}

/** API timestamp → 'YYYY-MM-DDTHH:mm' (or 'YYYY-MM-DD'), as the wall-clock time that was stored. */
function wallClock(value: string): string | null {
  if (!value || value.startsWith('0001-01-01')) return null;
  return value.length > 10 ? value.slice(0, 16) : value.slice(0, 10);
}

/**
 * Wall-clock date/time → ISO string for the API. The report's time zone is sent separately (timeZone),
 * so the wall-clock value is written as-is with a 'Z' suffix and read back the same way.
 */
export function toApiDate(day: string, time: string): string {
  return `${day}T${time}:00.000Z`;
}
