import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';

/**
 * Movement & Custody Reports API (`/api/movement-custody-reports`).
 * Shapes mirror A360.MovementCustody.Api/Contracts/MovementCustodyReportContracts.cs (JSON is camelCase).
 */

export interface ReportColumn { key: string; label: string; }

export interface ReportSchedule {
  /** Daily, Weekly, Monthly or On Demand. */
  frequency: string;
  /** "Daily · 07:00", "On demand". */
  label: string;
  /** HH:mm (UTC). */
  time: string;
  dayOfWeek: string | null;
  dayOfMonth: number | null;
  formats: string[];
  recipients: string[];
  siteId: string | null;
  category: string | null;
  custodian: string | null;
  enabled: boolean;
  nextRunAt: string | null;
  lastRunAt: string | null;
  isDefault: boolean;
}

export interface ReportCatalogueItem {
  code: string;
  name: string;
  category: string;
  description: string;
  dataSources: string[];
  /** PDF, Excel, CSV. */
  formats: string[];
  /** A snapshot of now: no From / To. */
  snapshot: boolean;
  schedule: ReportSchedule;
  lastGeneratedAt: string | null;
}

/** KPI cards and the Report Catalogue. */
export interface ReportCatalogue {
  reportsInCatalogue: number;
  scheduled: number;
  onDemand: number;
  generatedToday: number;
  categories: number;
  byCategory: Record<string, number>;
  reports: ReportCatalogueItem[];
}

export interface ReportRun {
  id: string;
  reportCode: string;
  reportName: string;
  /** Manual or Scheduled. */
  trigger: string;
  format: string;
  generatedAt: string;
  generatedBy: string | null;
  from: string | null;
  to: string | null;
  siteId: string | null;
  category: string | null;
  custodian: string | null;
  rowCount: number;
  fileName: string;
  downloadable: boolean;
  recipients: string[];
  error: string | null;
}

export interface ReportDetail {
  report: ReportCatalogueItem;
  columns: ReportColumn[];
  /** Filters that apply: From, To, Site, Asset Category, Custodian. */
  filters: string[];
  defaultFrom: string;
  defaultTo: string;
  recentRuns: ReportRun[];
}

/** Run / Preview / Export filters. A To given as midnight means the end of that day. */
export interface ReportRunFilters {
  from?: string | null;
  to?: string | null;
  siteId?: string | null;
  category?: string | null;
  custodian?: string | null;
}

export interface ReportPreview {
  code: string;
  name: string;
  /** The filters as text. */
  filters: string;
  from: string;
  to: string;
  generatedAt: string;
  columns: ReportColumn[];
  rows: Record<string, string | null>[];
  totalRows: number;
  truncated: boolean;
  summary: Record<string, string>;
}

export interface ReportScheduleRequest {
  frequency: string;
  time?: string | null;
  dayOfWeek?: string | null;
  dayOfMonth?: number | null;
  formats?: string[] | null;
  /** User ids, usernames or emails (User Management). */
  recipients?: string[] | null;
  siteId?: string | null;
  category?: string | null;
  custodian?: string | null;
  enabled?: boolean | null;
}

export interface ReportOptionItem { id: string; name: string; }

export interface ReportOptions {
  sites: ReportOptionItem[];
  assetCategories: string[];
  custodians: ReportOptionItem[];
  reportCategories: string[];
  formats: string[];
  frequencies: string[];
}

@Injectable({ providedIn: 'root' })
export class McReportsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}movement-custody-reports`;
  private code = (code: string): string => `${this.base}/${encodeURIComponent(code)}`;

  /** GET /movement-custody-reports: KPI cards and the catalogue. */
  catalogue(search = '', category = ''): Observable<ReportCatalogue> {
    return this.http.get<ReportCatalogue>(this.base, { params: mcParams({ search, category }) });
  }
  /** GET /movement-custody-reports/options: Site, Asset Category and Custodian lists, formats and frequencies. */
  options(): Observable<ReportOptions> {
    return this.http.get<ReportOptions>(`${this.base}/options`, { params: mcParams() });
  }
  /** GET /movement-custody-reports/runs: generated runs, newest first (of one report when code is given). */
  runs(code = '', limit = 50): Observable<ReportRun[]> {
    return this.http.get<ReportRun[]>(`${this.base}/runs`, { params: mcParams({ code, limit }) });
  }
  /** GET /movement-custody-reports/runs/{id}/download */
  downloadRun(id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/runs/${encodeURIComponent(id)}/download`, { responseType: 'blob', observe: 'response' });
  }
  /** GET /movement-custody-reports/{code}: columns, applicable filters, default period and recent runs. */
  detail(code: string): Observable<ReportDetail> {
    return this.http.get<ReportDetail>(this.code(code), { params: mcParams() });
  }
  /** POST /movement-custody-reports/{code}/preview */
  preview(code: string, filters: ReportRunFilters, limit = 100): Observable<ReportPreview> {
    return this.http.post<ReportPreview>(`${this.code(code)}/preview`, { ...filters, clientId: environment.clientId }, { params: mcParams({ limit }) });
  }
  /** GET /movement-custody-reports/{code}/export?format=pdf|excel|csv (recorded as a run). */
  export(code: string, format: string, filters: ReportRunFilters): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.code(code)}/export`, {
      params: mcParams({ format: format.toLowerCase(), ...filters }),
      responseType: 'blob',
      observe: 'response'
    });
  }
  /** GET /movement-custody-reports/{code}/schedule */
  schedule(code: string): Observable<ReportSchedule> {
    return this.http.get<ReportSchedule>(`${this.code(code)}/schedule`, { params: mcParams() });
  }
  /** PUT /movement-custody-reports/{code}/schedule */
  updateSchedule(code: string, body: ReportScheduleRequest): Observable<ReportSchedule> {
    return this.http.put<ReportSchedule>(`${this.code(code)}/schedule`, body, { params: mcParams() });
  }
}
