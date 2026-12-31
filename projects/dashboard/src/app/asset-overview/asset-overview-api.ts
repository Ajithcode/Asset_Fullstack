import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../../../src/environments/environment';

// ===== Dashboard › Asset Overview (Dashboard service, GET {dashboardApiUrl}api/dashboards/asset-overview…).
// DTOs per Contracts/AssetOverviewContracts.cs (camelCase JSON). =====

/** AssetOverviewQuery: empty / "all" means no filter. asOf is a day (yyyy-MM-dd, default today). siteId takes an id, code or name, or "unassigned". */
export interface AssetOverviewQuery {
  asOf?: string;
  siteId?: string;
  category?: string;
  assetType?: string;
  status?: string;
}

export interface AssetOverviewSiteOption { id: string; name: string; code: string | null; assetCount: number }
export interface AssetOverviewOption { name: string; assetCount: number }
export interface AssetOverviewTypeOption { name: string; category: string; assetCount: number }

/** GET …/asset-overview/filters */
export interface AssetOverviewFilters {
  sites: AssetOverviewSiteOption[];
  categories: AssetOverviewOption[];
  assetTypes: AssetOverviewTypeOption[];
  statuses: AssetOverviewOption[];
}

/** percent: share of all assets shown; change: against 30 days before (null = nothing to compare); changeUnit "%" or "pts". */
export interface AssetOverviewKpi { value: number | null; percent: number | null; change: number | null; changeUnit: string | null }

export interface AssetOverviewValue { currency: string | null; value: number; cost: number; change: number | null; assets: number; assetsAtCost: number }

export interface AssetOverviewCards {
  totalAssets: AssetOverviewKpi;
  activeAssets: AssetOverviewKpi;
  underMaintenance: AssetOverviewKpi;
  criticalAssets: AssetOverviewKpi;
  averageHealthScore: AssetOverviewKpi;
  assessedAssets: number;
  lifecycleValue: AssetOverviewValue | null;
  lifecycleValueByCurrency: AssetOverviewValue[];
}

export interface AssetOverviewSlice { name: string; count: number; percent: number }
/** percent: share of all assets; each sub-category's percent is its share of the category. */
export interface AssetOverviewCategory { name: string; count: number; percent: number; subCategories: AssetOverviewSlice[] }
/** percent: share of the assets with a purchase date. */
export interface AssetOverviewAgeBand { name: string; label: string; count: number; percent: number }
export interface AssetOverviewAging { bands: AssetOverviewAgeBand[]; withoutPurchaseDate: number }
/** id is null for assets without a site; latitude / longitude = average position of the site's assets with coordinates. */
export interface AssetOverviewSite { id: string | null; name: string; assets: number; online: number; onlinePercent: number; latitude: number | null; longitude: number | null }
export interface AssetOverviewInsights { criticalAssets: number; dueForMaintenance: number; dueDays: number; withoutCustodian: number; withoutDocuments: number }

/** health: Healthy, Warning, Critical or Unknown; maintenanceDue: next maintenance or open work order date, whichever is first. */
export interface AssetOverviewRow {
  id: string;
  assetRegistrationId: string | null;
  assetTag: string | null;
  assetName: string | null;
  category: string;
  subCategory: string | null;
  assetType: string | null;
  site: string | null;
  criticality: string | null;
  status: string;
  health: string;
  healthScore: number | null;
  custodian: string | null;
  documents: number;
  maintenanceDue: string | null;
}

/** GET …/asset-overview: every widget. */
export interface AssetOverviewResponse {
  asOf: string;
  generatedAt: string;
  cards: AssetOverviewCards;
  categories: AssetOverviewCategory[];
  health: AssetOverviewSlice[];
  statuses: AssetOverviewSlice[];
  insights: AssetOverviewInsights;
  sites: AssetOverviewSite[];
  aging: AssetOverviewAging;
  criticalAssets: AssetOverviewRow[];
}

/** GET …/asset-overview/assets */
export interface AssetOverviewPage { items: AssetOverviewRow[]; page: number; pageSize: number; total: number }

/** Values of the /assets `insight` parameter. */
export type AssetOverviewInsight = 'critical' | 'due-maintenance' | 'without-custodian' | 'without-documents';

// ---- Asset Quick View ----

/** connectivity: Online, Idle, Offline, Unknown (linked tag not heard in 24 h) or Not connected. */
export interface AssetQuickOverview {
  assetType: string | null; site: string | null; manufacturer: string | null; commissioned: string | null; model: string | null;
  connectivity: string; lastSeenAt: string | null; serialNumber: string | null; lastUpdate: string | null;
}
export interface AssetQuickLocation {
  site: string | null; building: string | null; floor: string | null; zone: string | null; room: string | null; path: string | null;
  latitude: number | null; longitude: number | null; custodian: string | null; department: string | null;
}
export interface AssetQuickWorkOrder { id: string; workOrderId: string | null; title: string | null; workType: string | null; priority: string | null; status: string | null; due: string | null }
export interface AssetQuickMaintenance {
  health: string; healthScore: number | null; condition: string | null; lastMaintenance: string | null; nextMaintenance: string | null; openWorkOrders: AssetQuickWorkOrder[];
}
export interface AssetQuickFinancial { purchaseDate: string | null; cost: number | null; currentValue: number | null; currency: string | null; supplier: string | null; warrantyEnd: string | null }
export interface AssetQuickDocument { name: string | null; type: string | null; url: string | null; uploadedAt: string | null }
export interface AssetQuickDetail {
  id: string; assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; status: string; criticality: string | null; imageUrl: string | null;
  overview: AssetQuickOverview; location: AssetQuickLocation; maintenance: AssetQuickMaintenance; financial: AssetQuickFinancial; documents: AssetQuickDocument[];
}
/** One asset and its place in the filtered list ("1 / 60"); index 0 and no asset when the list is empty. */
export interface AssetQuickViewResponse { index: number; total: number; asset: AssetQuickDetail | null }

/** Max pageSize of GET …/asset-overview/assets. */
export const ASSET_PAGE_MAX = 100;

@Injectable({ providedIn: 'root' })
export class AssetOverviewApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.dashboardApiUrl}api/dashboards/asset-overview`;

  private params(q: AssetOverviewQuery, extra: Record<string, string | number | null | undefined> = {}): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries({ ...q, ...extra })) {
      if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
    }
    return p;
  }

  /** GET …/asset-overview/filters: Site, Category, Asset Type and Status options. */
  filters(): Observable<AssetOverviewFilters> {
    return this.http.get<AssetOverviewFilters>(`${this.base}/filters`);
  }

  /** GET …/asset-overview: every widget for the filters. */
  overview(q: AssetOverviewQuery): Observable<AssetOverviewResponse> {
    return this.http.get<AssetOverviewResponse>(this.base, { params: this.params(q) });
  }

  /** GET …/asset-overview/assets: the assets behind a widget (no insight = every asset passing the filters). */
  assets(q: AssetOverviewQuery, insight: AssetOverviewInsight | null, page = 1, pageSize = 20): Observable<AssetOverviewPage> {
    return this.http.get<AssetOverviewPage>(`${this.base}/assets`, { params: this.params(q, { insight, page, pageSize: Math.min(pageSize, ASSET_PAGE_MAX) }) });
  }

  /** GET …/asset-overview/quick-view: the asset at index (from 1) of the filtered list, or the one with assetId. */
  quickView(q: AssetOverviewQuery, index: number, assetId?: string | null): Observable<AssetQuickViewResponse> {
    return this.http.get<AssetQuickViewResponse>(`${this.base}/quick-view`, { params: this.params(q, { index, assetId }) });
  }

  /** GET …/asset-overview/export: the dashboard and its assets as an Excel file. */
  export(q: AssetOverviewQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/export`, { params: this.params(q), observe: 'response', responseType: 'blob' });
  }
}

/** Saves a downloaded file, named from Content-Disposition when the server sends one. */
export function saveBlob(res: HttpResponse<Blob>, fallback: string): void {
  const cd = res.headers.get('Content-Disposition') ?? '';
  const star = /filename\*=(?:UTF-8'')?([^;]+)/i.exec(cd)?.[1];
  const plain = /filename="?([^";]+)"?/i.exec(cd)?.[1];
  const name = (star ? decodeURIComponent(star.trim().replace(/^"|"$/g, '')) : plain?.trim()) || fallback;
  const url = URL.createObjectURL(res.body ?? new Blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
