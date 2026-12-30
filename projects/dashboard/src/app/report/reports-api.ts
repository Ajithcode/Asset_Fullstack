import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../../../src/environments/environment';

// ===== Dashboard › Reports (Dashboard service, GET {dashboardApiUrl}api/dashboards/reports…). DTOs per ReportsOverviewContracts.cs =====

/** Filter bar values sent with every call. Empty values are left out (no filter). There is no site: reports do not belong to one. */
export interface ReportsQuery {
  days: number;
  module?: string;
  /** File type as the library shows it: PDF, XLSX or CSV (compared case-insensitively). */
  type?: string;
  owner?: string;
}

/** GET …/reports/filters */
export interface ReportsFiltersDto {
  modules: string[];
  types: string[];
  owners: string[];
  days: number[];
  defaultDays: number;
}

/** value / change are null when there is no data to work them out from. */
export interface ReportsKpiDto {
  value: number | null;
  percent: number | null;
  change: number | null;
}

export interface ReportsMostViewedDto {
  source: string;
  code: string;
  name: string;
  views: number;
}

export interface ReportsFreshnessDto {
  value: number | null;
  target: number;
  /** "On Target" or "Below SLA"; null without a value. */
  status: string | null;
  fresh: number;
  schedules: number;
}

export interface ReportsCardsDto {
  totalReports: ReportsKpiDto;
  scheduledReports: ReportsKpiDto;
  reportsGenerated: ReportsKpiDto;
  mostViewed: ReportsMostViewedDto | null;
  dataFreshness: ReportsFreshnessDto;
  pendingApprovals: number;
}

export interface ReportsActivityPointDto {
  label: string;
  from: string;
  to: string;
  generated: number;
  viewed: number;
  exported: number;
  scheduled: number;
}

export interface ReportsSliceDto {
  name: string;
  count: number;
  percent: number;
}

/** key: pending-approval, failed-deliveries, active-schedules or stale-data (only those with a count). */
export interface ReportsInsightDto {
  key: string;
  severity: string;
  count: number;
  message: string;
}

/** One report of the library. source: standard, custom or engine. */
export interface ReportsRowDto {
  source: string;
  id: string;
  code: string;
  name: string;
  description: string | null;
  module: string;
  lastUpdated: string | null;
  owner: string;
  /** PDF, XLSX or CSV; null when it has neither a schedule nor an export. */
  type: string | null;
  status: string | null;
  views: number;
  isFavorite: boolean;
  /** Only custom reports can be starred (PUT {reportAnalyticsApiUrl}api/custom-reports/{code}/favorite). */
  canFavorite: boolean;
  isMine: boolean;
}

export interface ReportsScheduleRowDto {
  source: string;
  /** For the engine: POST {sharedPlatformApiUrl}api/reporting-engine/schedules/{id}/pause or /resume. */
  id: string;
  reportCode: string;
  name: string;
  /** e.g. "Every Monday at 08:00 (Asia/Kolkata)" */
  schedule: string;
  recipients: number;
  nextRunAt: string | null;
  isActive: boolean;
  lastRunAt: string | null;
  lastStatus: string | null;
  isStale: boolean;
  /** False for custom reports: their schedule is saved, but no service runs it. */
  isRun: boolean;
}

export interface ReportsChannelDto {
  key: string;
  name: string;
  count: number;
  succeeded: number | null;
  successRate: number | null;
}

export interface ReportsDeliveryDto {
  successRate: number | null;
  succeeded: number;
  total: number;
  channels: ReportsChannelDto[];
}

export interface ReportsActivityRowDto {
  user: string | null;
  action: string;
  /** e.g. Created "Asset Register" */
  message: string;
  at: string;
}

export interface ReportsAssetHeadlineDto {
  totalAssets: number;
  activePercent: number | null;
  critical: number;
}

/** viewUrl / downloadUrl are API paths of the service that holds the report (downloadUrl null when it has none). */
export interface ReportsPreviewDto {
  report: ReportsRowDto;
  generatedAt: string | null;
  assets: ReportsAssetHeadlineDto | null;
  viewUrl: string;
  downloadUrl: string | null;
}

/** GET …/reports */
export interface ReportsOverviewDto {
  from: string;
  to: string;
  generatedAt: string;
  cards: ReportsCardsDto;
  activity: ReportsActivityPointDto[];
  byModule: ReportsSliceDto[];
  insights: ReportsInsightDto[];
  schedules: ReportsScheduleRowDto[];
  preview: ReportsPreviewDto | null;
  mostViewed: ReportsMostViewedDto[];
  delivery: ReportsDeliveryDto;
  recentActivity: ReportsActivityRowDto[];
}

/** The paged "View All" lists (DashboardPage&lt;T&gt;). */
export interface ReportsPage<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export type LibraryTab = 'all' | 'favorites' | 'shared' | 'mine';

/** The service's largest page. */
export const REPORTS_MAX_PAGE = 100;

@Injectable({ providedIn: 'root' })
export class ReportsDashboardApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.dashboardApiUrl}api/dashboards/reports`;

  private params(q: ReportsQuery, extra: Record<string, string | number | undefined> = {}): HttpParams {
    let p = new HttpParams().set('days', q.days);
    for (const [k, v] of Object.entries({ module: q.module, type: q.type, owner: q.owner, ...extra })) {
      if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
    }
    return p;
  }

  filters(): Observable<ReportsFiltersDto> {
    return this.http.get<ReportsFiltersDto>(`${this.base}/filters`);
  }

  overview(q: ReportsQuery): Observable<ReportsOverviewDto> {
    return this.http.get<ReportsOverviewDto>(this.base, { params: this.params(q) });
  }

  /** Report Library: one tab, searched by name, id, description and owner; last updated first. */
  library(q: ReportsQuery, tab: LibraryTab, search: string, page: number, pageSize: number): Observable<ReportsPage<ReportsRowDto>> {
    return this.http.get<ReportsPage<ReportsRowDto>>(`${this.base}/library`, { params: this.params(q, { tab, search: search.trim() || undefined, page, pageSize }) });
  }

  schedules(q: ReportsQuery, page = 1, pageSize = REPORTS_MAX_PAGE): Observable<ReportsPage<ReportsScheduleRowDto>> {
    return this.http.get<ReportsPage<ReportsScheduleRowDto>>(`${this.base}/schedules`, { params: this.params(q, { page, pageSize }) });
  }

  activity(q: ReportsQuery, page = 1, pageSize = REPORTS_MAX_PAGE): Observable<ReportsPage<ReportsActivityRowDto>> {
    return this.http.get<ReportsPage<ReportsActivityRowDto>>(`${this.base}/activity`, { params: this.params(q, { page, pageSize }) });
  }

  /** reportId is the report's code or id; source tells reports with the same code apart. */
  preview(reportId: string, source?: string): Observable<ReportsPreviewDto> {
    let params = new HttpParams().set('reportId', reportId);
    if (source) params = params.set('source', source);
    return this.http.get<ReportsPreviewDto>(`${this.base}/preview`, { params });
  }

  /** Export: the dashboard, the report library and the schedules as an Excel file. */
  export(q: ReportsQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/export`, { params: this.params(q), responseType: 'blob', observe: 'response' });
  }

  /** PUT {reportAnalyticsApiUrl}api/custom-reports/{code}/favorite (custom reports only). */
  setFavorite(code: string, isFavorite: boolean): Observable<unknown> {
    return this.http.put(`${environment.reportAnalyticsApiUrl}api/custom-reports/${encodeURIComponent(code)}/favorite`, { isFavorite });
  }

  /** POST {sharedPlatformApiUrl}api/reporting-engine/schedules/{id}/pause|resume (Reporting Engine schedules only). */
  setEngineSchedule(id: string, active: boolean): Observable<unknown> {
    return this.http.post(`${environment.sharedPlatformApiUrl}api/reporting-engine/schedules/${encodeURIComponent(id)}/${active ? 'resume' : 'pause'}`, {});
  }

  /** Downloads a preview's downloadUrl: an API path of Report Analytics (custom reports) or the Reporting Engine. */
  download(source: string, path: string): Observable<HttpResponse<Blob>> {
    const root = source === 'custom' ? environment.reportAnalyticsApiUrl : environment.sharedPlatformApiUrl;
    return this.http.get(`${root}${path.replace(/^\//, '')}`, { responseType: 'blob', observe: 'response' });
  }
}

/** Saves a blob response under its Content-Disposition name (or the fallback). */
export function saveBlob(res: HttpResponse<Blob>, fallback: string): void {
  const cd = res.headers.get('content-disposition') ?? '';
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd);
  const name = m ? decodeURIComponent(m[1] ?? m[2]) : fallback;
  const url = URL.createObjectURL(res.body as Blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
