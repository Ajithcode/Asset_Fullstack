import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';

/**
 * Asset Verification campaigns API (`/api/asset-verifications`).
 * Shapes mirror A360.MovementCustody.Api/Contracts/VerificationCampaignContracts.cs (JSON is camelCase).
 */

export type CampaignStatus = 'Planned' | 'In Progress' | 'Completed' | 'Cancelled';

export interface VerificationCampaignQuery {
  search?: string;
  status?: string;
  /** Site _id or code. */
  siteId?: string;
  scope?: string;
  ownerId?: string;
  /** Campaigns still running on or after this date (ISO). */
  from?: string;
  /** Campaigns starting on or before this date (ISO). */
  to?: string;
}

export interface VerificationCampaignZone {
  zoneId: string;
  zoneCode: string | null;
  zoneName: string;
  expectedAssets: number;
}

export interface VerificationCampaignOwner {
  userId: string;
  name: string;
  department: string | null;
  email: string | null;
}

export interface VerificationCampaign {
  id: string;
  campaignNumber: string;
  campaignName: string;
  status: CampaignStatus | string;
  siteId: string;
  siteCode: string | null;
  siteName: string;
  scope: string;
  zones: VerificationCampaignZone[];
  wholeSite: boolean;
  scanMethods: string[];
  startDate: string;
  endDate: string;
  owner: VerificationCampaignOwner;
  notes: string | null;
  expectedAssets: number;
  expectedCountedAt: string | null;
  verifiedAssets: number;
  missingAssets: number;
  unexpectedAssets: number;
  progressPercent: number;
  startedAt: string | null;
  completedAt: string | null;
  cancelledAt: string | null;
  cancelReason: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
}

/** POST (create) and PUT (edit: every field is sent again). */
export interface VerificationCampaignRequest {
  campaignName: string;
  siteId: string;
  scope: string;
  /** Empty means the whole site. */
  zoneIds: string[];
  scanMethods: string[];
  /** ISO date-time. */
  startDate: string;
  endDate: string;
  /** User id, username or email. */
  ownerId: string;
  notes: string | null;
  /** PUT only; missing keeps the current status. */
  status?: string | null;
  /** Required when the status becomes Cancelled. */
  cancelReason?: string | null;
  clientId?: string;
}

export interface VerificationOptions {
  scopes: string[];
  scanMethods: string[];
  statuses: string[];
  defaultScope: string;
  defaultScanMethods: string[];
}

export interface VerificationSiteOption { id: string; code: string | null; name: string; city: string | null; }

export interface VerificationZoneOption {
  id: string;
  code: string | null;
  name: string;
  /** "Site › Zone". */
  label: string;
  buildingName: string | null;
  floorName: string | null;
  assetCount: number;
}

export interface VerificationOwnerOption {
  userId: string;
  name: string;
  userName: string | null;
  email: string | null;
  department: string | null;
  jobTitle: string | null;
}

export interface VerificationExpected {
  siteId: string;
  siteName: string;
  zoneIds: string[];
  wholeSite: boolean;
  expectedAssets: number;
}

@Injectable({ providedIn: 'root' })
export class VerificationCampaignApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}asset-verifications`;

  /** GET /asset-verifications */
  list(q: VerificationCampaignQuery = {}): Observable<VerificationCampaign[]> {
    return this.http.get<VerificationCampaign[]>(this.base, { params: mcParams({ ...q }) });
  }
  /** GET /asset-verifications/{id} */
  get(id: string): Observable<VerificationCampaign> {
    return this.http.get<VerificationCampaign>(`${this.base}/${encodeURIComponent(id)}`);
  }
  /** POST /asset-verifications */
  create(body: VerificationCampaignRequest): Observable<VerificationCampaign> {
    return this.http.post<VerificationCampaign>(this.base, { ...body, clientId: environment.clientId });
  }
  /** PUT /asset-verifications/{id} */
  update(id: string, body: VerificationCampaignRequest): Observable<VerificationCampaign> {
    return this.http.put<VerificationCampaign>(`${this.base}/${encodeURIComponent(id)}`, { ...body, clientId: environment.clientId });
  }
  /** DELETE /asset-verifications/{id} (planned or cancelled campaigns only). */
  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${encodeURIComponent(id)}`);
  }

  /** GET /asset-verifications/options */
  options(): Observable<VerificationOptions> {
    return this.http.get<VerificationOptions>(`${this.base}/options`);
  }
  /** GET /asset-verifications/options/sites */
  sites(search = '', limit = 500): Observable<VerificationSiteOption[]> {
    return this.http.get<VerificationSiteOption[]>(`${this.base}/options/sites`, { params: mcParams({ search, limit }) });
  }
  /** GET /asset-verifications/options/sites/{siteId}/zones */
  zones(siteId: string): Observable<VerificationZoneOption[]> {
    return this.http.get<VerificationZoneOption[]>(`${this.base}/options/sites/${encodeURIComponent(siteId)}/zones`, { params: mcParams() });
  }
  /** GET /asset-verifications/options/owners */
  owners(search = '', limit = 500): Observable<VerificationOwnerOption[]> {
    return this.http.get<VerificationOwnerOption[]>(`${this.base}/options/owners`, { params: mcParams({ search, limit }) });
  }
  /** GET /asset-verifications/expected: assets expected in the site, or in the chosen zones. */
  expected(siteId: string, zoneIds: string[]): Observable<VerificationExpected> {
    return this.http.get<VerificationExpected>(`${this.base}/expected`, { params: mcParams({ siteId, zoneIds: zoneIds.join(',') }) });
  }
}
