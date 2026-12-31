import { DestroyRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { Subject, catchError, map, of, switchMap } from 'rxjs';
import type { AssetOverviewApi, AssetOverviewQuery, AssetQuickDetail, AssetQuickViewResponse } from '../../asset-overview/asset-overview-api';
import { QuickViewAsset, assetFileUrl } from './quick-view';

const day = (v: string | null | undefined) => (v ? v.slice(0, 10) : '');
const text = (...v: (string | null | undefined)[]) => v.find((x) => !!x?.trim())?.trim() ?? '';

/** Quick View shape of GET api/dashboards/asset-overview/quick-view's asset. */
export function toOverviewQuickView(a: AssetQuickDetail): QuickViewAsset {
  const o = a.overview;
  const l = a.location;
  const m = a.maintenance;
  const f = a.financial;
  const connected = !!o?.connectivity && o.connectivity.toLowerCase() !== 'not connected';
  return {
    registrationId: text(a.assetRegistrationId, a.id),
    tag: text(a.assetTag, a.assetRegistrationId, a.id),
    name: text(a.assetName),
    image: assetFileUrl(a.imageUrl) || null,
    status: text(a.status),
    category: '',
    subCategory: '',
    type: text(o?.assetType),
    site: text(l?.site, o?.site),
    building: text(l?.building),
    floor: text(l?.floor),
    zone: text(l?.zone),
    room: text(l?.room),
    locationPath: text(l?.path),
    manufacturer: text(o?.manufacturer),
    model: text(o?.model),
    serial: text(o?.serialNumber),
    criticality: text(a.criticality),
    condition: text(m?.condition),
    department: text(l?.department),
    custodian: text(l?.custodian),
    commissioned: day(o?.commissioned),
    lastService: day(m?.lastMaintenance),
    nextService: day(m?.nextMaintenance),
    maintenanceFrequency: '',
    purchaseDate: day(f?.purchaseDate),
    cost: f?.cost ?? null,
    currency: text(f?.currency),
    vendor: text(f?.supplier),
    warrantyEnd: day(f?.warrantyEnd),
    documents: (a.documents ?? [])
      .filter((d) => !!d?.url)
      .map((d) => ({ name: text(d.name, d.url!.split('/').pop(), 'Document'), url: assetFileUrl(d.url) })),
    lastUpdate: text(o?.lastUpdate),
    iot: connected ? { network: o.connectivity, gateway: '', lastSeen: text(o.lastSeenAt), readings: 0 } : null,
    health: text(m?.health),
    healthScore: m?.healthScore ?? null,
    currentValue: f?.currentValue ?? null,
    openWorkOrders: (m?.openWorkOrders ?? []).map((w) => ({
      id: text(w.workOrderId, w.id), title: text(w.title, w.workType), status: text(w.status), priority: text(w.priority), due: day(w.due),
    })),
  };
}

type Request = { index: number; assetId?: string | null };

/**
 * Asset Quick View of the Asset Overview dashboard: GET api/dashboards/asset-overview/quick-view pages through the assets that
 * pass the dashboard's filters ("3 / 60"). The latest request wins when several are made quickly.
 */
export class OverviewQuickView {
  asset: QuickViewAsset | null = null;
  /** 1-based position of the asset on show; 0 when the list is empty. */
  index = 0;
  /** Assets passing the filters. */
  total = 0;
  loading = false;
  error = '';
  private query: AssetOverviewQuery = {};
  private readonly request$ = new Subject<Request>();

  constructor(private readonly api: AssetOverviewApi, private readonly destroyRef: DestroyRef) {
    this.request$
      .pipe(
        switchMap((r) =>
          this.api.quickView(this.query, r.index, r.assetId).pipe(
            map((res) => ({ res, err: null as HttpErrorResponse | null })),
            catchError((err: HttpErrorResponse) => of({ res: null as AssetQuickViewResponse | null, err })),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ res, err }) => {
        this.loading = false;
        if (!res) {
          this.error = err?.status === 404 ? 'This asset is not in the filtered list.' : 'Could not load this asset.';
          return;
        }
        this.error = '';
        this.index = res.index;
        this.total = res.total;
        this.asset = res.asset ? toOverviewQuickView(res.asset) : null;
      });
  }

  /** Reloads for new filters, keeping the asset on show when it still passes them (else the first one). */
  load(query: AssetOverviewQuery): void {
    this.query = query;
    this.fetch({ index: 1, assetId: this.asset?.registrationId });
  }

  /** Shows the asset with this id (registration id, id or tag). */
  show(assetId: string | null | undefined): void {
    if (assetId) this.fetch({ index: 1, assetId });
  }

  /** Steps to the previous (-1) or next (+1) asset of the filtered list, wrapping around. */
  step(by: -1 | 1): void {
    if (this.total < 2) return;
    const at = (((this.index || 1) - 1 + by + this.total) % this.total) + 1;
    this.fetch({ index: at });
  }

  private fetch(r: Request): void {
    this.loading = true;
    this.error = '';
    this.request$.next(r);
  }
}
