import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { AuthService } from 'shared-ui';
import { environment } from '../../../../../../src/environments/environment';

// ===== Dashboard › IoT & Tracking Overview (Dashboard service, {dashboardApiUrl}api/dashboards/iot-tracking-overview). DTOs per IotTrackingContracts.cs =====

/** Filter bar of the page (IotTrackingQuery). Empty values are left out; `days` or `from`/`to` pick the period. */
export interface IotQuery {
  days?: number;
  from?: string;
  to?: string;
  /** A site by id, code or name; "unassigned" for assets without a site. */
  siteId?: string;
  assetType?: string;
  /** The asset's (registration) status. */
  status?: string;
}

export interface IotSiteOption { id: string; name: string; code: string | null; assetCount: number }
export interface IotTypeOption { name: string; category: string; assetCount: number }
export interface IotOption { name: string; assetCount: number }

/** GET …/filters */
export interface IotFilters {
  sites: IotSiteOption[];
  assetTypes: IotTypeOption[];
  statuses: IotOption[];
  days: number[];
  defaultDays: number;
}

export interface IotKpi { value: number | null; change: number | null; changeUnit: string | null }
export interface IotOnlineCard { value: number; percentOfConnected: number | null }
export interface IotAlertsCard { value: number; critical: number; unresolved: number; change: number | null }
export interface IotCards {
  connectedAssets: IotKpi;
  onlineNow: IotOnlineCard;
  alerts: IotAlertsCard;
  coverage: IotKpi;
  dataFreshness: IotKpi;
  freshnessSlaHours: number;
}
export interface IotStateCount { name: string; count: number; percent: number }
/** State: Online (heard within 2 min), Idle (within 10), Offline or Unknown (never heard). */
export interface IotAssetLocation {
  id: string; assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; assetType: string | null; site: string | null;
  latitude: number; longitude: number; state: string; lastSeenAt: string | null; hasAlert: boolean;
}
export interface IotLocationWidget { states: IotStateCount[]; withAlert: number; withoutPosition: number; assets: IotAssetLocation[] }
export interface IotSiteRow {
  id: string | null; name: string; assets: number; online: number; idle: number; offline: number; unknown: number; onlinePercent: number;
  latitude: number | null; longitude: number | null;
}
export interface IotFirmwareWidget { percent: number | null; upToDate: number; checked: number; totalDevices: number }
export interface IotTrackingHealthWidget { devices: number; connectivity: IotStateCount[]; firmware: IotFirmwareWidget }
export interface IotAssetHealthWidget { assets: number; healthyPercent: number | null; health: IotStateCount[] }
export interface IotUtilizationRow { assetType: string; assets: number; runningHours: number; idleHours: number; runningPercent: number; idlePercent: number }
export interface IotTimelinePoint { day: string; telemetryData: number; locationUpdates: number; geofenceEvents: number; alerts: number }
export interface IotTimeline {
  from: string;
  /** Exclusive. */
  to: string;
  totals: { telemetryData: number; locationUpdates: number; geofenceEvents: number; alerts: number };
  points: IotTimelinePoint[];
}
export interface IotAlertRow {
  id: string; alertId: string | null; raisedAt: string; assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; site: string | null;
  deviceId: string | null; eventType: string | null; severity: string | null; status: string | null; message: string | null;
}
export interface IotSensorRow {
  id: string; sensorId: string | null; name: string | null; sensorType: string | null; parameter: string | null; liveReading: number | null; unit: string | null;
  lowAlarm: number | null; highAlarm: number | null; status: string | null; reason: string | null; deviceId: string | null;
  assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; site: string | null;
}

/** GET …/iot-tracking-overview: every widget of the page. */
export interface IotOverview {
  from: string;
  to: string;
  generatedAt: string;
  cards: IotCards;
  locations: IotLocationWidget;
  sites: IotSiteRow[];
  trackingHealth: IotTrackingHealthWidget;
  assetHealth: IotAssetHealthWidget;
  utilization: IotUtilizationRow[];
  timeline: IotTimeline;
  sensorsRequiringAttention: number;
  recentAlerts: IotAlertRow[];
}

export interface IotPage<T> { items: T[]; page: number; pageSize: number; total: number }

// ---- Asset Quick View (AssetOverviewContracts.cs AssetQuickDetail + IotQuickTelemetry) ----
export interface IotQuickDetail {
  id: string; assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; status: string; criticality: string | null; imageUrl: string | null;
  overview: {
    assetType: string | null; site: string | null; manufacturer: string | null; commissioned: string | null; model: string | null;
    /** Online, Idle, Offline, Unknown or Not connected. */
    connectivity: string; lastSeenAt: string | null; serialNumber: string | null; lastUpdate: string | null;
  };
  location: { site: string | null; building: string | null; floor: string | null; zone: string | null; room: string | null; path: string | null; custodian: string | null; department: string | null };
  maintenance: { health: string; healthScore: number | null; condition: string | null; lastMaintenance: string | null; nextMaintenance: string | null };
}
export interface IotQuickLink {
  /** Device or Tag. */
  kind: string; id: string; name: string | null; type: string | null; state: string; lastSeenAt: string | null; battery: number | null; signalDbm: number | null; firmware: string | null;
}
export interface IotQuickTelemetry { state: string; lastSeenAt: string | null; links: IotQuickLink[]; sensors: IotSensorRow[] }
/** One asset and its place in the filtered list ("1 / 60"); index 0 and no asset when the list is empty. */
export interface IotQuickView { index: number; total: number; asset: IotQuickDetail | null; telemetry: IotQuickTelemetry | null }

// ---- Network status (NetworkStatusContracts.cs) ----
/** GET …/network-status and each message of …/network-status/live: tags online / offline on the network. */
export interface NetworkStatusCounts { totalOnline: number; totalOffline: number }
/** GET …/network-status/tags: tags by how many readings they have, highest first. */
export interface TagRecordCount { tagId: string; count: number; assetId: string | null; assetName: string | null; assetRegistrationId: string | null }
/** GET …/network-status/gateways: one gateway and the assets whose tags it hears now. */
export interface GatewayAssets {
  gatewayId: string; assetCount: number; tagCount: number; lastSeenAt: string | null; status: string; name: string | null; type: string | null; assetsInRange: number;
}

export type LiveState = 'connecting' | 'live' | 'reconnecting';

function queryParams(q: IotQuery, params = new HttpParams()): HttpParams {
  for (const [k, v] of Object.entries(q)) if (v !== undefined && v !== null && v !== '') params = params.set(k, String(v));
  return params;
}

@Injectable({ providedIn: 'root' })
export class IotTrackingApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly base = `${environment.dashboardApiUrl}api/dashboards/iot-tracking-overview`;
  private readonly network = `${environment.dashboardApiUrl}api/dashboards/network-status`;

  filters(): Observable<IotFilters> {
    return this.http.get<IotFilters>(`${this.base}/filters`);
  }

  overview(q: IotQuery): Observable<IotOverview> {
    return this.http.get<IotOverview>(this.base, { params: queryParams(q) });
  }

  /** IoT Events Timeline for its own period dropdown. */
  timeline(q: IotQuery): Observable<IotTimeline> {
    return this.http.get<IotTimeline>(`${this.base}/timeline`, { params: queryParams(q) });
  }

  /** view = all | critical | unresolved */
  alerts(q: IotQuery, view: 'all' | 'critical' | 'unresolved', page: number, pageSize: number): Observable<IotPage<IotAlertRow>> {
    return this.http.get<IotPage<IotAlertRow>>(`${this.base}/alerts`, { params: queryParams(q).set('view', view).set('page', page).set('pageSize', pageSize) });
  }

  /** view = attention | all */
  sensors(q: IotQuery, view: 'attention' | 'all', page: number, pageSize: number): Observable<IotPage<IotSensorRow>> {
    return this.http.get<IotPage<IotSensorRow>>(`${this.base}/sensors`, { params: queryParams(q).set('view', view).set('page', page).set('pageSize', pageSize) });
  }

  /** The asset at `index` (from 1) of the filtered list, or the one with `assetId`. */
  quickView(q: IotQuery, index: number, assetId?: string): Observable<IotQuickView> {
    let params = queryParams(q).set('index', index);
    if (assetId) params = params.set('assetId', assetId);
    return this.http.get<IotQuickView>(`${this.base}/quick-view`, { params });
  }

  /** Export Report: the dashboard, its alerts and its sensors as an Excel file. */
  export(q: IotQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/export`, { params: queryParams(q), responseType: 'blob', observe: 'response' });
  }

  networkCounts(): Observable<NetworkStatusCounts> {
    return this.http.get<NetworkStatusCounts>(this.network);
  }

  tagRecordCounts(): Observable<TagRecordCount[]> {
    return this.http.get<TagRecordCount[]>(`${this.network}/tags`);
  }

  gateways(): Observable<GatewayAssets[]> {
    return this.http.get<GatewayAssets[]>(`${this.network}/gateways`);
  }

  /**
   * GET …/network-status/live (WebSocket, pushes the counts on connect and on change). Reconnects with backoff; the
   * sign-in token goes in ?access_token= since browsers cannot send headers on a WebSocket.
   */
  networkCountsLive(): Observable<{ state: LiveState; data?: NetworkStatusCounts }> {
    const http = `${this.network}/live`;
    return new Observable((subscriber) => {
      if (typeof WebSocket === 'undefined') {
        subscriber.complete();
        return undefined;
      }
      let socket: WebSocket | null = null;
      let retries = 0;
      let stopped = false;
      let timer: ReturnType<typeof setTimeout> | undefined;
      const connect = () => {
        subscriber.next({ state: retries ? 'reconnecting' : 'connecting' });
        socket = new WebSocket(this.socketUrl(http));
        socket.onopen = () => {
          retries = 0;
          subscriber.next({ state: 'live' });
        };
        socket.onmessage = (e) => {
          try {
            subscriber.next({ state: 'live', data: JSON.parse(e.data as string) as NetworkStatusCounts });
          } catch {
            // not JSON: ignore
          }
        };
        socket.onerror = () => socket?.close();
        socket.onclose = () => {
          if (stopped) return;
          retries++;
          subscriber.next({ state: 'reconnecting' });
          timer = setTimeout(connect, Math.min(30_000, 1000 * 2 ** Math.min(retries - 1, 5)));
        };
      };
      connect();
      return () => {
        stopped = true;
        clearTimeout(timer);
        if (socket && socket.readyState <= WebSocket.OPEN) socket.close(1000);
      };
    });
  }

  private socketUrl(httpUrl: string): string {
    const url = new URL(httpUrl, typeof window !== 'undefined' ? window.location.href : undefined);
    url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
    const token = this.auth.getToken();
    if (token) url.searchParams.set('access_token', token);
    return url.toString();
  }
}

/** Saves a blob response under the server's file name (Content-Disposition) or `fallback`. */
export function saveBlobResponse(res: HttpResponse<Blob>, fallback: string): void {
  const disposition = res.headers.get('content-disposition') ?? '';
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
  const name = match ? decodeURIComponent(match[1]) : fallback;
  const url = URL.createObjectURL(res.body as Blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
