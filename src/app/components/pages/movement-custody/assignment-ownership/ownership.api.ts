import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/** OwnershipAssignee: the user, department, location or vendor an asset is assigned to. */
export interface OwnershipAssignee { id?: string | null; code?: string | null; name: string; }

/** OwnershipAssetRequest. */
export interface OwnershipAssetRequest { assetId: string; assetTag?: string | null; assetName?: string | null; }

/** OwnershipAssignmentResponse. status: Active, Released or Expired. */
export interface OwnershipAssignment {
  id: string;
  assignmentNumber: string;
  assetId: string;
  assetTag: string | null;
  assetName: string | null;
  assignmentType: string;
  assignedTo: OwnershipAssignee;
  effectiveFrom: string;
  effectiveTo: string | null;
  remarks: string | null;
  status: string | null;
  isExpired: boolean;
  assignedBy: string | null;
  releasedBy: string | null;
  releasedAt: string | null;
  releaseRemarks: string | null;
  previousAssignmentId: string | null;
  isReassignment: boolean;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  clientId: string | null;
  tenantId: string | null;
}

export interface OwnershipAssignmentOptions { assignmentTypes: string[]; statuses: string[]; remarksMaxLength: number; }

/** OwnershipChangeResponse. status: Pending Approval, Approved, Rejected or Cancelled. */
export interface OwnershipChange {
  id: string;
  requestNumber: string;
  assetId: string;
  assetTag: string | null;
  assetName: string | null;
  fromOwner: string | null;
  fromOwnershipType: string | null;
  toOwner: string | null;
  toOwnerId: string | null;
  toOwnershipType: string | null;
  effectiveDate: string;
  reason: string | null;
  status: string | null;
  requestedBy: string | null;
  decidedBy: string | null;
  decidedAt: string | null;
  decisionRemarks: string | null;
  createdAt: string | null;
  clientId: string | null;
  tenantId: string | null;
}

export interface OwnershipChangeOptions { ownershipTypes: string[]; statuses: string[]; reasonMaxLength: number; }

export interface OwnershipBoardSummary {
  totalAssets: number;
  assigned: number;
  assignedPercent: number;
  unassigned: number;
  unassignedPercent: number;
  reassignmentsThisMonth: number;
  ownershipChangesThisMonth: number;
  pendingApprovals: number;
}

export interface OwnershipBoardFilters {
  categories: string[];
  assetTypes: string[];
  assignmentTypes: string[];
  ownershipTypes: string[];
  statuses: string[];
  tabs: string[];
}

export interface OwnershipBoardTabCounts { assigned: number; unassigned: number; ownership: number; reassignment: number; pendingApproval: number; }

/** OwnershipBoardRow. status: Assigned, Unassigned, Expired, Reassigned, Released or Pending Approval. */
export interface OwnershipBoardRow {
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  currentOwner: string | null;
  ownershipType: string | null;
  assignedTo: OwnershipAssignee | null;
  assignmentType: string | null;
  assignedDate: string | null;
  assignedUntil: string | null;
  location: string | null;
  status: string;
  assignmentId: string | null;
  assignmentNumber: string | null;
  changeRequestId: string | null;
  changeRequestNumber: string | null;
  pendingOwner: string | null;
  pendingOwnershipType: string | null;
}

export interface OwnershipBoardPage {
  tab: string;
  rows: OwnershipBoardRow[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  tabCounts: OwnershipBoardTabCounts;
}

export type OwnershipBoardTab = 'assigned' | 'unassigned' | 'ownership' | 'reassignment' | 'pending-approval';

export interface OwnershipBoardQuery {
  tab?: OwnershipBoardTab;
  category?: string;
  assetType?: string;
  assignmentType?: string;
  ownershipType?: string;
  status?: string;
  search?: string;
}

export interface CreateOwnershipAssignmentRequest {
  assets: OwnershipAssetRequest[];
  assignmentType: string;
  assignedTo: OwnershipAssignee;
  effectiveFrom: string;
  effectiveTo?: string | null;
  remarks?: string | null;
}
export interface UpdateOwnershipAssignmentRequest { effectiveFrom?: string | null; effectiveTo?: string | null; remarks?: string | null; }
export interface ReleaseOwnershipAssignmentRequest { releasedAt?: string | null; remarks?: string | null; }
export interface ReassignOwnershipRequest {
  assignmentType?: string | null;
  assignedTo: OwnershipAssignee;
  effectiveFrom?: string | null;
  effectiveTo?: string | null;
  remarks?: string | null;
}
export interface CreateOwnershipChangeRequest {
  assets: OwnershipAssetRequest[];
  toOwner?: string | null;
  toOwnerId?: string | null;
  toOwnershipType?: string | null;
  effectiveDate?: string | null;
  reason?: string | null;
}
export interface OwnershipChangeDecisionRequest { remarks?: string | null; }

const ASSIGNMENTS = `${MC_API}ownership-assignments`;
const CHANGES = `${MC_API}ownership-changes`;

/** Ownership assignments, ownership change requests and the Assignment / Ownership board. */
@Injectable({ providedIn: 'root' })
export class OwnershipApi {
  private readonly http = inject(HttpClient);

  boardSummary(): Observable<OwnershipBoardSummary> { return this.http.get<OwnershipBoardSummary>(`${ASSIGNMENTS}/board/summary`, { params: mcParams() }); }
  boardFilters(): Observable<OwnershipBoardFilters> { return this.http.get<OwnershipBoardFilters>(`${ASSIGNMENTS}/board/filters`, { params: mcParams() }); }
  board(query: OwnershipBoardQuery, page = 1, pageSize = 10): Observable<OwnershipBoardPage> {
    return this.http.get<OwnershipBoardPage>(`${ASSIGNMENTS}/board`, { params: mcParams({ ...query, page, pageSize }) });
  }
  exportBoard(query: OwnershipBoardQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${ASSIGNMENTS}/board/export`, { params: mcParams({ ...query }), responseType: 'blob', observe: 'response' });
  }

  assignments(filter: { search?: string; status?: string; assignmentType?: string; assetId?: string; assignedToId?: string } = {}): Observable<OwnershipAssignment[]> {
    return this.http.get<OwnershipAssignment[]>(ASSIGNMENTS, { params: mcParams(filter) });
  }
  assignmentOptions(): Observable<OwnershipAssignmentOptions> { return this.http.get<OwnershipAssignmentOptions>(`${ASSIGNMENTS}/options`, { params: mcParams() }); }
  assignment(id: string): Observable<OwnershipAssignment> { return this.http.get<OwnershipAssignment>(`${ASSIGNMENTS}/${encodeURIComponent(id)}`); }
  currentForAsset(assetId: string): Observable<OwnershipAssignment> { return this.http.get<OwnershipAssignment>(`${ASSIGNMENTS}/assets/${encodeURIComponent(assetId)}/current`); }
  historyForAsset(assetId: string): Observable<OwnershipAssignment[]> { return this.http.get<OwnershipAssignment[]>(`${ASSIGNMENTS}/assets/${encodeURIComponent(assetId)}/history`); }
  assign(body: CreateOwnershipAssignmentRequest): Observable<OwnershipAssignment[]> { return this.http.post<OwnershipAssignment[]>(ASSIGNMENTS, body); }
  updateAssignment(id: string, body: UpdateOwnershipAssignmentRequest): Observable<OwnershipAssignment> { return this.http.put<OwnershipAssignment>(`${ASSIGNMENTS}/${encodeURIComponent(id)}`, body); }
  deleteAssignment(id: string): Observable<void> { return this.http.delete<void>(`${ASSIGNMENTS}/${encodeURIComponent(id)}`); }
  reassign(id: string, body: ReassignOwnershipRequest): Observable<OwnershipAssignment> { return this.http.post<OwnershipAssignment>(`${ASSIGNMENTS}/${encodeURIComponent(id)}/reassign`, body); }
  release(id: string, body: ReleaseOwnershipAssignmentRequest): Observable<OwnershipAssignment> { return this.http.post<OwnershipAssignment>(`${ASSIGNMENTS}/${encodeURIComponent(id)}/release`, body); }

  changes(filter: { search?: string; status?: string; assetId?: string } = {}): Observable<OwnershipChange[]> {
    return this.http.get<OwnershipChange[]>(CHANGES, { params: mcParams(filter) });
  }
  changeOptions(): Observable<OwnershipChangeOptions> { return this.http.get<OwnershipChangeOptions>(`${CHANGES}/options`, { params: mcParams() }); }
  change(id: string): Observable<OwnershipChange> { return this.http.get<OwnershipChange>(`${CHANGES}/${encodeURIComponent(id)}`); }
  requestChange(body: CreateOwnershipChangeRequest): Observable<OwnershipChange[]> { return this.http.post<OwnershipChange[]>(CHANGES, body); }
  approve(id: string, body: OwnershipChangeDecisionRequest = {}): Observable<OwnershipChange> { return this.http.post<OwnershipChange>(`${CHANGES}/${encodeURIComponent(id)}/approve`, body); }
  /** Remarks are required to reject. */
  reject(id: string, body: OwnershipChangeDecisionRequest): Observable<OwnershipChange> { return this.http.post<OwnershipChange>(`${CHANGES}/${encodeURIComponent(id)}/reject`, body); }
  cancel(id: string, body: OwnershipChangeDecisionRequest = {}): Observable<OwnershipChange> { return this.http.post<OwnershipChange>(`${CHANGES}/${encodeURIComponent(id)}/cancel`, body); }
}
