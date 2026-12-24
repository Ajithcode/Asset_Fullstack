import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';

/*
 * Temporary Asset Transfer (/api/temporary-transfers) of the Movement & Custody service. Interfaces mirror
 * A360.MovementCustody.Api Contracts/TemporaryTransferContracts.cs and Domain/Entities/TemporaryTransfer.cs (JSON camelCase).
 * Lifecycle: Requested → Approved (or Rejected) → Active (issued) → Return Initiated → Returned; Cancelled before issue.
 * Approval is on the linked Movement Request (MR-…); "Overdue" is worked out by the server when read.
 */

export type TransferStatus = 'Requested' | 'Approved' | 'Active' | 'Return Initiated' | 'Returned' | 'Rejected' | 'Cancelled';
/** displayStatus: the status, or Overdue for an Active / Return Initiated loan past its expected return. */
export type TransferDisplayStatus = TransferStatus | 'Overdue';

export interface TransferAsset {
  assetId: string; assetCode?: string | null; assetTag?: string | null; assetName?: string | null; serialNumber?: string | null; category?: string | null; assetType?: string | null;
}
export interface TransferLocation {
  siteId?: string | null; siteName?: string | null; buildingName?: string | null; floorName?: string | null; zoneId?: string | null; zoneName?: string | null;
  locationPath?: string | null;
  /** Tracking (live position), Verification or Asset Register. */
  source?: string | null;
}
export interface TransferDestination {
  /** Site, Department, Project, External Party. */
  type: string;
  siteId?: string | null; siteName?: string | null; zoneId?: string | null; zoneName?: string | null;
  departmentId?: string | null; departmentName?: string | null;
  projectId?: string | null; projectCode?: string | null; projectName?: string | null;
  partyId?: string | null; partyName?: string | null;
  label: string;
}
export interface TransferBorrower {
  /** Employee or External. */
  type: string;
  userId?: string | null; name: string; department?: string | null; email?: string | null; phone?: string | null; company?: string | null;
}
export interface TransferGatePass { number: string; issuedAt: string; validUntil: string; status: string; closedAt?: string | null; }
export interface TransferExtension {
  previousReturnDate: string; requestedReturnDate: string; reason: string; requestedBy?: string | null; requestedAt: string;
  /** Pending, Approved, Rejected. */
  status: string;
  decidedBy?: string | null; decidedAt?: string | null; remarks?: string | null;
}

export interface TemporaryTransfer {
  id: string;
  transferNumber: string;
  transferType: string;
  status: TransferStatus;
  displayStatus: TransferDisplayStatus;
  isOverdue: boolean;
  /** Null once the transfer is closed (Returned, Rejected, Cancelled). */
  daysRemaining: number | null;
  extensionRequested: boolean;
  asset: TransferAsset;
  fromLocation: TransferLocation;
  to: TransferDestination;
  borrower: TransferBorrower;
  startDate: string;
  expectedReturnDate: string;
  purpose: string;
  generateGatePass: boolean;
  gatePass: TransferGatePass | null;
  movementId: string;
  movementNumber: string;
  movementType: string;
  /** Only filled by GET /{id} and the actions that load the Movement Request. */
  movementStatus: string | null;
  currentApprover: string | null;
  requestedBy: string | null; requestedAt: string | null;
  approvedBy: string | null; approvedAt: string | null;
  rejectionReason: string | null;
  issuedBy: string | null; issuedAt: string | null;
  conditionOut: string | null;
  returnInitiatedAt: string | null;
  returnedBy: string | null; returnedAt: string | null;
  conditionIn: string | null;
  returnRemarks: string | null;
  cancelledAt: string | null; cancelReason: string | null;
  pendingExtension: TransferExtension | null;
  extensions: TransferExtension[];
  createdAt: string | null; updatedAt: string | null;
}

export interface TemporaryTransferOptions {
  transferTypes: string[];
  destinationTypes: string[];
  borrowerTypes: string[];
  statuses: string[];
  conditions: string[];
  movementTypeByTransferType: Record<string, string>;
  gatePassByDefaultFor: string[];
  maxDurationDays: number;
}

export interface TemporaryTransferSummary {
  activeLoans: number; overdue: number; returnedThisMonth: number; averageLoanDays: number | null; extensionsRequested: number;
  byStatus: Record<string, number>;
}

export interface TransferAssetSource { asset: TransferAsset; operationalStatus: string | null; fromLocation: TransferLocation; available: boolean; blocks: string[]; }
export interface TransferDestinationOption { type: string; id: string; code: string | null; name: string; label: string; siteName: string | null; status: string | null; }
export interface TransferBorrowerOption { userId: string; name: string; department: string | null; email: string | null; jobTitle: string | null; }

export interface TransferDestinationRequest {
  type?: string | null; siteId?: string | null; zoneId?: string | null; departmentId?: string | null; projectId?: string | null; partyId?: string | null; text?: string | null;
}
export interface TransferBorrowerRequest {
  userId?: string | null; name?: string | null; type?: string | null; department?: string | null; email?: string | null; phone?: string | null; company?: string | null;
}
/** POST (new) and PUT (edit while Requested). Dates are dates only (yyyy-MM-dd). */
export interface TemporaryTransferRequest {
  assetId: string;
  transferType: string;
  to: TransferDestinationRequest;
  borrower: TransferBorrowerRequest;
  startDate: string;
  expectedReturnDate: string;
  purpose: string;
  generateGatePass?: boolean | null;
}

/** status: a status, "Overdue" or "Extension Requested". */
export interface TemporaryTransferQuery { search?: string; status?: string; transferType?: string; siteId?: string; assetId?: string; }

@Injectable({ providedIn: 'root' })
export class TemporaryTransferApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}temporary-transfers`;

  list(q: TemporaryTransferQuery = {}): Observable<TemporaryTransfer[]> {
    return this.http.get<TemporaryTransfer[]>(this.base, { params: mcParams({ ...q }) });
  }
  get(id: string): Observable<TemporaryTransfer> { return this.http.get<TemporaryTransfer>(`${this.base}/${id}`); }
  options(): Observable<TemporaryTransferOptions> { return this.http.get<TemporaryTransferOptions>(`${this.base}/options`); }
  summary(): Observable<TemporaryTransferSummary> { return this.http.get<TemporaryTransferSummary>(`${this.base}/summary`, { params: mcParams() }); }

  /** The picked asset: details, "From" (current location) and whether it is free for the dates. */
  assetSource(assetId: string, q: { startDate?: string; expectedReturnDate?: string; transferType?: string } = {}): Observable<TransferAssetSource> {
    return this.http.get<TransferAssetSource>(`${this.base}/assets/${encodeURIComponent(assetId)}/source`, { params: mcParams({ ...q }) });
  }
  /** "To" list: type Site (pass siteId for its zones), Department, Project or External Party. */
  destinations(q: { type: string; search?: string; siteId?: string; limit?: number }): Observable<TransferDestinationOption[]> {
    return this.http.get<TransferDestinationOption[]>(`${this.base}/options/destinations`, { params: mcParams({ ...q }) });
  }
  borrowers(q: { search?: string; limit?: number } = {}): Observable<TransferBorrowerOption[]> {
    return this.http.get<TransferBorrowerOption[]>(`${this.base}/options/borrowers`, { params: mcParams({ ...q }) });
  }

  /** The server keeps the signed-in user's client; clientId is only the fallback, as on the GETs. */
  create(body: TemporaryTransferRequest): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(this.base, { ...body, clientId: environment.clientId });
  }
  update(id: string, body: TemporaryTransferRequest): Observable<TemporaryTransfer> {
    return this.http.put<TemporaryTransfer>(`${this.base}/${id}`, { ...body, clientId: environment.clientId });
  }
  remove(id: string): Observable<void> { return this.http.delete<void>(`${this.base}/${id}`); }

  issue(id: string, body: { conditionOut?: string | null; issuedAt?: string | null; remarks?: string | null }): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/issue`, body);
  }
  initiateReturn(id: string, remarks?: string | null): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/initiate-return`, { remarks: remarks || null });
  }
  returnAsset(id: string, body: { conditionIn: string; returnedAt?: string | null; remarks?: string | null }): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/return`, body);
  }
  cancel(id: string, reason: string): Observable<TemporaryTransfer> { return this.http.post<TemporaryTransfer>(`${this.base}/${id}/cancel`, { reason }); }

  requestExtension(id: string, newExpectedReturnDate: string, reason: string): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/extension`, { newExpectedReturnDate, reason });
  }
  approveExtension(id: string, remarks?: string | null): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/extension/approve`, { remarks: remarks || null });
  }
  /** Remarks are required to reject. */
  rejectExtension(id: string, remarks: string): Observable<TemporaryTransfer> {
    return this.http.post<TemporaryTransfer>(`${this.base}/${id}/extension/reject`, { remarks });
  }
}

/** Destination type the server uses for each transfer type (TemporaryTransferService.DestinationAsync). */
export function destinationTypeFor(transferType: string): string {
  switch (transferType) {
    case 'Department': return 'Department';
    case 'Project': return 'Project';
    case 'External': return 'External Party';
    default: return 'Site';
  }
}
