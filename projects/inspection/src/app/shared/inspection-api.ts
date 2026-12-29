import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, switchMap, tap } from 'rxjs';
import { AuthService, DateScopeService, SiteScopeService, environment, toTime } from 'shared-ui';
import {
  CalibrationInstrument,
  Checklist,
  DefectMaster,
  FailureReasonMaster,
  FindingBulkResult,
  FindingEvidence,
  FindingEvidenceInfo,
  FindingFormOptions,
  FindingHistoryEntry,
  FindingScreenSummary,
  FindingSeverityMatrix,
  Inspection,
  InspectionAudit,
  InspectionFinding,
  InspectionPlan,
  InspectionTask,
  InspectionType,
  NotificationTemplate,
  NumberingSequence,
  ReportTemplate,
  SeverityMaster,
  SignatureAndStamp,
  TaskCategory,
  WorkingCalendar
} from './inspection.models';

/** Inspection service routes, reached through the API gateway. */
export const INSPECTION_API = `${environment.inspectionApiUrl}api/`;

/** Readable message for a failed call: first validation error, the server's `message`, or the status. */
export function apiErrorMessage(err: unknown): string {
  if (!(err instanceof HttpErrorResponse)) return 'Something went wrong.';
  if (err.status === 0) return 'Inspection service is unreachable.';
  const body = err.error;
  if (body?.errors && typeof body.errors === 'object') {
    const first = Object.values(body.errors as Record<string, string[]>).flat()[0];
    if (first) return first;
  }
  if (typeof body?.message === 'string') return body.message;
  if (typeof body?.title === 'string') return body.title;
  if (err.status === 404) return 'Record not found.';
  return `Request failed (${err.status}).`;
}

/**
 * In-memory copy of one API resource. Pages read `items()` and call `load()` on init; `save()` creates
 * when the record has no id, otherwise updates, and keeps `items()` in step with the server.
 */
export class ResourceStore<T extends InspectionAudit> {
  readonly items = signal<T[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly loaded = signal(false);
  readonly count = computed(() => this.items().length);

  constructor(
    private readonly http: HttpClient,
    private readonly auth: AuthService,
    readonly resource: string
  ) {}

  /** Fetches the list once; pass `force` to refetch. */
  load(force = false): void {
    if ((this.loaded() || this.loading()) && !force) return;
    this.loading.set(true);
    this.error.set(null);
    this.http.get<T[]>(this.url()).subscribe({
      next: (rows) => {
        this.items.set(rows);
        this.loaded.set(true);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(apiErrorMessage(err));
        this.loading.set(false);
      }
    });
  }

  byId(id: string | null | undefined): T | undefined {
    return id ? this.items().find((r) => r.id === id) : undefined;
  }

  save(record: Partial<T>): Observable<T> {
    const actor = this.auth.getUserEmail() || 'unknown';
    if (record.id) {
      return this.http
        .put<T>(this.url(record.id), { ...record, updatedBy: actor })
        .pipe(tap((saved) => this.items.update((rows) => rows.map((r) => (r.id === saved.id ? saved : r)))));
    }
    const body = { ...record, createdBy: actor, clientId: environment.clientId, tenantId: environment.tenantId };
    return this.http.post<T>(this.url(), body).pipe(tap((saved) => this.items.update((rows) => [saved, ...rows])));
  }

  /** Puts a record another route returned (e.g. a workflow action) into `items()`. */
  upsert(saved: T): void {
    this.items.update((rows) => (rows.some((r) => r.id === saved.id) ? rows.map((r) => (r.id === saved.id ? saved : r)) : [saved, ...rows]));
  }

  remove(id: string): Observable<unknown> {
    return this.http.delete(this.url(id)).pipe(tap(() => this.items.update((rows) => rows.filter((r) => r.id !== id))));
  }

  private url(id?: string): string {
    return `${INSPECTION_API}${this.resource}${id ? `/${id}` : ''}`;
  }
}

/** One store per Inspection resource, shared by every page so data loads once per session. */
@Injectable({ providedIn: 'root' })
export class InspectionApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  readonly types = this.store<InspectionType>('inspection-types');
  readonly taskCategories = this.store<TaskCategory>('task-categories');
  readonly tasks = this.store<InspectionTask>('inspection-tasks');
  readonly checklists = this.store<Checklist>('checklists');
  readonly plans = this.store<InspectionPlan>('inspection-plans');
  readonly inspections = this.store<Inspection>('inspections');
  readonly findings = this.store<InspectionFinding>('inspection-findings');
  readonly instruments = this.store<CalibrationInstrument>('calibration-instruments');
  readonly signatures = this.store<SignatureAndStamp>('signatures-and-stamps');
  readonly notificationTemplates = this.store<NotificationTemplate>('notification-templates');
  readonly reportTemplates = this.store<ReportTemplate>('report-templates');
  readonly sequences = this.store<NumberingSequence>('numbering-sequences');
  readonly calendars = this.store<WorkingCalendar>('holiday-and-working-calendars');
  // Lookup masters behind the Findings pages' Settings (Severity, Defects & Failure Reasons).
  readonly severities = this.store<SeverityMaster>('severities');
  readonly defects = this.store<DefectMaster>('defects');
  readonly failureReasons = this.store<FailureReasonMaster>('failure-reasons');

  // Read-only views for the Findings sub pages, Task Board and Finding sign-off: they filter the records loaded above
  // by the header's site and date range. No extra API calls.

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header */
  private readonly dateScope = inject(DateScopeService);

  /** Inspections at the header's site (those without a site stay visible). */
  readonly scopedInspections = computed(() =>
    this.inspections.items().filter((i) => !i.siteName || this.siteScope.matches(i.siteName))
  );

  /**
   * Header-site inspections that happened in the header's date range (completed, else started, else scheduled day).
   * Upcoming inspections not yet started stay visible: they are a forward-looking schedule.
   */
  readonly datedInspections = computed(() => {
    if (this.dateScope.isAll()) return this.scopedInspections();
    const today = new Date().setHours(0, 0, 0, 0);
    return this.scopedInspections().filter((i) => {
      if (!i.startedAt && !i.completedAt) {
        const t = toTime(i.scheduledStart ?? i.dueDate);
        if (t !== null && t >= today) return true;
      }
      return this.dateScope.matches(i.completedAt ?? i.startedAt ?? i.scheduledStart ?? i.dueDate);
    });
  });

  /**
   * Findings whose inspection is at the header's site and that were raised in the header's date range; findings not
   * linked to a placed inspection stay visible for the site.
   */
  readonly scopedFindings = computed(() => {
    const rows = this.findings.items().filter((f) => this.dateScope.matches(f.createdAt));
    if (this.siteScope.isAll()) return rows;
    const out = new Set(
      this.inspections
        .items()
        .filter((i) => !!i.siteName && !this.siteScope.matches(i.siteName))
        .map((i) => i.inspectionCode)
    );
    return rows.filter((f) => !out.has(f.inspectionCode));
  });

  private store<T extends InspectionAudit>(resource: string): ResourceStore<T> {
    return new ResourceStore<T>(this.http, this.auth, resource);
  }
}

export interface FindingBulkUpdate {
  ids: string[];
  status?: string;
  owner?: string;
  assignedTo?: string;
  priority?: string;
  dueDate?: string;
  actionTargetDate?: string;
}

export interface FindingVerifyRequest {
  /** 'Verified' | 'NotVerified' | 'Partial' */
  result: string;
  verifiedBy: string;
  /** ISO date-time, not in the future */
  verifiedAt: string;
  remarks?: string;
  evidenceIds?: string[];
}

export interface CorrectiveActionRequest {
  description?: string;
  assignedTo?: string;
  actionType?: string;
  /** yyyy-MM-dd */
  targetDate?: string;
  priority?: string;
  workOrder?: string;
}

/** Local datetime-local value ('2026-12-29T14:05') to ISO, clamped to now (the server rejects future times). */
export function pastIso(local: string | null | undefined): string {
  const t = local ? Date.parse(local) : NaN;
  return new Date(isNaN(t) ? Date.now() : Math.min(t, Date.now())).toISOString();
}

/**
 * Findings screen routes (InspectionFindingScreenEndpoints.cs): tiles, severity rules, form options, history, evidence,
 * corrective action, verification and bulk actions. Every write returns the finding, which replaces the copy in
 * `InspectionApi.findings` so all pages stay in step. Lists keep coming from the findings store: it follows the
 * header's site/date, these routes do not (so /board and /groups are not used).
 */
@Injectable({ providedIn: 'root' })
export class FindingScreenApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly api = inject(InspectionApi);
  private readonly siteScope = inject(SiteScopeService);
  private readonly dateScope = inject(DateScopeService);
  private readonly base = `${INSPECTION_API}inspection-findings`;

  readonly options = signal<FindingFormOptions | null>(null);
  readonly matrix = signal<FindingSeverityMatrix | null>(null);
  private readonly summaryData = signal<FindingScreenSummary | null>(null);
  private optionsLoading = false;
  private matrixLoading = false;

  /** True while the header shows all sites and all dates, i.e. the tenant-wide server figures match the page. */
  readonly unscoped = computed(() => this.siteScope.isAll() && this.dateScope.isAll());

  /** Server tiles while `unscoped()`; null otherwise (pages then count their scoped list). */
  readonly summary = computed(() => (this.unscoped() ? this.summaryData() : null));

  loadOptions(force = false): void {
    if ((this.options() || this.optionsLoading) && !force) return;
    this.optionsLoading = true;
    this.http.get<FindingFormOptions>(`${this.base}/form-options`).subscribe({
      next: (o) => {
        this.options.set(o);
        this.optionsLoading = false;
      },
      error: () => (this.optionsLoading = false)
    });
  }

  loadMatrix(force = false): void {
    if ((this.matrix() || this.matrixLoading) && !force) return;
    this.matrixLoading = true;
    this.http.get<FindingSeverityMatrix>(`${this.base}/severity-matrix`).subscribe({
      next: (m) => {
        this.matrix.set(m);
        this.matrixLoading = false;
      },
      error: () => (this.matrixLoading = false)
    });
  }

  loadSummary(): void {
    this.http.get<FindingScreenSummary>(`${this.base}/summary`).subscribe({ next: (s) => this.summaryData.set(s), error: () => undefined });
  }

  history(id: string): Observable<FindingHistoryEntry[]> {
    return this.http.get<FindingHistoryEntry[]>(`${this.base}/${id}/history`);
  }

  evidence(id: string): Observable<FindingEvidence[]> {
    return this.http.get<FindingEvidence[]>(`${this.base}/${id}/evidence`);
  }

  /** Multipart upload (jpg/jpeg/png/webp/mp4/mov, up to 100 MB each, 10 per call). */
  uploadEvidence(id: string, files: File[], info: FindingEvidenceInfo = {}): Observable<InspectionFinding> {
    const form = new FormData();
    files.forEach((f) => form.append('files', f, f.name));
    for (const [k, v] of Object.entries(info)) if (v !== undefined && v !== null && v !== '') form.append(k, String(v));
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/evidence`, form));
  }

  linkEvidence(
    id: string,
    body: FindingEvidenceInfo & { url: string; fileName?: string; contentType?: string; sizeBytes?: number }
  ): Observable<InspectionFinding> {
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/evidence/link`, body));
  }

  /** 404 for older file-name-only evidence (those can only be deleted). */
  updateEvidence(id: string, evidenceId: string, body: FindingEvidenceInfo): Observable<InspectionFinding> {
    return this.write(this.http.put<InspectionFinding>(`${this.base}/${id}/evidence/${encodeURIComponent(evidenceId)}`, body));
  }

  /** 204, then the finding is re-read so its evidence and counts stay right. */
  deleteEvidence(id: string, evidenceId: string): Observable<InspectionFinding> {
    return this.write(
      this.http.delete(`${this.base}/${id}/evidence/${encodeURIComponent(evidenceId)}`).pipe(switchMap(() => this.reread(id)))
    );
  }

  /** 409 when the finding already has an action or is closed. */
  addAction(id: string, body: CorrectiveActionRequest): Observable<InspectionFinding> {
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/corrective-action`, body));
  }

  updateAction(id: string, body: CorrectiveActionRequest): Observable<InspectionFinding> {
    return this.write(this.http.put<InspectionFinding>(`${this.base}/${id}/corrective-action`, body));
  }

  /** 409 once the action is Completed or Verified. */
  deleteAction(id: string): Observable<InspectionFinding> {
    return this.write(this.http.delete(`${this.base}/${id}/corrective-action`).pipe(switchMap(() => this.reread(id))));
  }

  /** 'Open' | 'In Progress' | 'Completed' (Completed sends the finding to Pending Verification). */
  setActionStatus(id: string, status: string, remarks?: string): Observable<InspectionFinding> {
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/corrective-action/status`, { status, remarks }));
  }

  addRemark(id: string, text: string): Observable<InspectionFinding> {
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/remarks`, { text }));
  }

  /** Needs a completed action / Pending Verification. Verified closes, NotVerified reopens, Partial = In Progress. */
  verify(id: string, body: FindingVerifyRequest): Observable<InspectionFinding> {
    return this.write(this.http.post<InspectionFinding>(`${this.base}/${id}/verify`, body));
  }

  /** Up to 200 ids; Closed is refused per item (findings close through verification). */
  bulkUpdate(body: FindingBulkUpdate): Observable<FindingBulkResult[]> {
    return this.http.post<FindingBulkResult[]>(`${this.base}/bulk-update`, body).pipe(tap((rows) => this.applyBulk(rows)));
  }

  bulkVerify(body: Omit<FindingVerifyRequest, 'evidenceIds'> & { ids: string[] }): Observable<FindingBulkResult[]> {
    return this.http.post<FindingBulkResult[]>(`${this.base}/bulk-verify`, body).pipe(tap((rows) => this.applyBulk(rows)));
  }

  /** Signed-in user's name (default verifier / remark author). */
  currentUser(): string {
    return this.auth.getUser()?.userName || this.auth.getUserEmail() || '';
  }

  private applyBulk(rows: FindingBulkResult[]): void {
    rows.forEach((r) => r.finding && this.api.findings.upsert(r.finding));
    if (rows.some((r) => r.succeeded)) this.afterWrite();
  }

  private reread(id: string): Observable<InspectionFinding> {
    return this.http.get<InspectionFinding>(`${this.base}/${id}`);
  }

  private write(call: Observable<InspectionFinding>): Observable<InspectionFinding> {
    return call.pipe(
      tap((saved) => {
        this.api.findings.upsert(saved);
        this.afterWrite();
      })
    );
  }

  /** Tiles and "findings without an action" change with every write. */
  private afterWrite(): void {
    if (this.summaryData()) this.loadSummary();
    if (this.options()) this.loadOptions(true);
  }
}

/** "3 findings verified. 1 failed (FND-1: reason)." for a bulk response. */
export function bulkMessage(rows: FindingBulkResult[], verb: string, codeOf: (id: string) => string = (id) => id): string {
  const ok = rows.filter((r) => r.succeeded).length;
  const failed = rows.filter((r) => !r.succeeded);
  const head = `${ok} finding${ok === 1 ? '' : 's'} ${verb}.`;
  if (!failed.length) return head;
  const first = failed[0]!;
  return `${head} ${failed.length} failed${first.error ? ` (${codeOf(first.id)}: ${first.error})` : ''}.`;
}
