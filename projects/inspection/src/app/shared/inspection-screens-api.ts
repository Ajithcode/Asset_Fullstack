import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService, environment } from 'shared-ui';
import { INSPECTION_API } from './inspection-api';
import { Checklist } from './inspection.models';

// Screen endpoints of the Inspection service (InspectionScreenEndpoints.cs, PriorityEndpoints.cs,
// InspectionStatusEndpoints.cs): tiles (/summary), picker values (/form-options), the plan calendar, publishing a
// checklist, and the priority master. The CRUD lists stay in inspection-api.ts.

export interface ScreenOption {
  value: string;
  label: string;
}

/** An active inspection type with the defaults a form copies from it. */
export interface TypeOption {
  code: string;
  name: string;
  category: string;
  frequency: string;
  priority: string;
  checklistCode: string;
  checklistName: string;
}

export interface CountBy {
  name: string;
  count: number;
}

export interface InspectionTypeSummary {
  total: number;
  active: number;
  inactive: number;
  byCategory: CountBy[];
  byFrequency: CountBy[];
}

export interface InspectionTypeFormOptions {
  categories: string[];
  frequencies: string[];
  applicableAssetModes: ScreenOption[];
  assetTypes: string[];
  standards: string[];
  priorities: string[];
  /** Published checklists: value = checklist code, label = "name vX.Y". */
  checklists: ScreenOption[];
  statuses: string[];
}

export interface InspectionPlanSummary {
  total: number;
  active: number;
  inactive: number;
  dueNext7Days: number;
  overdue: number;
  unassigned: number;
}

export interface InspectionPlanFormOptions {
  inspectionTypes: TypeOption[];
  frequencies: string[];
  scopeTypes: ScreenOption[];
  assignees: string[];
  assets: ScreenOption[];
  locations: string[];
  departments: string[];
  checklists: ScreenOption[];
  statuses: string[];
}

/** One Schedule Calendar entry: an inspection, or a plan occurrence no inspection exists for yet (source "Plan"). */
export interface CalendarEntry {
  /** yyyy-MM-dd */
  date: string;
  /** Scheduled, Completed or Overdue */
  state: string;
  /** Inspection or Plan */
  source: string;
  inspectionId: string | null;
  inspectionCode: string | null;
  title: string;
  planCode: string | null;
  planName: string | null;
  inspectionType: string;
  assignedTo: string | null;
  status: string | null;
}

export interface CalendarDay {
  date: string;
  scheduled: number;
  completed: number;
  overdue: number;
  entries: CalendarEntry[];
}

export interface InspectionCalendar {
  year: number;
  month: number;
  scheduled: number;
  completed: number;
  overdue: number;
  days: CalendarDay[];
}

export interface InspectionSummary {
  total: number;
  byStatus: CountBy[];
  overdue: number;
  dueToday: number;
}

export interface NewInspectionFormOptions {
  inspectionTypes: TypeOption[];
  priorities: string[];
  sites: string[];
  departments: string[];
  plans: ScreenOption[];
  triggers: string[];
  scopes: string[];
  categories: string[];
  referenceStandards: string[];
  checklists: ScreenOption[];
  assignees: string[];
  assets: ScreenOption[];
  descriptionMaxLength: number;
  referenceFormat: string;
}

export interface ChecklistSummary {
  total: number;
  active: number;
  draft: number;
  archived: number;
  templates: number;
}

export interface ChecklistFormOptions {
  inspectionTypes: TypeOption[];
  categories: string[];
  assetCategories: string[];
  assetTypes: string[];
  modules: string[];
  scorings: string[];
  owners: string[];
  statuses: string[];
}

/** Priority master (/api/inspection-priorities). */
export interface InspectionPriority {
  id: string;
  priorityCode: string;
  priorityName: string;
  responseTime: string;
  completionSla: string;
  colour: string;
  escalationRule: string;
  isActive: boolean;
  status: string | null;
}

export interface InspectionSummaryItem {
  inspectionCode: string;
  title: string;
  type: string;
  category: string | null;
  status: string | null;
  dueDate: string | null;
  completedAt: string | null;
  overallResult: string | null;
}

export interface FindingSummaryItem {
  findingCode: string;
  title: string;
  severity: string;
  status: string | null;
  inspectionCode: string;
}

export interface CalibrationSummaryItem {
  instrumentCode: string;
  instrumentName: string;
  nextDue: string | null;
  lastResult: string | null;
  status: string | null;
  valid: boolean;
}

/** GET /api/inspection-status?assetIds=: per asset code, the last inspection, overdue ones, open findings, calibration. */
export interface AssetInspectionStatus {
  assetId: string;
  lastInspection: InspectionSummaryItem | null;
  overdue: InspectionSummaryItem[];
  openFindings: FindingSummaryItem[];
  calibration: CalibrationSummaryItem[];
}

/** Values merged without duplicates (case-insensitive), first spelling kept. */
export function mergeValues(...lists: (readonly (string | null | undefined)[])[]): string[] {
  const seen = new Map<string, string>();
  for (const list of lists) {
    for (const v of list) {
      const t = (v ?? '').trim();
      if (t && !seen.has(t.toLowerCase())) seen.set(t.toLowerCase(), t);
    }
  }
  return [...seen.values()];
}

/**
 * Screen reads of the Inspection service. Summaries are fetched on demand (pages call refresh after a save);
 * form options are read once per session and kept in signals.
 */
@Injectable({ providedIn: 'root' })
export class InspectionScreensApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  readonly typeOptions = signal<InspectionTypeFormOptions | null>(null);
  readonly planOptions = signal<InspectionPlanFormOptions | null>(null);
  readonly inspectionOptions = signal<NewInspectionFormOptions | null>(null);
  readonly checklistOptions = signal<ChecklistFormOptions | null>(null);
  /** Active priority names from the priority master (empty until loaded, or when the master is empty). */
  readonly priorityNames = signal<string[]>([]);

  readonly typeSummary = signal<InspectionTypeSummary | null>(null);
  readonly planSummary = signal<InspectionPlanSummary | null>(null);
  readonly inspectionSummary = signal<InspectionSummary | null>(null);
  readonly checklistSummary = signal<ChecklistSummary | null>(null);

  private readonly requested = new Set<string>();

  // ---------------------------------------------------------------- form options (once per session)

  loadTypeOptions(): void {
    this.once('type-options', () => this.http.get<InspectionTypeFormOptions>(`${INSPECTION_API}inspection-types/form-options`), this.typeOptions);
  }

  loadPlanOptions(): void {
    this.once('plan-options', () => this.http.get<InspectionPlanFormOptions>(`${INSPECTION_API}inspection-plans/form-options`), this.planOptions);
  }

  loadInspectionOptions(): void {
    this.once('inspection-options', () => this.http.get<NewInspectionFormOptions>(`${INSPECTION_API}inspections/form-options`), this.inspectionOptions);
  }

  loadChecklistOptions(): void {
    this.once('checklist-options', () => this.http.get<ChecklistFormOptions>(`${INSPECTION_API}checklists/form-options`), this.checklistOptions);
  }

  /** GET /api/inspection-priorities: active priority names, in the order the master returns them. */
  loadPriorities(): void {
    if (this.requested.has('priorities')) return;
    this.requested.add('priorities');
    this.priorities().subscribe({
      next: (rows) => this.priorityNames.set(mergeValues(rows.filter((p) => p.isActive !== false && p.status !== 'Inactive').map((p) => p.priorityName))),
      error: () => this.requested.delete('priorities')
    });
  }

  // ---------------------------------------------------------------- summaries (refresh after changes)

  refreshTypeSummary(): void {
    this.http.get<InspectionTypeSummary>(`${INSPECTION_API}inspection-types/summary`).subscribe({ next: (s) => this.typeSummary.set(s), error: () => undefined });
  }

  refreshPlanSummary(): void {
    this.http.get<InspectionPlanSummary>(`${INSPECTION_API}inspection-plans/summary`).subscribe({ next: (s) => this.planSummary.set(s), error: () => undefined });
  }

  refreshInspectionSummary(): void {
    this.http.get<InspectionSummary>(`${INSPECTION_API}inspections/summary`).subscribe({ next: (s) => this.inspectionSummary.set(s), error: () => undefined });
  }

  refreshChecklistSummary(): void {
    this.http.get<ChecklistSummary>(`${INSPECTION_API}checklists/summary`).subscribe({ next: (s) => this.checklistSummary.set(s), error: () => undefined });
  }

  // ---------------------------------------------------------------- other reads / actions

  /** GET /api/inspection-plans/calendar for one month (1-12). */
  calendar(year: number, month: number, filters: { planCode?: string; inspectionType?: string; assignedTo?: string } = {}): Observable<InspectionCalendar> {
    let params = new HttpParams().set('year', year).set('month', month);
    for (const [k, v] of Object.entries(filters)) if (v) params = params.set(k, v);
    return this.http.get<InspectionCalendar>(`${INSPECTION_API}inspection-plans/calendar`, { params });
  }

  /** POST /api/checklists/{id}/publish: a draft with at least one section with a task becomes Published. */
  publishChecklist(id: string): Observable<Checklist> {
    return this.http.post<Checklist>(`${INSPECTION_API}checklists/${id}/publish`, {});
  }

  /** GET /api/inspection-status?assetIds=a,b (asset codes, up to 500). */
  inspectionStatus(assetCodes: string[]): Observable<AssetInspectionStatus[]> {
    return this.http.get<AssetInspectionStatus[]>(`${INSPECTION_API}inspection-status`, { params: new HttpParams().set('assetIds', assetCodes.join(',')) });
  }

  priorities(): Observable<InspectionPriority[]> {
    return this.http.get<InspectionPriority[]>(`${INSPECTION_API}inspection-priorities`);
  }

  priority(id: string): Observable<InspectionPriority> {
    return this.http.get<InspectionPriority>(`${INSPECTION_API}inspection-priorities/${id}`);
  }

  /** POST (no id) or PUT (id) /api/inspection-priorities; PUT replaces every field, so send the whole record. */
  savePriority(p: Partial<InspectionPriority>): Observable<InspectionPriority> {
    const actor = this.auth.getUserEmail() || 'unknown';
    const body = {
      priorityName: p.priorityName,
      responseTime: p.responseTime ?? '',
      completionSla: p.completionSla ?? '',
      colour: p.colour ?? '',
      escalationRule: p.escalationRule ?? '',
      isActive: p.isActive ?? true,
      status: p.status ?? (p.isActive === false ? 'Inactive' : 'Active')
    };
    return p.id
      ? this.http.put<InspectionPriority>(`${INSPECTION_API}inspection-priorities/${p.id}`, { ...body, updatedBy: actor })
      : this.http.post<InspectionPriority>(`${INSPECTION_API}inspection-priorities`, {
          ...body,
          createdBy: actor,
          clientId: environment.clientId,
          tenantId: environment.tenantId
        });
  }

  deletePriority(id: string): Observable<unknown> {
    return this.http.delete(`${INSPECTION_API}inspection-priorities/${id}`);
  }

  private once<T>(key: string, call: () => Observable<T>, target: { set(v: T): void }): void {
    if (this.requested.has(key)) return;
    this.requested.add(key);
    call().subscribe({ next: (v) => target.set(v), error: () => this.requested.delete(key) });
  }
}
