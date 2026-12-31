import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { EMPTY, expand, reduce } from 'rxjs';
import { environment, isMockMode } from 'shared-ui';
import { ASSET_CATALOG, CatalogAsset } from './asset-catalog';

/** One row of GET {assetRegistrationApiUrl}api/asset-registrations (AssetRegistrationListItem). */
interface AssetListItemDto {
  id: string;
  assetRegistrationId: string;
  assetName: string | null;
  assetTag: string | null;
  category: string | null;
  assetType: string | null;
  siteName: string | null;
  status: string | null;
}

interface AssetListDto {
  items: AssetListItemDto[];
  totalCount: number;
  page: number;
  pageSize: number;
}

const PAGE_SIZE = 200;
const MAX_PAGES = 10;

/**
 * Asset register for the Maintenance pickers. Mock mode: the sample catalog. Api mode: the Asset service's registered
 * assets (GET api/asset-registrations, up to 2,000), keyed by asset tag — the id Maintenance records store as assetId.
 */
@Injectable({ providedIn: 'root' })
export class ApiAssets {
  private readonly http = inject(HttpClient);
  readonly items = signal<CatalogAsset[]>(isMockMode() ? ASSET_CATALOG : []);
  readonly loading = signal(false);
  private requested = isMockMode();

  /** Loads the register once per session (no-op in mock mode). */
  ensureLoaded(): void {
    if (this.requested) return;
    this.requested = true;
    this.loading.set(true);
    const url = `${environment.assetRegistrationApiUrl}api/asset-registrations`;
    const page = (n: number) =>
      this.http.get<AssetListDto>(url, { params: new HttpParams().set('tenantId', environment.tenantId).set('page', n).set('pageSize', PAGE_SIZE) });
    page(1)
      .pipe(
        expand((res) => (res.page < MAX_PAGES && res.page * res.pageSize < res.totalCount ? page(res.page + 1) : EMPTY)),
        reduce((all, res) => [...all, ...(res.items ?? [])], [] as AssetListItemDto[])
      )
      .subscribe({
        next: (rows) => {
          this.items.set(rows.map(toCatalog));
          this.loading.set(false);
        },
        error: () => {
          this.requested = false;
          this.loading.set(false);
        }
      });
  }

  find(tag: string | null | undefined): CatalogAsset | undefined {
    const t = (tag ?? '').trim().toLowerCase();
    return t ? this.items().find((a) => a.tag.toLowerCase() === t) : undefined;
  }
}

function toCatalog(r: AssetListItemDto): CatalogAsset {
  return {
    tag: r.assetTag || r.assetRegistrationId || r.id,
    name: r.assetName || r.assetTag || r.assetRegistrationId,
    type: r.assetType || r.category || '',
    site: r.siteName || '',
    building: '',
    area: '',
    department: '',
    manufacturer: '',
    model: '',
    serial: ''
  };
}
