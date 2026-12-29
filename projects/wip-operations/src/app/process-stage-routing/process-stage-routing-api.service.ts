import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { RoutingMode, StageRecord, StageType } from '../process-master/process.model';

/**
 * Process Stage / Routing API of the WIP service (port 5440): /api/process-stages.
 * The process picker, stage types and owner roles come from /api/process-stages/filter-options,
 * the KPI cards from /summary, and the grid from GET /api/process-stages?processId=…
 */

interface ConditionDto {
  text: string | null;
  isMandatory: boolean | null;
}

interface RoutingRuleDto {
  sequence: number | null;
  label: string | null;
  field: string | null;
  operator: string | null;
  value: string | null;
  nextStageId: string | null;
  isDefault: boolean | null;
}

interface EscalationDto {
  level: number | null;
  afterMinutes: number | null;
  escalateTo: string | null;
}

/** ProcessStageResponse (camelCase) */
interface StageDto {
  id: string;
  processMasterId: string;
  processCode: string | null;
  stageNo: string;
  stageName: string;
  stageType: string;
  sequence: number;
  plannedDuration: string;
  ownerRole: string | null;
  description: string | null;
  tags: string[] | null;
  entryCriteria: string | null;
  entryConditions: ConditionDto[] | null;
  exitCriteria: string | null;
  exitConditions: ConditionDto[] | null;
  routingType: string;
  routingMode: string;
  nextStageId: string | null;
  nextStageNo: string | null;
  routingRules: RoutingRuleDto[] | null;
  slaTarget: string;
  escalations: EscalationDto[] | null;
  status: string | null;
}

interface PageDto<T> {
  items: T[];
  totalCount: number;
}

/** A process in the picker (from filter-options) */
export interface StageProcess {
  id: string;
  code: string;
  name: string;
  status: string;
}

export interface StageFilterOptions {
  processes: StageProcess[];
  stageTypes: string[];
  ownerRoles: string[];
  statuses: string[];
}

/** KPI cards: GET /api/process-stages/summary */
export interface StageSummary {
  processes: number;
  stages: number;
  routingRules: number;
  active: number;
  inactive: number;
  draft: number;
}

/** A stage row with its API ids (StageRecord keeps the screen's fields). */
export interface StageRow extends StageRecord {
  id: string;
  processMasterId: string;
  nextStageId: string;
  /** Routing rules as saved, so a Save keeps conditional routing intact */
  rules: RoutingRuleDto[];
  escalations: EscalationDto[];
}

const ROUTING_MODES: RoutingMode[] = ['Automatic', 'Conditional', 'Approval Based'];

function texts(list: ConditionDto[] | null | undefined): string[] {
  return (list ?? []).map((c) => c.text ?? '').filter(Boolean);
}

function toRow(d: StageDto): StageRow {
  const rules = d.routingRules ?? [];
  const escalations = d.escalations ?? [];
  const mode = ROUTING_MODES.find((m) => m === d.routingMode) ?? 'Automatic';
  return {
    id: d.id,
    processMasterId: d.processMasterId,
    processCode: d.processCode ?? '',
    no: d.stageNo,
    name: d.stageName,
    type: d.stageType as StageType,
    sequence: d.sequence,
    duration: d.plannedDuration ?? '',
    entry: d.entryCriteria ?? '',
    exit: d.exitCriteria ?? '',
    nextStage: d.nextStageNo ?? '',
    nextStageId: d.nextStageId ?? '',
    routingMode: mode,
    routingNote: rules[0]?.label ?? '',
    status: (d.status ?? 'Active') as StageRecord['status'],
    ownerRole: d.ownerRole ?? '',
    description: d.description ?? '',
    tags: d.tags ?? [],
    entryCriteria: texts(d.entryConditions),
    exitCriteria: texts(d.exitConditions),
    slaTarget: d.slaTarget ?? '',
    escalation1: escalations[0]?.escalateTo ?? '',
    escalation2: escalations[1]?.escalateTo ?? '',
    rules,
    escalations,
  };
}

/** "01:30 hrs" → "01:30" (the API takes HH:mm or plain hours). */
function duration(text: string): string {
  return (text ?? '').replace(/[^0-9:.]/g, '');
}

@Injectable({ providedIn: 'root' })
export class ProcessStageRoutingApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/process-stages`;

  filterOptions(): Observable<StageFilterOptions> {
    return this.http
      .get<{ processes: { id: string; processCode: string; processName: string; status: string }[]; stageTypes: string[]; ownerRoles: string[]; statuses: string[] }>(
        `${this.base}/filter-options`,
      )
      .pipe(
        map((r) => ({
          processes: (r.processes ?? []).map((p) => ({ id: p.id, code: p.processCode, name: p.processName, status: p.status })),
          stageTypes: r.stageTypes ?? [],
          ownerRoles: r.ownerRoles ?? [],
          statuses: r.statuses ?? [],
        })),
      );
  }

  summary(): Observable<StageSummary> {
    return this.http.get<StageSummary>(`${this.base}/summary`);
  }

  /** All stages of one process, in sequence. */
  stages(processId: string): Observable<StageRow[]> {
    const params = new HttpParams().set('processId', processId).set('sortBy', 'sequence').set('page', 1).set('pageSize', 200);
    return this.http.get<PageDto<StageDto>>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toRow)));
  }

  /** Add Stage: the API numbers it (STG-…) when no Stage No. is sent. */
  create(processId: string, d: StageRecord): Observable<StageRow> {
    const body = {
      processMasterId: processId,
      stageName: d.name.trim(),
      stageType: d.type,
      sequence: d.sequence || null,
      plannedDuration: duration(d.duration),
      ownerRole: d.ownerRole || null,
      description: d.description || null,
      tags: d.tags,
      entryCriteria: d.entry || null,
      entryConditions: d.entry ? [{ text: d.entry, isMandatory: true }] : [],
      exitCriteria: d.exit || null,
      exitConditions: d.exit ? [{ text: d.exit, isMandatory: true }] : [],
      routingType: 'End',
      slaTarget: duration(d.slaTarget),
      status: d.status,
    };
    return this.http.post<StageDto>(this.base, body).pipe(map(toRow));
  }

  /** Stage page Save: details, criteria and routing (next stage is resolved to its id). */
  update(row: StageRow, d: StageRecord, siblings: StageRow[]): Observable<StageRow> {
    const next = siblings.find((s) => s.no === d.nextStage && s.id !== row.id);
    let routingType = 'End';
    let routingRules: RoutingRuleDto[] | null = null;
    if (d.routingMode === 'Conditional') {
      routingType = 'Conditional';
      // Keep the saved rules; without any, route to the chosen stage as the default rule.
      routingRules = row.rules.length
        ? row.rules
        : next
          ? [{ sequence: 1, label: d.routingNote || null, field: null, operator: null, value: null, nextStageId: next.id, isDefault: true }]
          : [];
    } else if (next) {
      routingType = d.routingMode === 'Approval Based' ? 'Approval' : 'Auto';
    }

    const escalations = [d.escalation1, d.escalation2]
      .map((to, i) => ({ level: i + 1, afterMinutes: row.escalations[i]?.afterMinutes ?? 0, escalateTo: to }))
      .filter((e) => !!e.escalateTo);

    const body = {
      stageName: d.name.trim(),
      stageType: d.type,
      sequence: d.sequence || null,
      plannedDuration: duration(d.duration),
      ownerRole: d.ownerRole || '',
      description: d.description ?? '',
      tags: d.tags,
      entryCriteria: d.entry ?? '',
      entryConditions: d.entryCriteria.map((text) => ({ text, isMandatory: true })),
      exitCriteria: d.exit ?? '',
      exitConditions: d.exitCriteria.map((text) => ({ text, isMandatory: true })),
      routingType,
      nextStageId: routingType === 'Auto' || routingType === 'Approval' ? next?.id ?? null : null,
      routingRules,
      slaTarget: duration(d.slaTarget),
      escalations,
      status: d.status,
    };
    return this.http.put<StageDto>(`${this.base}/${encodeURIComponent(row.id)}`, body).pipe(map(toRow));
  }

  setStatus(id: string, status: string): Observable<StageRow> {
    return this.http.patch<StageDto>(`${this.base}/${encodeURIComponent(id)}/status`, { status }).pipe(map(toRow));
  }

  duplicate(id: string, stageName: string): Observable<StageRow> {
    return this.http.post<StageDto>(`${this.base}/${encodeURIComponent(id)}/duplicate`, { stageName }).pipe(map(toRow));
  }

  remove(id: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(id)}`);
  }

  /** Stage No. and sequence a new stage of the process would get. */
  nextStageNo(processId: string): Observable<{ stageNo: string; sequence: number }> {
    return this.http.get<{ stageNo: string; sequence: number }>(`${this.base}/next-stage-no`, { params: new HttpParams().set('processId', processId) });
  }

  /** Audit trail of a stage, newest first. */
  history(id: string): Observable<StageHistoryEntry[]> {
    return this.http.get<{ history: StageHistoryEntry[] | null }>(`${this.base}/${encodeURIComponent(id)}/history`).pipe(map((r) => r?.history ?? []));
  }

  /** Server CSV (GET /export) of the process's stages with the type / status filters. */
  exportCsv(f: { processId: string; stageType?: string; status?: string }): Observable<Blob> {
    let params = new HttpParams().set('sortBy', 'sequence');
    Object.entries(f).forEach(([k, v]) => {
      if (v) params = params.set(k, v);
    });
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  /** PATCH /api/process-stages/{id}/execution: fields left null keep their saved value. */
  setExecution(id: string, body: StageExecution): Observable<StageExecutionResult> {
    return this.http.patch<StageExecutionResult>(`${this.base}/${encodeURIComponent(id)}/execution`, body);
  }
}

/** Row of GET /api/process-stages/{id}/history (StageHistoryDto) */
export interface StageHistoryEntry {
  action: string;
  notes: string | null;
  changedBy: string | null;
  changedAt: string;
}

/** Body of PATCH /api/process-stages/{id}/execution (StageExecutionRequest) */
export interface StageExecution {
  weight: number | null;
  dependsOn: string[] | null;
  failAction: string | null;
  reworkStageNo: string | null;
  reworkLimit: number | null;
  workCenterId: string | null;
  stationId: string | null;
  expectedEntryZoneId: string | null;
  expectedExitZoneId: string | null;
  requiredSkills: string[] | null;
  requiredPermitTypes: string[] | null;
  capacity: number | null;
  minDwellMinutes: number | null;
  maxDwellMinutes: number | null;
  maxQueueMinutes: number | null;
  requiresEvidence: boolean | null;
  overrideRequiresApproval: boolean | null;
  startOnEvents: string[] | null;
  completeOnEvents: string[] | null;
}

/** Response of the execution PATCH: the stage's shop-floor settings as saved */
export interface StageExecutionResult extends StageExecution {
  id: string;
  stageNo: string;
  stageName: string;
}
