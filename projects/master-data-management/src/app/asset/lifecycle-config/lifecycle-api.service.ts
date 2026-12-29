import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService, LifecycleStage, environment } from 'shared-ui';
import { MDM_API } from '../../shared/mdm-api';

/** A stage as other stages point at it. */
export interface StageLinkDto {
  code: string;
  name: string;
  color: string;
}

/** GET /api/master-data/asset-lifecycle-stages (AssetLifecycleStageResponse). */
export interface LifecycleStageDto {
  id: string;
  code: string;
  name: string;
  sequence: number;
  color: string;
  description: string | null;
  status: string | null;
  isTerminal: boolean;
  previousStages: StageLinkDto[];
  nextStages: StageLinkDto[];
  approvalRequired: boolean;
  approverRoles: string[];
  mandatoryFields: string[];
  mandatoryFieldCount: number;
  requiredDocuments: string[];
  notifyRoles: string[];
  createWorkOrder: boolean;
  setAssetStatus: string | null;
  stopDepreciation: boolean;
  assetCount: number;
}

/** GET /summary: the four cards. */
export interface LifecycleSummaryDto {
  lifecycleStages: number;
  active: number;
  requiringApproval: number;
  terminal: number;
}

/** GET /transition-map: one box of the Transition Map. */
export interface TransitionMapItemDto {
  sequence: number;
  code: string;
  name: string;
  color: string;
  isTerminal: boolean;
  active: boolean;
  nextStages: StageLinkDto[];
}

/**
 * Automatic actions the API stores: notify roles (Asset Owner, Finance), create work order and stop depreciation.
 * "Set asset status" is kept as the server has it (no picker on the form).
 */
export const LIFECYCLE_API_ACTIONS = ['Notify asset owner', 'Notify finance', 'Create work order', 'Stop depreciation'] as const;
const NOTIFY_ROLE: Record<string, string> = { 'Notify asset owner': 'Asset Owner', 'Notify finance': 'Finance' };

/** Stage as the page and form use it (the shared LifecycleStage shape). */
export function toStage(dto: LifecycleStageDto): LifecycleStage {
  const roles = (dto.notifyRoles ?? []).map((r) => r.toLowerCase());
  const actions = Object.entries(NOTIFY_ROLE)
    .filter(([, role]) => roles.includes(role.toLowerCase()))
    .map(([action]) => action);
  if (dto.createWorkOrder) actions.push('Create work order');
  if (dto.stopDepreciation) actions.push('Stop depreciation');
  return {
    code: dto.code,
    name: dto.name,
    description: dto.description ?? '',
    sequence: dto.sequence,
    // The API keeps no per-category scope; every stage applies to all categories
    categories: [],
    next: (dto.nextStages ?? []).map((n) => n.code),
    mandatoryFields: dto.mandatoryFields ?? [],
    approvalRequired: dto.approvalRequired,
    // The form's approval field holds the approver roles, comma separated
    approvalWorkflow: (dto.approverRoles ?? []).join(', '),
    requiredDocuments: dto.requiredDocuments ?? [],
    automaticActions: actions,
    color: dto.color,
    status: (dto.status ?? 'Active').toLowerCase() === 'inactive' ? 'Inactive' : 'Active',
    terminal: dto.isTerminal || undefined
  };
}

/** Master Data > Asset > Asset Lifecycle Configuration, backed by /api/master-data/asset-lifecycle-stages. */
@Injectable({ providedIn: 'root' })
export class LifecycleApiService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly base = `${MDM_API}asset-lifecycle-stages`;
  private readonly params = { clientId: environment.clientId };

  list(): Observable<LifecycleStageDto[]> {
    return this.http.get<LifecycleStageDto[]>(this.base, { params: this.params });
  }

  summary(): Observable<LifecycleSummaryDto> {
    return this.http.get<LifecycleSummaryDto>(`${this.base}/summary`, { params: this.params });
  }

  transitionMap(): Observable<TransitionMapItemDto[]> {
    return this.http.get<TransitionMapItemDto[]>(`${this.base}/transition-map`, { params: this.params });
  }

  /** POST (no id) or PUT /{id}. `saved` is the server copy, so fields the form does not edit are kept. */
  save(stage: LifecycleStage, saved: LifecycleStageDto | undefined): Observable<LifecycleStageDto> {
    const body = this.request(stage, saved);
    return saved ? this.http.put<LifecycleStageDto>(`${this.base}/${saved.id}`, body) : this.http.post<LifecycleStageDto>(this.base, body);
  }

  remove(id: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${id}`);
  }

  /** POST /reset: replaces the client's stages with the seven defaults. */
  reset(): Observable<LifecycleStageDto[]> {
    return this.http.post<LifecycleStageDto[]>(`${this.base}/reset`, { updatedBy: this.actor(), clientId: environment.clientId });
  }

  private actor(): string {
    return this.auth.getUserEmail() || 'unknown';
  }

  /** SaveAssetLifecycleStageRequest. */
  private request(stage: LifecycleStage, saved: LifecycleStageDto | undefined): object {
    const actions = stage.automaticActions;
    const mapped = Object.values(NOTIFY_ROLE).map((r) => r.toLowerCase());
    const otherRoles = (saved?.notifyRoles ?? []).filter((r) => !mapped.includes(r.toLowerCase()));
    const notifyRoles = [...otherRoles, ...Object.entries(NOTIFY_ROLE).filter(([action]) => actions.includes(action)).map(([, role]) => role)];
    return {
      code: stage.code,
      name: stage.name,
      sequence: stage.sequence,
      color: stage.color,
      description: stage.description || null,
      status: stage.status,
      isTerminal: !!stage.terminal,
      nextStages: stage.terminal ? [] : stage.next,
      approvalRequired: stage.approvalRequired,
      approverRoles: stage.approvalRequired
        ? stage.approvalWorkflow
            .split(',')
            .map((r) => r.trim())
            .filter(Boolean)
        : [],
      mandatoryFields: stage.mandatoryFields,
      requiredDocuments: stage.requiredDocuments,
      notifyRoles,
      createWorkOrder: actions.includes('Create work order'),
      setAssetStatus: saved?.setAssetStatus ?? null,
      stopDepreciation: actions.includes('Stop depreciation'),
      updatedBy: this.actor(),
      clientId: environment.clientId
    };
  }
}
