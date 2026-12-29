import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Observable, catchError, map, of } from 'rxjs';
import { environment } from 'shared-ui';

/* ===== Shapes of {administrationApiUrl}api/administration/policies (MovementCustodyPolicyContracts.cs) ===== */

/** One approval step (PolicyApprovalLevel). */
export interface PolicyApprovalLevel {
  role: string;
  optional: boolean;
  requiredWhenHoursOver: number | null;
  requiredWhenAssetsOver: number | null;
}

/**
 * Rule values of one policy (MovementCustodyPolicyRules). Every field is optional: null means "not set at this level",
 * so it is inherited from a less specific policy. The server keeps only the fields of the policy's type.
 */
export interface PolicyRules {
  allowed?: boolean | null;
  approvalLevels?: PolicyApprovalLevel[] | null;
  requiresGatePass?: boolean | null;
  allowedMovementTypes?: string[] | null;
  maxTransitHours?: number | null;
  maxCustodyDays?: number | null;
  acknowledgementHours?: number | null;
  allowedCustodianTypes?: string[] | null;
  maxDurationHours?: number | null;
  requiresApproval?: boolean | null;
  overdueGraceMinutes?: number | null;
  maxAdvanceDays?: number | null;
  requireConfirmation?: boolean | null;
  freshnessHours?: number | null;
  movingWithinMinutes?: number | null;
}

export type RuleKey = keyof PolicyRules;

/** MovementCustodyPolicyResponse */
export interface PolicyDto {
  policyId: string;
  policyName: string;
  policyType: string;
  scopeLevel: string;
  scopeId: string | null;
  scopeName: string | null;
  rules: PolicyRules;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  description: string | null;
  status: string | null;
  clientId: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
}

/** SaveMovementCustodyPolicyRequest (POST and PUT /{policyId}). */
export interface SavePolicyRequest {
  policyName: string;
  policyType: string;
  scopeLevel: string;
  scopeId: string | null;
  scopeName: string | null;
  rules: PolicyRules;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  description: string | null;
  status: string;
  clientId: string;
  tenantId: string;
}

/**
 * GET /options. fieldsByType values are C# property names (e.g. "MaxTransitHours"): dictionary keys and values are
 * not camel-cased by the API, so they go through ruleKey() before use.
 */
export interface PolicyOptions {
  policyTypes: string[];
  fieldsByType: Record<string, string[]>;
  scopeLevels: string[];
  statuses: string[];
}

/** PolicySource: the policy a resolved value came from. */
export interface PolicySource {
  policyId: string;
  policyName: string;
  scopeLevel: string;
}

/** GET /resolve. `sources` is keyed by C# property name (see ruleKey()). */
export interface ResolvedPolicy {
  policyType: string;
  siteId: string | null;
  category: string | null;
  assetId: string | null;
  rules: PolicyRules;
  sources: Record<string, PolicySource>;
  applied: PolicySource[];
}

export interface ResolveQuery {
  type: string;
  siteId?: string | null;
  category?: string | null;
  assetId?: string | null;
  at?: string | null;
}

/** A pick-list entry for the scope pickers. */
export interface ScopeOption {
  id: string;
  name: string;
}

/** "MaxTransitHours" -> "maxTransitHours" (the JSON name of a rule field). */
export function ruleKey(propertyName: string): RuleKey {
  return (propertyName.charAt(0).toLowerCase() + propertyName.slice(1)) as RuleKey;
}

/** First validation message, the server's `message`, or a generic text. */
export function apiErrorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    if (body?.errors) {
      const first = Object.values(body.errors as Record<string, string[]>)[0];
      if (first?.length) return first[0];
    }
    if (typeof body?.message === 'string') return body.message;
    if (err.status === 0) return 'Could not reach the Administration API.';
    if (err.status === 404) return 'Record not found. It may have been deleted.';
  }
  return 'Something went wrong while talking to the Administration API.';
}

type Rows<T> = T[] | { items?: T[] } | null;
const rows = <T>(res: Rows<T>): T[] => (Array.isArray(res) ? res : res?.items ?? []);

/**
 * Movement & Custody policies (Administration service) plus the existing lookups the scope pickers need:
 * Master Data sites and movement types, and Asset registrations (same calls the Maps pages use).
 */
@Injectable({ providedIn: 'root' })
export class CustodyPolicyService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.administrationApiUrl}api/administration/policies`;

  /** GET /api/administration/policies for the signed-in client. */
  list(): Observable<PolicyDto[]> {
    return this.http.get<PolicyDto[]>(this.base, { params: { clientId: environment.clientId } }).pipe(map((r) => rows(r)));
  }

  /** GET /api/administration/policies/{policyId} */
  get(policyId: string): Observable<PolicyDto> {
    return this.http.get<PolicyDto>(`${this.base}/${encodeURIComponent(policyId)}`);
  }

  /** GET /api/administration/policies/options */
  options(): Observable<PolicyOptions> {
    return this.http.get<PolicyOptions>(`${this.base}/options`);
  }

  /** GET /api/administration/policies/resolve */
  resolve(q: ResolveQuery): Observable<ResolvedPolicy> {
    let params = new HttpParams().set('type', q.type).set('clientId', environment.clientId);
    if (q.siteId) params = params.set('siteId', q.siteId);
    if (q.category) params = params.set('category', q.category);
    if (q.assetId) params = params.set('assetId', q.assetId);
    if (q.at) params = params.set('at', q.at);
    return this.http.get<ResolvedPolicy>(`${this.base}/resolve`, { params });
  }

  /** POST /api/administration/policies */
  create(body: SavePolicyRequest): Observable<PolicyDto> {
    return this.http.post<PolicyDto>(this.base, body);
  }

  /** PUT /api/administration/policies/{policyId} */
  update(policyId: string, body: SavePolicyRequest): Observable<PolicyDto> {
    return this.http.put<PolicyDto>(`${this.base}/${encodeURIComponent(policyId)}`, body);
  }

  /** DELETE /api/administration/policies/{policyId} (soft delete on the server). */
  remove(policyId: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(policyId)}`);
  }

  /* ===== Scope pickers (existing APIs; a failure leaves the picker empty) ===== */

  /** GET api/master-data/sites, active ones. */
  sites(): Observable<ScopeOption[]> {
    return this.http
      .get<Rows<{ id: string; siteName: string; code?: string | null; status?: string | null; isDeleted?: boolean }>>(
        `${environment.masterDataApiUrl}api/master-data/sites`,
        { params: { clientId: environment.clientId } }
      )
      .pipe(
        map((r) =>
          rows(r)
            .filter((s) => s.id && s.isDeleted !== true && !/^(inactive|disabled|deleted)$/i.test(s.status ?? ''))
            .map((s) => ({ id: s.id, name: s.siteName || s.code || s.id }))
            .sort((a, b) => a.name.localeCompare(b.name))
        ),
        catchError(() => of([]))
      );
  }

  /** GET api/asset-registrations (first 500), shown as "TAG – Name". */
  assets(): Observable<ScopeOption[]> {
    const params = new HttpParams().set('tenantId', environment.tenantId).set('clientId', environment.clientId).set('page', 1).set('pageSize', 500);
    return this.http
      .get<Rows<{ id: string; assetRegistrationId: string | null; assetName: string | null; assetTag: string | null }>>(
        `${environment.assetApiUrl}api/asset-registrations`,
        { params }
      )
      .pipe(
        map((r) =>
          rows(r)
            .filter((a) => !!a.id)
            .map((a) => {
              const tag = a.assetTag || a.assetRegistrationId || '';
              return { id: a.id, name: [tag, a.assetName].filter(Boolean).join(' – ') || a.id };
            })
            .sort((a, b) => a.name.localeCompare(b.name))
        ),
        catchError(() => of([]))
      );
  }

  /** GET api/master-data/movement-types: names suggested for "Allowed movement types". */
  movementTypes(): Observable<string[]> {
    return this.http
      .get<Rows<{ name: string; status?: string | null }>>(`${environment.masterDataApiUrl}api/master-data/movement-types`, {
        params: { clientId: environment.clientId }
      })
      .pipe(
        map((r) => [...new Set(rows(r).filter((t) => t.name && !/^inactive$/i.test(t.status ?? '')).map((t) => t.name.trim()))].sort()),
        catchError(() => of([]))
      );
  }
}
