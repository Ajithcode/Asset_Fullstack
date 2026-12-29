import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, expand, map, of, reduce, shareReplay, takeWhile } from 'rxjs';
import { environment } from '../../../../environments/environment';

/**
 * Contracts & ERP service (A360.Contracts.Api, port 5520): asset contracts (lease, rental, loan, warranty, AMC,
 * insurance, service), cost centers, per-asset legal owner / cost center, and the ERP outbox. The auth interceptor adds
 * the signed-in user's token; the service filters contracts and cost centers by the user's client itself.
 */
export const CONTRACTS_API = `${environment.contractsApiUrl}api/`;

/** Stored status: Draft, Active, Terminated; Expired is worked out by the API from the end date. */
export type ContractStatus = 'Draft' | 'Active' | 'Expired' | 'Terminated';

/** GET /api/asset-contracts, /expiring, /{id} (AssetContractResponse). Dates are ISO (UTC). */
export interface ContractDto {
  id: string; contractNumber: string; contractType: string; direction: string; title: string; counterparty: string;
  counterpartyReference: string | null; assetIds: string[]; legalOwner: string | null; startDate: string; endDate: string | null;
  returnDueDate: string | null; returnLocation: string | null; allowedSiteIds: string[]; costCenterCode: string | null;
  value: number | null; currency: string | null; billingFrequency: string | null; noticeDays: number | null; terms: string | null;
  erpReference: string | null; status: ContractStatus; terminatedAt: string | null; terminatedBy: string | null;
  terminationReason: string | null; createdAt: string | null; createdBy: string | null;
}

/** POST / PUT body (SaveAssetContractRequest). PUT replaces every field, so send the whole record back. */
export interface SaveContractRequest {
  contractType: string; direction: string; title: string; counterparty: string; counterpartyReference: string | null;
  assetIds: string[]; legalOwner: string | null; startDate: string; endDate: string | null; returnDueDate: string | null;
  returnLocation: string | null; allowedSiteIds: string[]; costCenterCode: string | null; value: number | null; currency: string | null;
  billingFrequency: string | null; noticeDays: number | null; terms: string | null; erpReference: string | null;
  /** Create only: true saves it Active (reported to the ERP), otherwise Draft. */
  activate?: boolean; clientId?: string;
}

export interface ContractOptions { types: string[]; directions: string[]; statuses: string[]; }

/** GET /api/cost-centers (CostCenterResponse). Source: Erp (read only here) or Manual. */
export interface CostCenterDto { id: string; code: string; name: string; company: string | null; isActive: boolean; source: string; syncedAt: string | null; }
export interface SaveCostCenterRequest { code?: string; name: string; company: string | null; isActive: boolean; clientId?: string; }

export interface FinancialChange { at: string; by: string | null; field: string; from: string | null; to: string | null; effectiveDate: string; reason: string | null; }
/** GET /api/asset-financials/{assetId} (AssetFinancialResponse); assetId is the asset registration id. */
export interface AssetFinancialDto { assetId: string; legalOwner: string | null; costCenterCode: string | null; costCenterName: string | null; history: FinancialChange[]; }
/** PUT /api/asset-financials/{assetId}: null keeps a field, "" clears it; reason is required. */
export interface UpdateFinancialsRequest { legalOwner: string | null; costCenterCode: string | null; effectiveDate: string | null; reason: string; }

export interface ErpStatus { enabled: boolean; configured: boolean; costCenterSync: boolean; }
export interface ErpOutboxItem { id: string; eventType: string; assetId: string | null; status: string; attempts: number; nextAttemptAt: string; lastError: string | null; createdAt: string; }

/** An asset from the Asset service list, keyed for contract asset ids (registration ids such as AR000001). */
export interface AssetRef { id: string; regId: string; tag: string; name: string; category: string; site: string; status: string; manufacturer: string; }
interface AssetListItem {
  id: string; assetRegistrationId: string; assetName: string | null; assetTag: string | null; category: string | null; siteName: string | null;
  status: string | null; manufacturer: string | null;
}
interface SiteDto { id: string; siteName: string; status?: string | null; isDeleted?: boolean; }
export interface SiteRef { id: string; name: string; }

const ASSET_PAGE = 200;
const ASSET_MAX_PAGES = 10;

@Injectable({ providedIn: 'root' })
export class ContractsApi {
  private readonly http = inject(HttpClient);
  private assets$?: Observable<AssetRef[]>;
  private sites$?: Observable<SiteRef[]>;

  // ---- Asset contracts ----
  list(query: { contractType?: string; status?: string; assetId?: string; counterparty?: string } = {}): Observable<ContractDto[]> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(query)) if (v) params = params.set(k, v);
    return this.http.get<ContractDto[]>(`${CONTRACTS_API}asset-contracts`, { params });
  }
  options(): Observable<ContractOptions> { return this.http.get<ContractOptions>(`${CONTRACTS_API}asset-contracts/options`); }
  /** Active contracts ending (or due back) within `days` (1–365, default 30). */
  expiring(days = 30): Observable<ContractDto[]> {
    return this.http.get<ContractDto[]>(`${CONTRACTS_API}asset-contracts/expiring`, { params: { days } });
  }
  get(id: string): Observable<ContractDto> { return this.http.get<ContractDto>(`${CONTRACTS_API}asset-contracts/${encodeURIComponent(id)}`); }
  create(body: SaveContractRequest): Observable<ContractDto> {
    return this.http.post<ContractDto>(`${CONTRACTS_API}asset-contracts`, { ...body, clientId: environment.clientId });
  }
  update(id: string, body: SaveContractRequest): Observable<ContractDto> {
    return this.http.put<ContractDto>(`${CONTRACTS_API}asset-contracts/${encodeURIComponent(id)}`, body);
  }
  activate(id: string): Observable<ContractDto> { return this.http.post<ContractDto>(`${CONTRACTS_API}asset-contracts/${encodeURIComponent(id)}/activate`, {}); }
  terminate(id: string, reason: string, terminatedAt: string | null): Observable<ContractDto> {
    return this.http.post<ContractDto>(`${CONTRACTS_API}asset-contracts/${encodeURIComponent(id)}/terminate`, { reason, terminatedAt });
  }

  // ---- Cost centers ----
  costCenters(active?: boolean): Observable<CostCenterDto[]> {
    const params = active === undefined ? undefined : new HttpParams().set('active', active);
    return this.http.get<CostCenterDto[]>(`${CONTRACTS_API}cost-centers`, { params });
  }
  costCenter(code: string): Observable<CostCenterDto> { return this.http.get<CostCenterDto>(`${CONTRACTS_API}cost-centers/${encodeURIComponent(code)}`); }
  createCostCenter(body: SaveCostCenterRequest): Observable<CostCenterDto> {
    return this.http.post<CostCenterDto>(`${CONTRACTS_API}cost-centers`, { ...body, clientId: environment.clientId });
  }
  updateCostCenter(code: string, body: SaveCostCenterRequest): Observable<CostCenterDto> {
    return this.http.put<CostCenterDto>(`${CONTRACTS_API}cost-centers/${encodeURIComponent(code)}`, body);
  }
  /** Pulls the cost centers from the ERP now; the result shape is the sync summary, shown as returned. */
  syncCostCenters(): Observable<unknown> { return this.http.post<unknown>(`${CONTRACTS_API}cost-centers/sync`, {}); }

  // ---- Asset financials ----
  financialsByCostCenter(costCenter: string): Observable<AssetFinancialDto[]> {
    return this.http.get<AssetFinancialDto[]>(`${CONTRACTS_API}asset-financials`, { params: { costCenter } });
  }
  financials(assetId: string): Observable<AssetFinancialDto> {
    return this.http.get<AssetFinancialDto>(`${CONTRACTS_API}asset-financials/${encodeURIComponent(assetId)}`);
  }
  updateFinancials(assetId: string, body: UpdateFinancialsRequest): Observable<AssetFinancialDto> {
    return this.http.put<AssetFinancialDto>(`${CONTRACTS_API}asset-financials/${encodeURIComponent(assetId)}`, body);
  }

  // ---- ERP ----
  erpStatus(): Observable<ErpStatus> { return this.http.get<ErpStatus>(`${CONTRACTS_API}erp/status`); }
  outbox(status?: string): Observable<ErpOutboxItem[]> {
    return this.http.get<ErpOutboxItem[]>(`${CONTRACTS_API}erp/outbox`, { params: status ? { status } : {} });
  }
  retry(id: string): Observable<void> { return this.http.post<void>(`${CONTRACTS_API}erp/outbox/${encodeURIComponent(id)}/retry`, {}); }

  // ---- Lookups the contract pages need (existing Asset and Master Data APIs) ----
  /** Registered assets (GET {asset}api/asset-registrations, up to 2,000), cached for the session. */
  assets(): Observable<AssetRef[]> {
    this.assets$ ??= this.loadAssets().pipe(shareReplay(1));
    return this.assets$;
  }
  /** Master Data sites (GET api/master-data/sites), for the allowed-sites picker. */
  sites(): Observable<SiteRef[]> {
    this.sites$ ??= this.http
      .get<SiteDto[]>(`${environment.masterDataApiUrl}api/master-data/sites`, { params: { clientId: environment.clientId } })
      .pipe(
        map((list) => (list ?? []).filter((s) => !s.isDeleted).map((s) => ({ id: s.id, name: s.siteName })).sort((a, b) => a.name.localeCompare(b.name))),
        catchError(() => of([])),
        shareReplay(1)
      );
    return this.sites$;
  }

  private loadAssets(): Observable<AssetRef[]> {
    const page = (n: number) =>
      this.http
        .get<{ items: AssetListItem[]; totalCount: number }>(`${environment.assetApiUrl}api/asset-registrations`, {
          params: new HttpParams().set('page', n).set('pageSize', ASSET_PAGE).set('sortBy', 'assetName')
        })
        .pipe(map((r) => ({ n, r })));
    return page(1).pipe(
      expand(({ n, r }) => (n * ASSET_PAGE < r.totalCount && n < ASSET_MAX_PAGES ? page(n + 1) : of())),
      takeWhile(({ r }) => (r.items ?? []).length > 0, true),
      reduce((all, { r }) => all.concat((r.items ?? []).map(toAssetRef)), [] as AssetRef[]),
      catchError(() => of([] as AssetRef[]))
    );
  }
}

function toAssetRef(a: AssetListItem): AssetRef {
  return {
    id: a.id, regId: a.assetRegistrationId, tag: a.assetTag || a.assetRegistrationId, name: a.assetName || a.assetTag || a.assetRegistrationId,
    category: a.category ?? '', site: a.siteName ?? '', status: a.status ?? '', manufacturer: a.manufacturer ?? ''
  };
}

/** Contract asset ids are registration ids; the API also accepts _id or tag, so index all three. */
export function assetIndex(assets: AssetRef[]): Map<string, AssetRef> {
  const m = new Map<string, AssetRef>();
  for (const a of assets) for (const k of [a.regId, a.id, a.tag]) if (k) m.set(k, a);
  return m;
}

/** Readable message from an API error: validation errors, `{ message }`, ProblemDetails or plain text. */
export function contractsError(err: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  if (err.status === 0) return 'Cannot reach the Contracts service. Check that the backend is running.';
  if (err.status === 403) return 'You do not have permission to do this.';
  if (err.status === 404) return 'Record not found. It may have been removed.';
  const body = err.error as unknown;
  if (typeof body === 'string' && body.trim()) return body;
  if (body && typeof body === 'object') {
    const b = body as { errors?: Record<string, string[] | string>; detail?: string; title?: string; message?: string };
    if (b.errors && typeof b.errors === 'object') {
      const first = Object.values(b.errors).flat()[0];
      if (first) return String(first);
    }
    if (b.message) return b.message;
    if (b.detail) return b.detail;
    if (b.title) return b.title;
  }
  return fallback;
}

// ---- Display helpers shared by the contract pages ----
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAYMS = 86_400_000;
/** 'yyyy-mm-dd' of an ISO timestamp (or '' for none). */
export const isoDay = (iso: string | null | undefined): string => (iso ? iso.slice(0, 10) : '');
/** '12 Dec 2026' for an ISO timestamp, '—' for none. */
export function fmtDay(iso: string | null | undefined): string {
  const d = isoDay(iso);
  if (!d) return '—';
  const [y, m, day] = d.split('-').map(Number);
  return `${String(day).padStart(2, '0')} ${MON[m - 1]} ${y}`;
}
/** Whole days from today to the ISO date (negative when past). */
export function daysUntil(iso: string | null | undefined): number | null {
  const d = isoDay(iso);
  if (!d) return null;
  const [y, m, day] = d.split('-').map(Number);
  const t = new Date(); const today = new Date(t.getFullYear(), t.getMonth(), t.getDate());
  return Math.round((new Date(y, m - 1, day).getTime() - today.getTime()) / DAYMS);
}
/** Months between two ISO dates, rounded (0 when open-ended). */
export function monthsBetween(start: string | null | undefined, end: string | null | undefined): number {
  if (!start || !end) return 0;
  return Math.max(0, Math.round((new Date(isoDay(end)).getTime() - new Date(isoDay(start)).getTime()) / (30.4 * DAYMS)));
}
/**
 * Status the pages show: the API's status, with Active contracts ending within 90 days shown as Expiring (the same
 * window the pages' KPI cards use).
 */
export function displayStatus(c: ContractDto): string {
  if (c.status !== 'Active') return c.status;
  const d = daysUntil(c.endDate);
  return d !== null && d >= 0 && d <= 90 ? 'Expiring' : 'Active';
}
export function remainingText(c: ContractDto): string {
  if (c.status === 'Terminated') return 'Terminated';
  const d = daysUntil(c.endDate);
  if (d === null) return 'Open-ended';
  return d < 0 ? 'Expired' : `${Math.floor(d / 30)} Months (${d} Days)`;
}
/** "12,500 INR" style amount, '—' when no value. */
export function money(value: number | null | undefined, currency: string | null | undefined): string {
  if (value === null || value === undefined) return '—';
  return `${currency ? currency + ' ' : ''}${value.toLocaleString('en-IN')}`;
}
/** Display name of a contract type (Service → Service Contract, as the AMC page labels it). */
export const typeLabel = (t: string) => (t === 'Service' ? 'Service Contract' : t);
