import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { Criticality, TaskRecord, TaskStatus } from './task.model';

/**
 * Task Master API of the WIP service (port 5440): /api/task-masters (task library) and
 * /api/checklist-masters (Checklist Template dropdown). Maps the API rows onto TaskRecord.
 */

interface EscalationDto {
  level: number | null;
  afterMinutes: number | null;
  escalateTo: string | null;
  text: string | null;
}

/** TaskMasterResponse (camelCase) */
interface TaskDto {
  id: string;
  taskCode: string;
  taskName: string;
  category: string;
  taskType: string;
  linkedAssetType: string;
  criticality: string;
  estimatedHours: number;
  skillRole: string | null;
  description: string | null;
  status: string | null;
  checklistMasterId: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  tags: string[] | null;
  frequency: string | null;
  teamSize: number | null;
  requiresDowntime: boolean;
  captureOutput: boolean;
  requirePhotoEvidence: boolean;
  requiresApproval: boolean;
  permitRequired: boolean;
  referenceDocument: string | null;
  workAid: string | null;
  slaTargetHours: number | null;
  escalations: EscalationDto[] | null;
  instructions: string[] | null;
  ppe: string[] | null;
}

interface TaskPageDto {
  items: TaskDto[];
  totalCount: number;
}

/** GET /api/task-masters/summary */
export interface TaskSummary {
  total: number;
  active: number;
  draft: number;
  inactive: number;
}

/** GET /api/task-masters/filter-options (standard lists merged with values in use) */
export interface TaskOptions {
  categories: string[];
  taskTypes: string[];
  linkedAssetTypes: string[];
  skillRoles: string[];
  criticalities: string[];
  statuses: string[];
  frequencies: string[];
  ppeOptions: string[];
}

/** Checklist Template choice from GET /api/checklist-masters */
export interface ChecklistChoice {
  id: string;
  label: string;
}

/** Row of GET /api/checklist-items/asset/{assetId} (ChecklistItemResponse) */
export interface AssetChecklistItem {
  id: string;
  itemId: string;
  checklistId: string | null;
  itemDescription: string;
  responseType: string | null;
  isCritical: boolean;
  sequenceOrder: number | null;
}

/** Filters of GET /api/task-masters/export */
export interface TaskExportFilter { search?: string; category?: string; taskType?: string; assetType?: string; status?: string }

const STATUSES: TaskStatus[] = ['Active', 'Draft', 'Inactive'];
const CRITICALITIES: Criticality[] = ['Low', 'Medium', 'High'];

function toTask(d: TaskDto): TaskRecord {
  const esc = [...(d.escalations ?? [])].sort((a, b) => (a.level ?? 0) - (b.level ?? 0));
  const stamp = d.updatedAt ?? d.createdAt;
  return {
    id: d.id,
    code: d.taskCode,
    name: d.taskName,
    category: d.category,
    taskType: d.taskType,
    assetType: d.linkedAssetType,
    criticality: CRITICALITIES.find((c) => c.toLowerCase() === (d.criticality ?? '').toLowerCase()) ?? 'Medium',
    status: STATUSES.find((s) => s.toLowerCase() === (d.status ?? '').toLowerCase()) ?? 'Draft',
    description: d.description ?? '',
    tags: d.tags ?? [],
    estHours: d.estimatedHours ?? 0,
    frequency: d.frequency ?? 'As per Schedule',
    skill: d.skillRole ?? '',
    teamSize: d.teamSize ?? 1,
    requiresDowntime: d.requiresDowntime,
    captureOutput: d.captureOutput,
    requirePhoto: d.requirePhotoEvidence,
    requireApproval: d.requiresApproval,
    checklistTemplate: d.checklistMasterId ?? '',
    referenceDoc: d.referenceDocument ?? '',
    workAid: d.workAid ?? '',
    slaHours: d.slaTargetHours ?? 0,
    escalation1: esc[0]?.text ?? '',
    escalation2: esc[1]?.text ?? '',
    instructions: d.instructions ?? [],
    ppe: d.ppe ?? [],
    permitRequired: d.permitRequired,
    updatedOn: stamp ? stamp.slice(0, 10) : '',
    updatedBy: d.updatedBy ?? d.createdBy ?? '',
  };
}

/** SaveTaskMasterRequest body. A blank taskCode lets the API assign the next TSK code. */
function toRequest(t: TaskRecord) {
  const escalations = [t.escalation1, t.escalation2]
    .map((text, i) => ({ level: i + 1, afterMinutes: null, escalateTo: null, text: text?.trim() || null }))
    .filter((e) => !!e.text);
  return {
    taskCode: t.code || null,
    taskName: t.name.trim(),
    category: t.category,
    taskType: t.taskType,
    linkedAssetTypeId: null,
    linkedAssetType: t.assetType,
    criticality: t.criticality,
    estimatedHours: t.estHours ?? 0,
    estimatedTime: null,
    skillRole: t.skill || null,
    description: t.description || null,
    status: t.status,
    checklistMasterId: t.checklistTemplate || null,
    checklist: null,
    clientId: null,
    tenantId: null,
    userName: null,
    tags: t.tags,
    frequency: t.frequency,
    teamSize: t.teamSize,
    requiresDowntime: t.requiresDowntime,
    captureOutput: t.captureOutput,
    requirePhotoEvidence: t.requirePhoto,
    requiresApproval: t.requireApproval,
    permitRequired: t.permitRequired,
    referenceDocument: t.referenceDoc ?? '',
    workAid: t.workAid ?? '',
    slaTarget: null,
    slaTargetHours: t.slaHours ?? 0,
    escalations,
    instructions: t.instructions,
    ppe: t.ppe,
  };
}

@Injectable({ providedIn: 'root' })
export class TaskMasterApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/task-masters`;

  /** All tasks (the page filters, sorts and exports locally). */
  list(): Observable<TaskRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'taskCode');
    return this.http.get<TaskPageDto>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toTask)));
  }

  summary(): Observable<TaskSummary> {
    return this.http.get<TaskSummary>(`${this.base}/summary`);
  }

  options(): Observable<TaskOptions> {
    return this.http.get<TaskOptions>(`${this.base}/filter-options`);
  }

  create(t: TaskRecord): Observable<TaskRecord> {
    return this.http.post<TaskDto>(this.base, toRequest({ ...t, code: '' })).pipe(map(toTask));
  }

  update(t: TaskRecord): Observable<TaskRecord> {
    return this.http.put<TaskDto>(`${this.base}/${encodeURIComponent(t.id ?? '')}`, toRequest(t)).pipe(map(toTask));
  }

  setStatus(t: TaskRecord, status: TaskStatus): Observable<TaskRecord> {
    return this.http.patch<TaskDto>(`${this.base}/${encodeURIComponent(t.id ?? '')}/status`, { status, userName: null }).pipe(map(toTask));
  }

  /** Clone: a Draft copy with the next TSK code. */
  duplicate(t: TaskRecord): Observable<TaskRecord> {
    return this.http
      .post<TaskDto>(`${this.base}/${encodeURIComponent(t.id ?? '')}/duplicate`, { taskCode: null, taskName: `${t.name} (Copy)`, userName: null })
      .pipe(map(toTask));
  }

  remove(t: TaskRecord): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(t.id ?? '')}`);
  }

  /** GET /export: the tasks matching the filters as CSV. */
  exportCsv(f: TaskExportFilter): Observable<Blob> {
    let params = new HttpParams().set('sortBy', 'taskCode');
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  /** GET /api/checklist-masters/asset/{assetId}: the checklist templates of one asset. */
  checklistsOfAsset(assetId: string): Observable<ChecklistChoice[]> {
    return this.http
      .get<{ id: string; checklistId: string | null; checklistName: string | null }[]>(`${environment.wipApiUrl}api/checklist-masters/asset/${encodeURIComponent(assetId)}`)
      .pipe(map((rows) => (rows ?? []).map((c) => ({ id: c.id, label: [c.checklistId, c.checklistName].filter(Boolean).join(' – ') || c.id }))));
  }

  /** GET /api/checklist-items/asset/{assetId}: the checklist items of one asset, in sequence. */
  checklistItemsOfAsset(assetId: string): Observable<AssetChecklistItem[]> {
    return this.http
      .get<AssetChecklistItem[]>(`${environment.wipApiUrl}api/checklist-items/asset/${encodeURIComponent(assetId)}`)
      .pipe(map((rows) => [...(rows ?? [])].sort((a, b) => (a.sequenceOrder ?? 0) - (b.sequenceOrder ?? 0))));
  }

  /** Checklist Template choices (WIP checklist masters). */
  checklists(): Observable<ChecklistChoice[]> {
    return this.http
      .get<{ id: string; checklistId: string | null; checklistName: string | null }[]>(`${environment.wipApiUrl}api/checklist-masters`)
      .pipe(map((rows) => (rows ?? []).map((c) => ({ id: c.id, label: [c.checklistId, c.checklistName].filter(Boolean).join(' – ') || c.id }))));
  }
}
